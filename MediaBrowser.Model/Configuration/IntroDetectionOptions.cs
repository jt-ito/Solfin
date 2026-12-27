#pragma warning disable CA1819 // The options are read from and written to XML and JSON

using System.Diagnostics;

namespace MediaBrowser.Model.Configuration;

/// <summary>
/// How intros, credits, recaps, previews and commercials are looked for and offered. They follow the options of the Intro
/// Skipper plugin, as far as they mean something for the detection of this server.
/// </summary>
public class IntroDetectionOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether to look for intros.
    /// </summary>
    public bool FindIntros { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to look for credits.
    /// </summary>
    public bool FindCredits { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether recaps are offered.
    /// </summary>
    public bool FindRecaps { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether previews are offered.
    /// </summary>
    public bool FindPreviews { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether commercials are offered.
    /// </summary>
    public bool FindCommercials { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to look for them when something is added.
    /// </summary>
    public bool AnalyzeWhenAdded { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to listen to specials (season 0).
    /// </summary>
    public bool AnalyzeSpecials { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the first episode of a season is left without an intro to skip.
    /// </summary>
    public bool SkipFirstEpisode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to look for the credits of films, by their black pictures.
    /// </summary>
    public bool FindFilmCredits { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether what was found is kept when these options change.
    /// </summary>
    public bool KeepExistingAnalysis { get; set; } = true;

    /// <summary>
    /// Gets or sets the names of the series and films nothing is offered for.
    /// </summary>
    public string[] ExcludedTitles { get; set; } = [];

    /// <summary>
    /// Gets or sets the folders nothing is offered for.
    /// </summary>
    public string[] ExcludedPaths { get; set; } = [];

    /// <summary>
    /// Gets or sets the shortest an intro can be.
    /// </summary>
    public int MinIntroSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the length in seconds above which something is no intro.
    /// </summary>
    public int MaxIntroSeconds { get; set; } = 150;

    /// <summary>
    /// Gets or sets the shortest credits can be.
    /// </summary>
    public int MinCreditsSeconds { get; set; } = 20;

    /// <summary>
    /// Gets or sets the length in seconds above which something is no credits.
    /// </summary>
    public int MaxCreditsSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the longest the credits of a film can be.
    /// </summary>
    public int MaxFilmCreditsSeconds { get; set; } = 900;

    /// <summary>
    /// Gets or sets the shortest a recap can be.
    /// </summary>
    public int MinRecapSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the longest a recap can be.
    /// </summary>
    public int MaxRecapSeconds { get; set; } = 180;

    /// <summary>
    /// Gets or sets the shortest a preview can be.
    /// </summary>
    public int MinPreviewSeconds { get; set; } = 5;

    /// <summary>
    /// Gets or sets the longest a preview can be.
    /// </summary>
    public int MaxPreviewSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or sets the shortest a commercial can be.
    /// </summary>
    public int MinCommercialSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the longest a commercial can be.
    /// </summary>
    public int MaxCommercialSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or sets how many minutes from the start of an episode an intro is looked for.
    /// </summary>
    public int SearchMinutes { get; set; } = 13;

    /// <summary>
    /// Gets or sets how much of an episode, in percent, is read at most to look for the intro.
    /// </summary>
    public int SearchPercent { get; set; } = 55;

    /// <summary>
    /// Gets or sets a value indicating whether what was heard goes before what the chapters say.
    /// </summary>
    public bool PreferDetection { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether chapters count whatever their length is.
    /// </summary>
    public bool IgnoreChapterLengths { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the chapter names SponsorBlock gives are understood.
    /// </summary>
    public bool SponsorBlockChapters { get; set; } = true;

    /// <summary>
    /// Gets or sets the regular expression for the names of intro chapters; empty for the built-in one.
    /// </summary>
    public string IntroChapterPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the regular expression for the names of credits chapters; empty for the built-in one.
    /// </summary>
    public string CreditsChapterPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the regular expression for the names of recap chapters; empty for the built-in one.
    /// </summary>
    public string RecapChapterPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the regular expression for the names of preview chapters; empty for the built-in one.
    /// </summary>
    public string PreviewChapterPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the regular expression for the names of commercial chapters; empty for the built-in one.
    /// </summary>
    public string CommercialChapterPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether what follows the credits is a preview.
    /// </summary>
    public bool PreviewAfterCredits { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether recaps are looked for in the subtitles.
    /// </summary>
    public bool SubtitleRecaps { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether previews are looked for in the subtitles.
    /// </summary>
    public bool SubtitlePreviews { get; set; }

    /// <summary>
    /// Gets or sets the regular expression for the line that starts a recap; empty for the built-in one.
    /// </summary>
    public string SubtitleRecapPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the regular expression for the line that starts a preview; empty for the built-in one.
    /// </summary>
    public string SubtitlePreviewPattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the languages of the subtitles to read, separated by commas; empty for any.
    /// </summary>
    public string SubtitleLanguages { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether a recap starts at the line that names it and not at the start of the episode.
    /// </summary>
    public bool RecapStartsAtLine { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a recap ends where the picture turns black.
    /// </summary>
    public bool RecapEndsAtBlack { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether credits are looked for by their black pictures when comparing finds none.
    /// </summary>
    public bool CreditsByBlack { get; set; }

    /// <summary>
    /// Gets or sets how much of a picture, in percent, has to be black.
    /// </summary>
    public int BlackPercent { get; set; } = 85;

    /// <summary>
    /// Gets or sets how bright (0 to 255) a pixel can be and still count as black.
    /// </summary>
    public int BlackThreshold { get; set; } = 28;

    /// <summary>
    /// Gets or sets a value indicating whether the ends of what was heard move to a chapter close by.
    /// </summary>
    public bool SnapToChapters { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the end moves to a silence close by.
    /// </summary>
    public bool SnapToSilence { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the end moves to the closest key frame.
    /// </summary>
    public bool SnapToKeyframe { get; set; }

    /// <summary>
    /// Gets or sets how far inwards the ends can move.
    /// </summary>
    public double SnapInwardSeconds { get; set; } = 5;

    /// <summary>
    /// Gets or sets how far outwards the ends can move.
    /// </summary>
    public double SnapOutwardSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets how close to the end of the episode credits have to stop to run to the very end.
    /// </summary>
    public double EndSnapSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets how loud silence can be.
    /// </summary>
    public int SilenceDecibels { get; set; } = -50;

    /// <summary>
    /// Gets or sets how long a silence has to be.
    /// </summary>
    public double SilenceSeconds { get; set; } = 0.33;

    /// <summary>
    /// Gets or sets how many seconds of the start of an intro are played.
    /// </summary>
    public double IntroStartOffset { get; set; }

    /// <summary>
    /// Gets or sets how many seconds of the end of an intro are played.
    /// </summary>
    public double IntroEndOffset { get; set; }

    /// <summary>
    /// Gets or sets how many seconds of the start of the credits are played.
    /// </summary>
    public double CreditsStartOffset { get; set; }

    /// <summary>
    /// Gets or sets how many seconds of the end of the credits are played.
    /// </summary>
    public double CreditsEndOffset { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether an intro at the very start of the episode has its first seconds played as well.
    /// </summary>
    public bool OffsetIntroAtStart { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether credits up to the very end of the episode have their last seconds played as well.
    /// </summary>
    public bool OffsetCreditsAtEnd { get; set; }

    /// <summary>
    /// Gets or sets how many of the 32 bits of two moments of sound can differ when they are the same.
    /// </summary>
    public int MaxBitDifference { get; set; } = 10;

    /// <summary>
    /// Gets or sets how long two episodes can differ within the same music.
    /// </summary>
    public double MaxGapSeconds { get; set; } = 1.5;

    /// <summary>
    /// Gets or sets the language of the sound to listen to; empty for any.
    /// </summary>
    public string AudioLanguage { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether to listen to the default sound, or else the one with the most channels, and not to the first.
    /// </summary>
    public bool PreferMostChannels { get; set; }

    /// <summary>
    /// Gets or sets how many files are read at the same time, by all background work together; 0 for what was measured to be fastest.
    /// </summary>
    public int FilesAtOnce { get; set; }

    /// <summary>
    /// Gets or sets how many pieces of sound and video are decoded at the same time, by all seasons together; 0 for what the processor and the memory can take.
    /// </summary>
    public int DecodersAtOnce { get; set; }

    /// <summary>
    /// Gets or sets how many seasons are analyzed at the same time; 0 for what the drives and the processor can take.
    /// </summary>
    public int SeasonsAtOnce { get; set; }

    /// <summary>
    /// Gets or sets how many threads ffmpeg uses for each file; 0 shares the processor between the files decoded at the same time.
    /// </summary>
    public int FfmpegThreads { get; set; }

    /// <summary>
    /// Gets or sets how long reading one file can take before it is given up; 0 for no limit.
    /// </summary>
    public int ReadTimeoutSeconds { get; set; }

    /// <summary>
    /// Gets or sets the priority of ffmpeg.
    /// </summary>
    public ProcessPriorityClass ProcessPriority { get; set; } = ProcessPriorityClass.BelowNormal;

    /// <summary>
    /// Gets or sets a value indicating whether pictures are decoded by the graphics card, when there is one that can.
    /// It had another name while it was off by default, so that a saved "off" nobody chose does not stay.
    /// </summary>
    public bool UseGraphicsCard { get; set; } = true;

    /// <summary>
    /// Gets or sets after how many seconds the skip button hides; 0 to let it stay.
    /// </summary>
    public int ButtonHideSeconds { get; set; } = 8;

    /// <summary>
    /// Gets or sets how many seconds before the end of what is skipped the button hides.
    /// </summary>
    public int ButtonHideBeforeEndSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether intros are skipped without asking for users who did not choose.
    /// </summary>
    public bool AutoSkipIntros { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether credits are skipped without asking for users who did not choose.
    /// </summary>
    public bool AutoSkipCredits { get; set; }
}
