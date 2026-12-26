using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.MediaSegments;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Applies the options that only change what is offered, not what is found, so nothing has to be analyzed again for them.
/// </summary>
internal static class SegmentOutput
{
    /// <summary>
    /// Whether the administrator wants nothing offered for an item.
    /// </summary>
    /// <param name="item">The episode or film.</param>
    /// <param name="options">The options.</param>
    /// <returns>Whether it is left out.</returns>
    public static bool IsExcluded(BaseItem item, IntroDetectionOptions options)
    {
        var title = item is Episode episode ? episode.SeriesName : item.Name;
        return (options.ExcludedTitles ?? []).Any(t => string.Equals(t.Trim(), title, StringComparison.OrdinalIgnoreCase))
            || (options.ExcludedPaths ?? []).Any(p => IsIn(item.Path, p.Trim()));
    }

    /// <summary>
    /// Takes what follows the credits for a preview, when there is no other.
    /// </summary>
    /// <param name="segments">The segments of an episode.</param>
    /// <param name="options">The options.</param>
    /// <param name="runTimeTicks">The length of the episode.</param>
    /// <returns>The segments, with the preview if there is one.</returns>
    public static IReadOnlyList<MediaSegmentDto> WithPreview(IReadOnlyList<MediaSegmentDto> segments, IntroDetectionOptions options, long runTimeTicks)
    {
        var credits = segments.Where(s => s.Type == MediaSegmentType.Outro).ToList();
        if (!options.PreviewAfterCredits || credits.Count == 0 || segments.Any(s => s.Type == MediaSegmentType.Preview))
        {
            return segments;
        }

        var start = credits.Max(s => s.EndTicks);
        var seconds = TimeSpan.FromTicks(runTimeTicks - start).TotalSeconds;
        return seconds < options.MinPreviewSeconds || seconds > options.MaxPreviewSeconds
            ? segments
            : [.. segments, new MediaSegmentDto { Type = MediaSegmentType.Preview, StartTicks = start, EndTicks = runTimeTicks }];
    }

    /// <summary>
    /// Leaves out what is not wanted, and the seconds that are to be played.
    /// </summary>
    /// <param name="segments">The segments of an episode.</param>
    /// <param name="options">The options.</param>
    /// <param name="episodeNumber">The number of the episode in its season.</param>
    /// <param name="runTimeTicks">The length of the episode.</param>
    /// <returns>What is offered.</returns>
    public static IReadOnlyList<MediaSegmentDto> Finish(IEnumerable<MediaSegmentDto> segments, IntroDetectionOptions options, int? episodeNumber, long runTimeTicks)
    {
        var result = new List<MediaSegmentDto>();
        foreach (var segment in segments)
        {
            var wanted = segment.Type switch
            {
                MediaSegmentType.Intro => options.FindIntros && !(options.SkipFirstEpisode && episodeNumber == 1),
                MediaSegmentType.Outro => options.FindCredits,
                MediaSegmentType.Recap => options.FindRecaps,
                MediaSegmentType.Preview => options.FindPreviews,
                MediaSegmentType.Commercial => options.FindCommercials,
                _ => true
            };
            if (!wanted)
            {
                continue;
            }

            if (segment.Type == MediaSegmentType.Intro)
            {
                if (segment.StartTicks > 0 || options.OffsetIntroAtStart)
                {
                    segment.StartTicks += Ticks(options.IntroStartOffset);
                }

                segment.EndTicks -= Ticks(options.IntroEndOffset);
            }
            else if (segment.Type == MediaSegmentType.Outro)
            {
                segment.StartTicks += Ticks(options.CreditsStartOffset);
                if (segment.EndTicks < runTimeTicks || options.OffsetCreditsAtEnd)
                {
                    segment.EndTicks -= Ticks(options.CreditsEndOffset);
                }
            }

            if (segment.EndTicks > segment.StartTicks)
            {
                result.Add(segment);
            }
        }

        return result;
    }

    private static long Ticks(double seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 600)).Ticks;

    private static bool IsIn(string? path, string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        return folder.Length > 0
            && path is not null
            && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (path.Length == folder.Length || path[folder.Length] is '/' or '\\');
    }
}
