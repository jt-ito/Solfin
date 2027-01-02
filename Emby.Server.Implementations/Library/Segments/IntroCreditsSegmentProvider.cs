using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.MediaSegments;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds the intro and the credits of episodes whose chapters do not name them, by comparing the episodes of a season with each
/// other (see <see cref="SeasonAnalyzer"/>). A season is analyzed once, the first time one of its episodes is asked
/// about, and again only when its episodes change.
/// </summary>
public sealed class IntroCreditsSegmentProvider : IMediaSegmentProvider, ISegmentDetectionDiagnostics, IDisposable
{
    // Changing how things are found means everything has to be found again
    private const int AnalysisVersion = 2;

    private const string FolderName = "segment-detection";

    // A season with fewer episodes than this is compared with some episodes of the other seasons of the series as well
    private const int EnoughEpisodes = 6;
    private const int MostOtherEpisodes = 4;

    private readonly IServiceProvider _services;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly ILogger<IntroCreditsSegmentProvider> _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _seasonLocks = new();
    private readonly ConcurrentDictionary<Guid, SeasonResult> _results = new();
    private readonly ConcurrentDictionary<(int Files, int Decoders, bool Card), AnalysisLimits> _limits = new();
    private readonly Lazy<string> _folder;

    /// <summary>
    /// Initializes a new instance of the <see cref="IntroCreditsSegmentProvider"/> class.
    /// </summary>
    /// <param name="services">The service provider; the library manager is not asked for until it is needed.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="logger">The logger.</param>
    public IntroCreditsSegmentProvider(
        IServiceProvider services,
        IMediaEncoder mediaEncoder,
        IApplicationPaths applicationPaths,
        IServerConfigurationManager configurationManager,
        ILogger<IntroCreditsSegmentProvider> logger)
    {
        _services = services;
        _mediaEncoder = mediaEncoder;
        _configurationManager = configurationManager;
        _logger = logger;
        _folder = new(() => MoveOutOfCache(Path.Join(applicationPaths.CachePath, FolderName), Path.Join(applicationPaths.DataPath, FolderName), logger));
    }

    /// <inheritdoc />
    public string Name => SegmentDetectionInfo.ProviderName;

    /// <summary>
    /// Gets what is told how far the analysis of a season is, from 0 to 1, by whoever asks for the segments of its first episode.
    /// </summary>
    internal static AsyncLocal<Action<double>?> SeasonProgress { get; } = new();

    private IntroDetectionOptions Options => _configurationManager.Configuration.IntroDetectionOptions;

    private string Folder => _folder.Value;

    /// <inheritdoc />
    public ValueTask<bool> Supports(BaseItem item)
    {
        // Only those with something left to find
        var options = Options;
        var supported = CanDetect(item, options)
            && !(item is Episode episode
                && !options.PreferDetection
                && !options.SubtitleRecaps
                && !options.SubtitlePreviews
                && FromChapters(episode) is var known
                && known.Contains(MediaSegmentType.Intro)
                && known.Contains(MediaSegmentType.Outro));

        return ValueTask.FromResult(supported);
    }

    /// <summary>
    /// Whether something can be found in an item: an episode, which has the others of its season to be compared with, or a film.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="options">The options.</param>
    /// <returns>Whether it can.</returns>
    internal static bool CanDetect(BaseItem item, IntroDetectionOptions options)
        => item.IsFileProtocol && item.RunTimeTicks > 0 && item switch
        {
            Episode episode => !episode.SeasonId.Equals(Guid.Empty) && (episode.ParentIndexNumber != 0 || options.AnalyzeSpecials),
            Movie => options.FindFilmCredits,
            _ => false
        };

    /// <summary>
    /// Gets the episodes of a season. Those that lie directly in the folder of the series are not children of their season, so
    /// they are looked for in the series.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="seasonId">The season.</param>
    /// <returns>The episodes, in order.</returns>
    internal static IEnumerable<Episode> EpisodesOf(ILibraryManager libraryManager, Guid seasonId)
        => libraryManager
            .GetItemList(new InternalItemsQuery
            {
                AncestorIds = [libraryManager.GetItemById(seasonId) is Season { SeriesId: var seriesId } && !seriesId.Equals(Guid.Empty) ? seriesId : seasonId],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true
            })
            .OfType<Episode>()
            .Where(e => e.SeasonId.Equals(seasonId))
            .OrderBy(e => e.IndexNumber);

