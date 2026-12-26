using System;
using MediaBrowser.Model.Configuration;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// What a season is analyzed with: the part of the options that changes what is found. The defaults are those of
/// <see cref="IntroDetectionOptions"/>; what the names mean is explained there.
/// </summary>
internal sealed record DetectionSettings
{
    public bool Intros { get; init; } = true;

    public bool Credits { get; init; } = true;

    public int MinIntroSeconds { get; init; } = 15;

    public int MaxIntroSeconds { get; init; } = 150;

    public int MinCreditsSeconds { get; init; } = 20;

    public int MaxCreditsSeconds { get; init; } = 300;

    public int MinRecapSeconds { get; init; } = 15;

    public int MaxRecapSeconds { get; init; } = 180;

    public int MinPreviewSeconds { get; init; } = 5;

    public int MaxPreviewSeconds { get; init; } = 120;

    public int SearchMinutes { get; init; } = 13;

    public int SearchPercent { get; init; } = 55;

    public bool SubtitleRecaps { get; init; }

    public bool SubtitlePreviews { get; init; }

    public string SubtitleRecapPattern { get; init; } = string.Empty;

    public string SubtitlePreviewPattern { get; init; } = string.Empty;

    public string SubtitleLanguages { get; init; } = string.Empty;

    public bool RecapStartsAtLine { get; init; }

    public bool RecapEndsAtBlack { get; init; }

    public bool CreditsByBlack { get; init; }

    public int BlackPercent { get; init; } = 85;

    public int BlackThreshold { get; init; } = 28;

    public bool SnapToChapters { get; init; }

    public bool SnapToSilence { get; init; }

    public bool SnapToKeyframe { get; init; }

    public double SnapInwardSeconds { get; init; } = 5;

    public double SnapOutwardSeconds { get; init; } = 2;

    public double EndSnapSeconds { get; init; } = 10;

    public int SilenceDecibels { get; init; } = -50;

    public double SilenceSeconds { get; init; } = 0.33;

    public int MaxBitDifference { get; init; } = 10;

    public double MaxGapSeconds { get; init; } = 1.5;

    public string AudioLanguage { get; init; } = string.Empty;

    public bool PreferMostChannels { get; init; }

    /// <summary>
    /// Gets the settings from the options, with values that make no sense brought back to ones that do.
    /// </summary>
    /// <param name="o">The options.</param>
    /// <returns>The settings.</returns>
    public static DetectionSettings From(IntroDetectionOptions o)
        => new()
        {
            Intros = o.FindIntros,
            Credits = o.FindCredits,
            MinIntroSeconds = Math.Clamp(o.MinIntroSeconds, 5, 120),
            MaxIntroSeconds = Math.Clamp(o.MaxIntroSeconds, 30, 600),
            MinCreditsSeconds = Math.Clamp(o.MinCreditsSeconds, 5, 300),
            MaxCreditsSeconds = Math.Clamp(o.MaxCreditsSeconds, 30, 900),
            MinRecapSeconds = Math.Clamp(o.MinRecapSeconds, 1, 600),
            MaxRecapSeconds = Math.Clamp(o.MaxRecapSeconds, 10, 900),
            MinPreviewSeconds = Math.Clamp(o.MinPreviewSeconds, 1, 600),
            MaxPreviewSeconds = Math.Clamp(o.MaxPreviewSeconds, 10, 900),
            SearchMinutes = Math.Clamp(o.SearchMinutes, 3, 30),
            SearchPercent = Math.Clamp(o.SearchPercent, 5, 100),
            SubtitleRecaps = o.SubtitleRecaps && o.FindRecaps,
            SubtitlePreviews = o.SubtitlePreviews && o.FindPreviews,
            SubtitleRecapPattern = o.SubtitleRecapPattern ?? string.Empty,
            SubtitlePreviewPattern = o.SubtitlePreviewPattern ?? string.Empty,
            SubtitleLanguages = o.SubtitleLanguages ?? string.Empty,
            RecapStartsAtLine = o.RecapStartsAtLine,
            RecapEndsAtBlack = o.RecapEndsAtBlack,
            CreditsByBlack = o.CreditsByBlack,
            BlackPercent = Math.Clamp(o.BlackPercent, 1, 100),
            BlackThreshold = Math.Clamp(o.BlackThreshold, 1, 255),
            SnapToChapters = o.SnapToChapters,
            SnapToSilence = o.SnapToSilence,
            SnapToKeyframe = o.SnapToKeyframe,
            SnapInwardSeconds = Math.Clamp(o.SnapInwardSeconds, 0, 30),
            SnapOutwardSeconds = Math.Clamp(o.SnapOutwardSeconds, 0, 30),
            EndSnapSeconds = Math.Clamp(o.EndSnapSeconds, 0, 60),
            SilenceDecibels = Math.Clamp(o.SilenceDecibels, -90, -10),
            SilenceSeconds = Math.Clamp(o.SilenceSeconds, 0.05, 5),
            MaxBitDifference = Math.Clamp(o.MaxBitDifference, 1, 14),
            MaxGapSeconds = Math.Clamp(o.MaxGapSeconds, 0.1, 10),
            AudioLanguage = o.AudioLanguage ?? string.Empty,
            PreferMostChannels = o.PreferMostChannels
        };
}
