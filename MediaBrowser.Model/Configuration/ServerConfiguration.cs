#pragma warning disable CS1591
#pragma warning disable CA1819

using System;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.System;
using MediaBrowser.Model.Updates;

namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Represents the server configuration.
/// </summary>
public class ServerConfiguration : BaseApplicationConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ServerConfiguration" /> class.
    /// </summary>
    public ServerConfiguration()
    {
        MetadataOptions = new[]
        {
            new MetadataOptions()
            {
                ItemType = "Book"
            },
            new MetadataOptions()
            {
                ItemType = "Movie"
            },
            new MetadataOptions
            {
                ItemType = "MusicVideo",
                DisabledMetadataFetchers = new[] { "The Open Movie Database" },
                DisabledImageFetchers = new[] { "The Open Movie Database" }
            },
            new MetadataOptions
            {
                ItemType = "Series",
            },
            new MetadataOptions
            {
                ItemType = "MusicAlbum",
                DisabledMetadataFetchers = new[] { "TheAudioDB" }
            },
            new MetadataOptions
            {
                ItemType = "MusicArtist",
                DisabledMetadataFetchers = new[] { "TheAudioDB" }
            },
            new MetadataOptions
            {
                ItemType = "BoxSet"
            },
            new MetadataOptions
            {
                ItemType = "Season",
            },
            new MetadataOptions
            {
                ItemType = "Episode",
            }
        };
    }

    /// <summary>
    /// Gets or sets a value indicating whether to enable prometheus metrics exporting.
    /// </summary>
    public bool EnableMetrics { get; set; } = false;

    public bool EnableNormalizedItemByNameIds { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this instance is port authorized.
    /// </summary>
    /// <value><c>true</c> if this instance is port authorized; otherwise, <c>false</c>.</value>
    public bool IsPortAuthorized { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether quick connect is available for use on this server.
    /// </summary>
    public bool QuickConnectAvailable { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether [enable case-sensitive item ids].
    /// </summary>
    /// <value><c>true</c> if [enable case-sensitive item ids]; otherwise, <c>false</c>.</value>
    public bool EnableCaseSensitiveItemIds { get; set; } = true;

    public bool DisableLiveTvChannelUserDataName { get; set; } = true;

    /// <summary>
    /// Gets or sets the metadata path.
    /// </summary>
    /// <value>The metadata path.</value>
    public string MetadataPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the preferred metadata language.
    /// </summary>
    /// <value>The preferred metadata language.</value>
    public string PreferredMetadataLanguage { get; set; } = "en";

    /// <summary>
    /// Gets or sets the metadata country code.
    /// </summary>
    /// <value>The metadata country code.</value>
    public string MetadataCountryCode { get; set; } = "US";

    /// <summary>
    /// Gets or sets characters to be replaced with a ' ' in strings to create a sort name.
    /// </summary>
    /// <value>The sort replace characters.</value>
    public string[] SortReplaceCharacters { get; set; } = new[] { ".", "+", "%" };

    /// <summary>
    /// Gets or sets characters to be removed from strings to create a sort name.
    /// </summary>
    /// <value>The sort remove characters.</value>
    public string[] SortRemoveCharacters { get; set; } = new[] { ",", "&", "-", "{", "}", "'" };

    /// <summary>
    /// Gets or sets words to be removed from strings to create a sort name.
    /// </summary>
    /// <value>The sort remove words.</value>
    public string[] SortRemoveWords { get; set; } = new[] { "the", "a", "an" };

    /// <summary>
    /// Gets or sets the minimum percentage of an item that must be played in order for playstate to be updated.
    /// </summary>
    /// <value>The min resume PCT.</value>
    public int MinResumePct { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum percentage of an item that can be played while still saving playstate. If this percentage is crossed playstate will be reset to the beginning and the item will be marked watched.
    /// </summary>
    /// <value>The max resume PCT.</value>
    public int MaxResumePct { get; set; } = 90;

    /// <summary>
    /// Gets or sets the minimum duration that an item must have in order to be eligible for playstate updates..
    /// </summary>
    /// <value>The min resume duration seconds.</value>
    public int MinResumeDurationSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the minimum minutes of a book that must be played in order for playstate to be updated.
    /// </summary>
    /// <value>The min resume in minutes.</value>
    public int MinAudiobookResume { get; set; } = 5;

    /// <summary>
    /// Gets or sets the remaining minutes of a book that can be played while still saving playstate. If this percentage is crossed playstate will be reset to the beginning and the item will be marked watched.
    /// </summary>
    /// <value>The remaining time in minutes.</value>
    public int MaxAudiobookResume { get; set; } = 5;

    /// <summary>
    /// Gets or sets the threshold in minutes after a inactive session gets closed automatically.
    /// If set to 0 the check for inactive sessions gets disabled.
    /// </summary>
    /// <value>The close inactive session threshold in minutes. 0 to disable.</value>
    public int InactiveSessionThreshold { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automatic inactive user kicking is enabled.
    /// </summary>
    public bool AutoKickInactiveEnabled { get; set; }

    /// <summary>
    /// Gets or sets the threshold in minutes for automatic inactive user kicking.
    /// </summary>
    public int AutoKickInactiveMinutes { get; set; } = 30;

    /// <summary>
    /// Gets or sets the delay in seconds that we will wait after a file system change to try and discover what has been added/removed
    /// Some delay is necessary with some items because their creation is not atomic.  It involves the creation of several
    /// different directories and files.
    /// </summary>
    /// <value>The file watcher delay.</value>
    public int LibraryMonitorDelay { get; set; } = 60;

    /// <summary>
    /// Gets or sets the duration in seconds that we will wait after a library updated event before executing the library changed notification.
    /// </summary>
    /// <value>The library update duration.</value>
    public int LibraryUpdateDuration { get; set; } = 30;

    /// <summary>
    /// Gets or sets the maximum amount of items to cache.
    /// </summary>
    public int CacheSize { get; set; } = Environment.ProcessorCount * 100;

    /// <summary>
    /// Gets or sets the image saving convention.
    /// </summary>
    /// <value>The image saving convention.</value>
    public ImageSavingConvention ImageSavingConvention { get; set; }

    public MetadataOptions[] MetadataOptions { get; set; }

    public bool SkipDeserializationForBasicTypes { get; set; } = true;

    public string ServerName { get; set; } = string.Empty;

    public string UICulture { get; set; } = "en-US";

    public bool SaveMetadataHidden { get; set; } = false;

    public NameValuePair[] ContentTypes { get; set; } = Array.Empty<NameValuePair>();

    public int RemoteClientBitrateLimit { get; set; }

    /// <summary>
    /// Gets or sets how the upload is shared between remote viewers.
    /// </summary>
    public AdaptiveBitrateOptions AdaptiveBitrate { get; set; } = new();

    public bool EnableFolderView { get; set; } = false;

    public bool EnableGroupingMoviesIntoCollections { get; set; } = false;

    public bool EnableGroupingShowsIntoCollections { get; set; } = false;

    public bool DisplaySpecialsWithinSeasons { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Extract Subtitles task runs after every library scan.
    /// </summary>
    public bool ExtractSubtitlesAfterLibraryScan { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether the scan logs a warning for videos whose audio or video stream ends early.
    /// </summary>
    public bool WarnAboutTruncatedStreams { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether maintenance mode has been switched on by hand.
    /// </summary>
    public bool MaintenanceModeEnabled { get; set; } = false;

    /// <summary>
    /// Gets or sets when maintenance that was switched on by hand ends (UTC). Empty means until it is switched off.
    /// </summary>
    public DateTime? MaintenanceEndsAt { get; set; }

    /// <summary>
    /// Gets or sets the message shown to people during maintenance.
    /// </summary>
    public string MaintenanceMessage { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether only administrators may sign in and use the server during maintenance.
    /// </summary>
    public bool MaintenanceLockOutUsers { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether maintenance starts by itself every day.
    /// </summary>
    public bool MaintenanceScheduleEnabled { get; set; } = false;

    /// <summary>
    /// Gets or sets the time of day the daily maintenance starts, as HH:mm in the server's time zone.
    /// </summary>
    public string MaintenanceScheduleStart { get; set; } = "03:00";

    /// <summary>
    /// Gets or sets how many minutes the daily maintenance lasts.
    /// </summary>
    public int MaintenanceScheduleMinutes { get; set; } = 120;

    /// <summary>
    /// Gets or sets a value indicating whether the item pages show ratings from other sites (looked up through MDBList).
    /// </summary>
    public bool ExternalRatingsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the MDBList API key used to look up ratings. It stays on the server.
    /// </summary>
    public string MdbListApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether users can see what the others recently watched.
    /// </summary>
    public bool ActivityFeedEnabled { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether deleting a movie or episode archives it: the file is swapped for a
    /// tiny placeholder and the title stays. Off until an administrator switches it on.
    /// </summary>
    public bool ArchiveOnDeleteEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether video, audio, subtitle and attachment files are only handed to signed
    /// in users. Off by default, because some players fetch them without their token.
    /// </summary>
    public bool RequireSignInForMedia { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether users can search for and request media through Seerr (Jellyseerr or Overseerr).
    /// </summary>
    public bool SeerrEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the address of the Seerr server, for example http://seerr:5055.
    /// </summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Seerr API key. It stays on the server.
    /// </summary>
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether item pages show where a title can be watched elsewhere (TMDb / JustWatch).
    /// </summary>
    public bool ElsewhereEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether item pages show reviews from TMDb.
    /// </summary>
    public bool TmdbReviewsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the TMDb API key used for Elsewhere and reviews. It stays on the server.
    /// </summary>
    public string TmdbApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether Sonarr and Radarr are connected: links on item pages and a downloads page, for administrators.
    /// </summary>
    public bool ArrEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the address of Sonarr.
    /// </summary>
    public string SonarrUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Sonarr API key. It stays on the server.
    /// </summary>
    public string SonarrApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the address of Radarr.
    /// </summary>
    public string RadarrUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Radarr API key. It stays on the server.
    /// </summary>
    public string RadarrApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets extra links for the side menu, one per line as "Name | https://address | icon". The icon is optional.
    /// </summary>
    public string CustomMenuLinks { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether a paused video shows the title and synopsis over the picture.
    /// </summary>
    public bool PauseScreenEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets names that search should treat as the same, one group per line separated by "=" or ",",
    /// for example "Attack on Titan = AoT, Shingeki no Kyojin".
    /// </summary>
    public string SearchAliases { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the preset the Solfin features started from: "toridame" or "jellyfin". Only used to tell whether the features were changed since.
    /// </summary>
    public string FeaturePreset { get; set; } = "toridame";

    /// <summary>
    /// Gets or sets a value indicating whether the account switcher is offered.
    /// </summary>
    public bool AccountSwitcherEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the catch-up page is offered.
    /// </summary>
    public bool CatchUpEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the random title button is offered.
    /// </summary>
    public bool RandomButtonEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether bookmarks in videos are offered.
    /// </summary>
    public bool BookmarksEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether users can hide titles.
    /// </summary>
    public bool HiddenContentEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether users can lock libraries away.
    /// </summary>
    public bool PrivateLibrariesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether posters show badges for the picture size, age rating and score.
    /// </summary>
    public bool PosterBadgesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether links to other sites on a title page are drawn as badges.
    /// </summary>
    public bool LinkBadgesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the skip button says when a segment was found by the detection.
    /// </summary>
    public bool DetectedSegmentTagEnabled { get; set; } = true;

    public string[] CodecsUsed { get; set; } = Array.Empty<string>();

    public RepositoryInfo[] PluginRepositories { get; set; } = Array.Empty<RepositoryInfo>();

    public bool EnableExternalContentInSuggestions { get; set; } = true;

    public int ImageExtractionTimeoutMs { get; set; }

    public PathSubstitution[] PathSubstitutions { get; set; } = Array.Empty<PathSubstitution>();

    /// <summary>
    /// Gets or sets a value indicating whether slow server responses should be logged as a warning.
    /// </summary>
    public bool EnableSlowResponseWarning { get; set; } = true;

    /// <summary>
    /// Gets or sets the threshold for the slow response time warning in ms.
    /// </summary>
    public long SlowResponseThresholdMs { get; set; } = 500;

    /// <summary>
    /// Gets or sets the cors hosts.
    /// </summary>
    public string[] CorsHosts { get; set; } = new[] { "*" };

    /// <summary>
    /// Gets or sets the number of days we should retain activity logs.
    /// </summary>
    public int? ActivityLogRetentionDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the how the library scan fans out.
    /// </summary>
    public int LibraryScanFanoutConcurrency { get; set; }

    /// <summary>
    /// Gets or sets the how many metadata refreshes can run concurrently.
    /// </summary>
    public int LibraryMetadataRefreshConcurrency { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether clients should be allowed to upload logs.
    /// </summary>
    public bool AllowClientLogUpload { get; set; } = true;

    /// <summary>
    /// Gets or sets the dummy chapter duration in seconds, use 0 (zero) or less to disable generation altogether.
    /// </summary>
    /// <value>The dummy chapters duration.</value>
    public int DummyChapterDuration { get; set; }

    /// <summary>
    /// Gets or sets the chapter image resolution.
    /// </summary>
    /// <value>The chapter image resolution.</value>
    public ImageResolution ChapterImageResolution { get; set; } = ImageResolution.MatchSource;

    /// <summary>
    /// Gets or sets the limit for parallel image encoding.
    /// </summary>
    /// <value>The limit for parallel image encoding.</value>
    public int ParallelImageEncodingLimit { get; set; }

    /// <summary>
    /// Gets or sets the list of cast receiver applications.
    /// </summary>
    public CastReceiverApplication[] CastReceiverApplications { get; set; } = Array.Empty<CastReceiverApplication>();

    /// <summary>
    /// Gets or sets the trickplay options.
    /// </summary>
    /// <value>The trickplay options.</value>
    public TrickplayOptions TrickplayOptions { get; set; } = new TrickplayOptions();

    /// <summary>
    /// Gets or sets the options for the detection of intros and credits.
    /// </summary>
    public IntroDetectionOptions IntroDetectionOptions { get; set; } = new IntroDetectionOptions();

    /// <summary>
    /// Gets or sets a value indicating whether old authorization methods are allowed.
    /// </summary>
    public bool EnableLegacyAuthorization { get; set; }
}