    /// <inheritdoc />
    public async Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var libraryManager = _services.GetRequiredService<ILibraryManager>();
        var options = Options;
        if (libraryManager.GetItemById(request.ItemId) is not { RunTimeTicks: { } length } item || !CanDetect(item, options) || SegmentOutput.IsExcluded(item, options))
        {
            return [];
        }

        var result = item is Episode { SeasonId: var seasonId }
            ? await GetSeasonAsync(libraryManager, seasonId, cancellationToken).ConfigureAwait(false)
            : await GetFilmAsync(item, options, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<MediaSegmentDto> found = result.Segments.GetValueOrDefault(item.Id, [])
            .ConvertAll(s => new MediaSegmentDto { ItemId = item.Id, Type = s.Type, StartTicks = s.StartTicks, EndTicks = s.EndTicks });
        if (item is not Episode episode)
        {
            return SegmentOutput.Finish(found, options, null, length);
        }

        var chapters = ChapterSegments.Find(_services.GetRequiredService<IChapterManager>().GetChapters(episode.Id), length, options);
        if (options.PreferDetection)
        {
            // The chapters only fill in what was not found
            found = [.. found, .. chapters.Where(c => found.All(f => f.Type != c.Type))];
            found = SegmentOutput.WithPreview(found, options, length);
        }
        else
        {
            // What the chapters say is exact, and would be offered twice otherwise
            found = found.Where(f => chapters.All(c => c.Type != f.Type)).ToList();
            if (chapters.All(c => c.Type is not (MediaSegmentType.Outro or MediaSegmentType.Preview)))
            {
                found = SegmentOutput.WithPreview(found, options, length);
            }
        }

        return SegmentOutput.Finish(found, options, episode.IndexNumber, length);
    }

