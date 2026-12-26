using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaSegments;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Reads the opening, the credits, the preview and the recap of an episode from the names of its chapters.
/// </summary>
public static partial class ChapterSegments
{
    /// <summary>
    /// Finds the segments that the chapters of an episode name.
    /// </summary>
    /// <param name="chapters">The chapters of the episode.</param>
    /// <param name="runTimeTicks">The length of the episode.</param>
    /// <param name="options">The options, or <c>null</c> for the normal ones.</param>
    /// <returns>The segments, in order.</returns>
    public static IReadOnlyList<MediaSegmentDto> Find(IEnumerable<ChapterInfo> chapters, long runTimeTicks, IntroDetectionOptions? options = null)
    {
        options ??= new IntroDetectionOptions();
        var ordered = chapters.OrderBy(c => c.StartPositionTicks).ToList();
        var hasOpening = ordered.Exists(c => OpeningRegex().IsMatch(NameOf(c)));

        var segments = new List<MediaSegmentDto>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var start = ordered[i].StartPositionTicks;
            var end = i + 1 < ordered.Count ? ordered[i + 1].StartPositionTicks : runTimeTicks;
            var type = TypeOf(NameOf(ordered[i]), TimeSpan.FromTicks(end - start).TotalSeconds, i == 0, hasOpening, options);
            if (type is not null)
            {
                segments.Add(new MediaSegmentDto { Type = type.Value, StartTicks = start, EndTicks = end });
            }
        }

        return segments;
    }

    private static MediaSegmentType? TypeOf(string name, double seconds, bool isFirst, bool hasOpening, IntroDetectionOptions options)
    {
        MediaSegmentType? If(MediaSegmentType type, double min, double max)
            => seconds >= 1 && (options.IgnoreChapterLengths || (seconds >= min && seconds <= max)) ? type : null;

        if (name.StartsWith("[SponsorBlock]:", StringComparison.OrdinalIgnoreCase))
        {
            var type = options.SponsorBlockChapters ? SponsorBlockType(name) : null;
            return type is null ? null : If(type.Value, 1, options.MaxCreditsSeconds);
        }

        // What the administrator typed takes the place of what is built in, for that type only
        if (Typed(options.IntroChapterPattern, name))
        {
            return If(MediaSegmentType.Intro, options.MinIntroSeconds, Math.Max(180, options.MaxIntroSeconds));
        }

        if (Typed(options.CreditsChapterPattern, name))
        {
            return If(MediaSegmentType.Outro, options.MinCreditsSeconds, Math.Max(300, options.MaxCreditsSeconds));
        }

        if (Typed(options.RecapChapterPattern, name))
        {
            return If(MediaSegmentType.Recap, options.MinRecapSeconds, options.MaxRecapSeconds);
        }

        if (Typed(options.PreviewChapterPattern, name))
        {
            return If(MediaSegmentType.Preview, options.MinPreviewSeconds, options.MaxPreviewSeconds);
        }

        if (Typed(options.CommercialChapterPattern, name))
        {
            return If(MediaSegmentType.Commercial, options.MinCommercialSeconds, options.MaxCommercialSeconds);
        }

        // "Credits End" only marks where something ends, and "Opening scene" is part of the story
        if (NotASegmentRegex().IsMatch(name))
        {
            return null;
        }

        // The lengths keep out chapters that hold more than their name says, and those that are only a mark
        var ownIntros = string.IsNullOrEmpty(options.IntroChapterPattern);
        if (ownIntros && OpeningRegex().IsMatch(name))
        {
            return If(MediaSegmentType.Intro, 50, 180);
        }

        if (string.IsNullOrEmpty(options.CreditsChapterPattern) && CreditsRegex().IsMatch(name))
        {
            return If(MediaSegmentType.Outro, 15, Math.Max(300, options.MaxCreditsSeconds));
        }

        if (ownIntros && string.Equals(name, "intro", StringComparison.OrdinalIgnoreCase))
        {
            // Next to an "OP" the "Intro" is the scene before it. On its own it is the opening, but at the very start of
            // an episode it is as often that scene, so there it has to have the length of an opening (90 seconds) too.
            if (hasOpening)
            {
                return null;
            }

            return isFirst ? If(MediaSegmentType.Intro, 84, 96) : If(MediaSegmentType.Intro, 50, 150);
        }

        if (string.IsNullOrEmpty(options.PreviewChapterPattern) && PreviewRegex().IsMatch(name))
        {
            return If(MediaSegmentType.Preview, options.MinPreviewSeconds, options.MaxPreviewSeconds);
        }

        if (string.IsNullOrEmpty(options.CommercialChapterPattern) && CommercialRegex().IsMatch(name))
        {
            return If(MediaSegmentType.Commercial, options.MinCommercialSeconds, options.MaxCommercialSeconds);
        }

        return string.IsNullOrEmpty(options.RecapChapterPattern) && string.Equals(name, "recap", StringComparison.OrdinalIgnoreCase)
            ? If(MediaSegmentType.Recap, options.MinRecapSeconds, options.MaxRecapSeconds)
            : null;
    }

    private static bool Typed(string? pattern, string name) => !string.IsNullOrEmpty(pattern) && UserPattern.IsMatch(pattern, name);

    // The names SponsorBlock gives chapters when a tool like yt-dlp writes them, a few of them separated by commas
    private static MediaSegmentType? SponsorBlockType(string name)
    {
        if (name.Contains("Intro Animation", StringComparison.OrdinalIgnoreCase))
        {
            return MediaSegmentType.Intro;
        }

        if (name.Contains("Endcards", StringComparison.OrdinalIgnoreCase))
        {
            return MediaSegmentType.Outro;
        }

        if (name.Contains("Recap", StringComparison.OrdinalIgnoreCase))
        {
            return MediaSegmentType.Recap;
        }

        return name.IndexOf("Sponsor", "[SponsorBlock]:".Length, StringComparison.OrdinalIgnoreCase) >= 0
            || name.Contains("Promotion", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Interaction Reminder", StringComparison.OrdinalIgnoreCase)
            ? MediaSegmentType.Commercial
            : null;
    }

    private static string NameOf(ChapterInfo chapter) => chapter.Name?.Trim() ?? string.Empty;

    [GeneratedRegex(@"\bend$|\bscene\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotASegmentRegex();

    [GeneratedRegex(@"^(nc)?op(ening)?(\b|\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpeningRegex();

    [GeneratedRegex(@"^((nc)?ed(\b|\d)|ending\b|outro\b|((end|ending|closing) )?credits\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreditsRegex();

    [GeneratedRegex("^(commercials?|(ad|advert|advertisement)s?|(ad|commercial) break|intermission)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommercialRegex();

    [GeneratedRegex("^(preview|pv|next( time| episode)?( preview)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PreviewRegex();
}
