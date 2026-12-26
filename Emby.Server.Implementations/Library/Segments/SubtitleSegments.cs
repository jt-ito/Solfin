using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Entities;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds the lines in the subtitles that announce a recap or a preview, and picks the streams to use.
/// </summary>
internal static partial class SubtitleSegments
{
    /// <summary>
    /// Finds the line that starts a recap.
    /// </summary>
    /// <param name="lines">The lines of the subtitles.</param>
    /// <param name="pattern">The pattern the administrator typed; empty for the built-in one.</param>
    /// <param name="until">Where to stop looking, in seconds.</param>
    /// <returns>Where the line starts, or <c>null</c>.</returns>
    public static double? FindRecap(IEnumerable<(double Start, string Text)> lines, string pattern, double until)
        => Find(lines.Where(l => l.Start <= until), pattern, RecapRegex());

    /// <summary>
    /// Finds the line that starts a preview.
    /// </summary>
    /// <param name="lines">The lines of the subtitles.</param>
    /// <param name="pattern">The pattern the administrator typed; empty for the built-in one.</param>
    /// <param name="from">Where to start looking, in seconds.</param>
    /// <returns>Where the line starts, or <c>null</c>.</returns>
    public static double? FindPreview(IEnumerable<(double Start, string Text)> lines, string pattern, double from)
        => Find(lines.Where(l => l.Start >= from), pattern, PreviewRegex());

    /// <summary>
    /// Reads the lines out of subtitles in the JSON format of the server.
    /// </summary>
    /// <param name="json">The subtitles.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The lines without their markup, and when they start in seconds.</returns>
    public static async Task<IReadOnlyList<(double Start, string Text)>> ParseAsync(Stream json, CancellationToken cancellationToken)
    {
        using var document = await JsonDocument.ParseAsync(json, cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.RootElement.GetProperty("TrackEvents").EnumerateArray()
            .Select(e => (
                TimeSpan.FromTicks(e.GetProperty("StartPositionTicks").GetInt64()).TotalSeconds,
                SpaceRegex().Replace(MarkupRegex().Replace(e.GetProperty("Text").GetString() ?? string.Empty, " "), " ").Trim()))
            .ToList();
    }

    /// <summary>
    /// Picks the subtitles to read: text, in the first of the languages there is.
    /// </summary>
    /// <param name="streams">The streams of the file.</param>
    /// <param name="languages">The languages, separated by commas; empty for any.</param>
    /// <returns>The stream, or <c>null</c>.</returns>
    public static MediaStream? ChooseSubtitles(IEnumerable<MediaStream> streams, string languages)
    {
        var text = streams.Where(s => s.Type == MediaStreamType.Subtitle && s.IsTextSubtitleStream).ToList();
        var wanted = languages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return wanted.Length == 0
            ? text.OrderByDescending(s => s.IsDefault).FirstOrDefault()
            : wanted.Select(w => text.Find(s => string.Equals(s.Language, w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(s => s is not null);
    }

    /// <summary>
    /// Picks the sound to listen to.
    /// </summary>
    /// <param name="streams">The streams of the file.</param>
    /// <param name="language">The language; empty for any.</param>
    /// <param name="preferMostChannels">Whether the default one, or else the one with the most channels, goes before the first.</param>
    /// <returns>Its number among the sound streams, counted from 0.</returns>
    public static int ChooseAudio(IEnumerable<MediaStream> streams, string language, bool preferMostChannels)
    {
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio && !s.IsExternal).OrderBy(s => s.Index).ToList();
        var wanted = audio.Where(s => language.Length > 0 && string.Equals(s.Language, language.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var choice = wanted.Count > 0 ? wanted : audio;
        var chosen = preferMostChannels
            ? choice.OrderByDescending(s => s.IsDefault).ThenByDescending(s => s.Channels ?? 0).FirstOrDefault()
            : choice.FirstOrDefault();
        return chosen is null ? 0 : audio.IndexOf(chosen);
    }

    private static double? Find(IEnumerable<(double Start, string Text)> lines, string pattern, Regex builtIn)
    {
        foreach (var (start, text) in lines)
        {
            if (pattern.Length > 0 ? UserPattern.IsMatch(pattern, text) : builtIn.IsMatch(text))
            {
                return start;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\bpreviously (on|in)\b|\blast time on\b|\bthe story so far\b|^previously\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecapRegex();

    [GeneratedRegex(@"^\W*(on the )?next (time|episode)\b|\bnext time on\b|\bin the next episode\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PreviewRegex();

    [GeneratedRegex(@"<[^>]*>|\{[^}]*\}|\\[Nnh]")]
    private static partial Regex MarkupRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();
}