    /// <inheritdoc />
    public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken)
    {
        // Nothing is kept for single episodes: what was found is kept for the season
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SegmentDetectionReport>> GetReportsAsync(CancellationToken cancellationToken)
    {
        var reports = new List<SegmentDetectionReport>();
        if (!Directory.Exists(Folder))
        {
            return reports;
        }

        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            var saved = await ReadFileAsync(file, cancellationToken).ConfigureAwait(false);
            if (saved is not null)
            {
                reports.Add(ReportOf(saved));
            }
        }

        return reports.OrderByDescending(r => r.AnalyzedAt).ToList();
    }

    /// <inheritdoc />
    public async Task<SegmentDetectionReport?> ReanalyzeAsync(Guid seasonId, CancellationToken cancellationToken)
    {
        var libraryManager = _services.GetRequiredService<ILibraryManager>();
        if (libraryManager.GetItemById(seasonId) is not Season)
        {
            return null;
        }

        _results.TryRemove(seasonId, out _);
        TryDelete(FileOf(seasonId));
        return ReportOf(await GetSeasonAsync(libraryManager, seasonId, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public void ForgetAll()
    {
        _results.Clear();
        if (Directory.Exists(Folder))
        {
            foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
            {
                TryDelete(file);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var gate in _seasonLocks.Values.Concat<IDisposable>(_limits.Values))
        {
            gate.Dispose();
        }
    }

    /// <summary>
    /// Moves what was found to the data folder. It used to be in the cache, where everything is deleted after 30 days, and then
    /// the whole library had to be listened to again.
    /// </summary>
    /// <param name="old">The folder in the cache.</param>
    /// <param name="folder">The folder to use.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The new folder, or the old one when it could not be moved.</returns>
    internal static string MoveOutOfCache(string old, string folder, ILogger logger)
    {
        try
        {
            if (Directory.Exists(old))
            {
                // File by file, as the cache can be on another disk
                foreach (var file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories).ToList())
                {
                    var target = Path.Join(folder, Path.GetRelativePath(old, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(file, target, true);
                }

                Directory.Delete(old, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not move the found intros and credits from {Old} to {New}", old, folder);
        }

        return folder;
    }

    private static SegmentDetectionReport ReportOf(SeasonResult result)
    {
        var found = result.Segments
            .SelectMany(e => e.Value.Select(s => FormattableString.Invariant(
                $"{result.Names.GetValueOrDefault(e.Key, e.Key.ToString())}: {s.Type} {Clock(s.StartTicks)} - {Clock(s.EndTicks)}")))
            .Order()
            .ToList();
        return new SegmentDetectionReport(result.SeasonId, result.Name, result.AnalyzedAt, found, result.Trace);
    }

    private static string Clock(long ticks)
    {
        var span = TimeSpan.FromTicks(ticks);
        return FormattableString.Invariant($"{(int)span.TotalMinutes}:{span.Seconds:00}.{span.Milliseconds / 100}");
    }

    private static string Version(BaseItem episode)
    {
        var info = new FileInfo(episode.Path);
        return FormattableString.Invariant($"{info.Length}{info.LastWriteTimeUtc.Ticks}");
    }

    // What was found stays valid while the files stay the same and, unless it is to be kept anyway, the settings do
    private static bool IsUpToDate(SeasonResult? result, IReadOnlyList<BaseItem> items, DetectionSettings settings, bool keep)
    {
        if (result is null)
        {
            return false;
        }

        var files = FilesHash(items);
        return result.Signature == Signature(files, settings)
            || (keep && (result.Signature.Split(':')[0] == files || result.Signature == EarlierSignature(items, settings)));
    }

    // The episodes that do not have to be looked at again because another one was added. With few episodes the new one can make
    // the others better, and one that misses something can now find it.
    private static Dictionary<Guid, List<StoredSegment>> DoneBefore(SeasonResult? result, IReadOnlyList<BaseItem> own, DetectionSettings settings, string signature, bool keep)
    {
        if (result?.Versions is not { Count: >= EnoughEpisodes } versions
            || (!keep && result.Signature.Split(':').ElementAtOrDefault(1) != signature.Split(':').ElementAtOrDefault(1)))
        {
            return [];
        }

        return own
            .Where(e => versions.GetValueOrDefault(e.Id) == Version(e)
                && result.Segments.TryGetValue(e.Id, out var found)
                && (!settings.Intros || found.Exists(s => s.Type == MediaSegmentType.Intro))
                && (!settings.Credits || found.Exists(s => s.Type == MediaSegmentType.Outro)))
            .ToDictionary(e => e.Id, e => result.Segments[e.Id]);
    }

    // Left out when nothing was changed, so that what was found before there were settings is kept
    private static string Signature(string files, DetectionSettings settings)
        => settings == new DetectionSettings() ? files : files + ":" + Hash(settings.ToString());

    // The first version with settings mixed them with the files
    private static string EarlierSignature(IReadOnlyList<BaseItem> items, DetectionSettings settings)
        => FilesHash(items, $"|DetectionSettings {{ Intros = {settings.Intros}, Credits = {settings.Credits}, MaxIntroSeconds = 150, MaxCreditsSeconds = 300, SearchMinutes = 13 }}");

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string FilesHash(IReadOnlyList<BaseItem> episodes, string more = "")
    {
        var text = new StringBuilder().Append(AnalysisVersion);
        foreach (var episode in episodes.OrderBy(e => e.Id))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{episode.Id:N}:{Version(episode)}");
        }

        return Hash(text.Append(more).ToString());
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // It is only kept to save time
        }
    }

    private string FileOf(Guid seasonId) => Path.Join(Folder, seasonId.ToString("N", CultureInfo.InvariantCulture) + ".json");

    private HashSet<MediaSegmentType> FromChapters(Episode episode)
        => ChapterSegments.Find(_services.GetRequiredService<IChapterManager>().GetChapters(episode.Id), episode.RunTimeTicks ?? 0, Options).Select(s => s.Type).ToHashSet();

    // Episodes of the other seasons of the series, for a season that has too few to be compared with each other. The same
    // music is often used across seasons, and when it is not nothing is lost but a little time.
    private List<Episode> OtherSeasons(ILibraryManager libraryManager, Episode own, int have)
    {
        if (have >= EnoughEpisodes || own.SeriesId.Equals(Guid.Empty))
        {
            return [];
        }

        var wanted = Math.Min(MostOtherEpisodes, EnoughEpisodes + 2 - have);
        var seasonIndex = own.ParentIndexNumber ?? 1;
        return libraryManager
            .GetItemList(new InternalItemsQuery
            {
                AncestorIds = [own.SeriesId],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true
            })
            .OfType<Episode>()
            .Where(e => !e.SeasonId.Equals(own.SeasonId) && e.ParentIndexNumber is > 0 && e.IsFileProtocol && e.RunTimeTicks > 0 && File.Exists(e.Path))
            .OrderBy(e => Math.Abs(e.ParentIndexNumber!.Value - seasonIndex))
            .ThenBy(e => e.ParentIndexNumber)
            .ThenBy(e => e.IndexNumber)
            .Take(wanted)
            .ToList();
    }

    private async Task<SeasonResult> GetSeasonAsync(ILibraryManager libraryManager, Guid seasonId, CancellationToken cancellationToken)
    {
        var gate = _seasonLocks.GetOrAdd(seasonId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var own = EpisodesOf(libraryManager, seasonId)
                .Where(e => e.IsFileProtocol && e.RunTimeTicks > 0 && File.Exists(e.Path))
                .ToList();

            var others = own.Count > 0 ? OtherSeasons(libraryManager, own[0], own.Count) : [];
            var all = own.Concat(others).ToList();

            // What the chapters of every episode name does not have to be looked for
            var options = Options;
            var known = options.PreferDetection ? [new HashSet<MediaSegmentType>()] : own.ConvertAll(FromChapters);
            var settings = DetectionSettings.From(options);
            settings = settings with
            {
                Intros = settings.Intros && !known.TrueForAll(k => k.Contains(MediaSegmentType.Intro)),
                Credits = settings.Credits && !known.TrueForAll(k => k.Contains(MediaSegmentType.Outro))
            };

            if (_results.TryGetValue(seasonId, out var earlier) && IsUpToDate(earlier, all, settings, options.KeepExistingAnalysis))
            {
                return earlier;
            }

            var result = await ReadFileAsync(FileOf(seasonId), cancellationToken).ConfigureAwait(false);
            if (result is null || !IsUpToDate(result, all, settings, options.KeepExistingAnalysis))
            {
                var signature = Signature(FilesHash(all), settings);
                var done = DoneBefore(result, own, settings, signature, options.KeepExistingAnalysis);
                result = await AnalyzeAsync(seasonId, own, others, settings, signature, done, cancellationToken).ConfigureAwait(false);
                await SaveAsync(FileOf(seasonId), result, cancellationToken).ConfigureAwait(false);
            }

            _results[seasonId] = result;
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SeasonResult> AnalyzeAsync(Guid seasonId, IReadOnlyList<BaseItem> own, IReadOnlyList<Episode> others, DetectionSettings settings, string signature, Dictionary<Guid, List<StoredSegment>> done, CancellationToken cancellationToken)
    {
        var name = own.Count > 0 ? own[0] is Episode first ? $"{first.SeriesName} - {first.SeasonName}" : own[0].Name : "a season";
        var trace = new List<string>();
        void Trace(string line)
        {
            lock (trace)
            {
                trace.Add(line);
            }
        }

        _logger.LogInformation("Looking for intros and credits in {Count} episodes of {Season} (and {Others} of other seasons to compare with)", own.Count, name, others.Count);
        Trace($"{name}: {own.Count} episodes, plus {others.Count} from other seasons to compare with");
        foreach (var other in others)
        {
            Trace($"  from another season: {other.SeasonName} {Path.GetFileName(other.Path)}");
        }

        if (done.Count > 0)
        {
            Trace($"  {done.Count} episodes were done before and are only compared with");
        }

        var started = DateTime.UtcNow;
        var options = Options;
        var filesAtOnce = MachineLimits.FilesAtOnce(options);
        var analyzer = new SeasonAnalyzer(
            new FfmpegSampleReader(_mediaEncoder, options, _logger),
            _logger,
            _limits.GetOrAdd((filesAtOnce, MachineLimits.DecodersAtOnce(options), FfmpegSampleReader.UsesCard(options, _mediaEncoder)), n => new AnalysisLimits(n.Files, n.Decoders, n.Card)),
            settings,
            new FileFingerprintStore(Path.Join(Folder, "fingerprints"), settings.SearchMinutes, settings.SearchPercent),
            Trace);

        var files = new List<EpisodeFile>();
        foreach (var item in own)
        {
            files.Add(await FileOfAsync(item, settings, !done.ContainsKey(item.Id), cancellationToken).ConfigureAwait(false));
        }

        foreach (var item in others)
        {
            files.Add(await FileOfAsync(item, settings, false, cancellationToken).ConfigureAwait(false));
        }

        var found = await analyzer.AnalyzeAsync(files, cancellationToken, SeasonProgress.Value).ConfigureAwait(false);

        // Only the episodes of the season itself get segments, the others were only there to compare with
        var segments = own
            .Where(e => found.ContainsKey(e.Id))
            .ToDictionary(
                e => e.Id,
                e => found[e.Id]
                    .Select(s => new StoredSegment(s.Type, TimeSpan.FromSeconds(s.StartSeconds).Ticks, TimeSpan.FromSeconds(s.EndSeconds).Ticks))
                    .ToList());
        foreach (var (id, earlier) in done)
        {
            segments[id] = earlier;
        }

        Trace(FormattableString.Invariant($"Done in {(DateTime.UtcNow - started).TotalSeconds:0} seconds: found something in {segments.Count} of {own.Count} episodes"));
        _logger.LogInformation("Found an intro or credits in {Found} of {Count} episodes of {Season}", segments.Count, own.Count, name);

        var names = own.ToDictionary(e => e.Id, e => Path.GetFileName(e.Path));
        return new SeasonResult(seasonId, signature, name, DateTime.UtcNow, segments, names, trace, own.ToDictionary(e => e.Id, Version));
    }

    // A film has nothing to be compared with, so only black credits can be found
    private async Task<SeasonResult> GetFilmAsync(BaseItem film, IntroDetectionOptions options, CancellationToken cancellationToken)
    {
        var settings = DetectionSettings.From(options) with
        {
            Intros = false,
            CreditsByBlack = true,
            MaxCreditsSeconds = Math.Clamp(options.MaxFilmCreditsSeconds, 30, 3600),
            SubtitleRecaps = false,
            SubtitlePreviews = false
        };
        BaseItem[] items = [film];
        var result = await ReadFileAsync(FileOf(film.Id), cancellationToken).ConfigureAwait(false);
        if (result is null || !IsUpToDate(result, items, settings, options.KeepExistingAnalysis))
        {
            result = await AnalyzeAsync(film.Id, items, [], settings, Signature(FilesHash(items), settings), [], cancellationToken).ConfigureAwait(false);
            await SaveAsync(FileOf(film.Id), result, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<EpisodeFile> FileOfAsync(BaseItem item, DetectionSettings settings, bool isWanted, CancellationToken cancellationToken)
    {
        var duration = TimeSpan.FromTicks(item.RunTimeTicks!.Value).TotalSeconds;
        var lines = isWanted && (settings.SubtitleRecaps || settings.SubtitlePreviews)
            ? await ReadSubtitlesAsync(item, settings.SubtitleLanguages, cancellationToken).ConfigureAwait(false)
            : [];
        return new EpisodeFile(item.Id, item.Path, duration, Version(item))
        {
            IsWanted = isWanted,
            AudioStream = SubtitleSegments.ChooseAudio(item.GetMediaStreams(), settings.AudioLanguage, settings.PreferMostChannels),
            Chapters = settings.SnapToChapters && item is Episode
                ? _services.GetRequiredService<IChapterManager>().GetChapters(item.Id).Select(c => TimeSpan.FromTicks(c.StartPositionTicks).TotalSeconds).ToArray()
                : [],
            RecapLine = settings.SubtitleRecaps ? SubtitleSegments.FindRecap(lines, settings.SubtitleRecapPattern, settings.SearchMinutes * 60) : null,
            PreviewLine = settings.SubtitlePreviews ? SubtitleSegments.FindPreview(lines, settings.SubtitlePreviewPattern, duration - settings.MaxPreviewSeconds) : null
        };
    }

    private async Task<IReadOnlyList<(double Start, string Text)>> ReadSubtitlesAsync(BaseItem item, string languages, CancellationToken cancellationToken)
    {
        if (SubtitleSegments.ChooseSubtitles(item.GetMediaStreams(), languages) is not { } stream)
        {
            return [];
        }

        try
        {
            var json = await _services.GetRequiredService<ISubtitleEncoder>()
                .GetSubtitles(item, item.Id.ToString("N", CultureInfo.InvariantCulture), stream.Index, "json", 0, 0, true, cancellationToken)
                .ConfigureAwait(false);
            await using (json.ConfigureAwait(false))
            {
                return await SubtitleSegments.ParseAsync(json, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not read the subtitles of {Path}", item.Path);
            return [];
        }
    }

    private async Task<SeasonResult?> ReadFileAsync(string file, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }

            var stream = File.OpenRead(file);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<SeasonResult>(stream, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "Could not read what was found earlier in {File}", file);
            return null;
        }
    }

    private async Task SaveAsync(string file, SeasonResult result, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var stream = File.Create(file);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, result, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not keep what was found in {File}", file);
        }
    }

    private sealed record StoredSegment(MediaSegmentType Type, long StartTicks, long EndTicks);

    private sealed record SeasonResult(
        Guid SeasonId,
        string Signature,
        string Name,
        DateTime AnalyzedAt,
        Dictionary<Guid, List<StoredSegment>> Segments,
        Dictionary<Guid, string> Names,
        List<string> Trace,
        Dictionary<Guid, string>? Versions = null);
}
