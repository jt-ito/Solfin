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
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds the intro and the credits of episodes that have no chapters, by comparing the episodes of a season with each
/// other (see <see cref="SeasonAnalyzer"/>). A season is analyzed once, the first time one of its episodes is asked
/// about, and again only when its episodes change.
/// </summary>
public sealed class IntroCreditsSegmentProvider : IMediaSegmentProvider, ISegmentDetectionDiagnostics, IDisposable
{
    // Changing how things are found means everything has to be found again
    private const int AnalysisVersion = 2;

    // A season with fewer episodes than this is compared with some episodes of the other seasons of the series as well
    private const int EnoughEpisodes = 6;
    private const int MostOtherEpisodes = 4;

    private readonly IServiceProvider _services;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IApplicationPaths _applicationPaths;
    private readonly ILogger<IntroCreditsSegmentProvider> _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _seasonLocks = new();
    private readonly ConcurrentDictionary<Guid, SeasonResult> _results = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="IntroCreditsSegmentProvider"/> class.
    /// </summary>
    /// <param name="services">The service provider; the library manager is not asked for until it is needed.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="logger">The logger.</param>
    public IntroCreditsSegmentProvider(
        IServiceProvider services,
        IMediaEncoder mediaEncoder,
        IApplicationPaths applicationPaths,
        ILogger<IntroCreditsSegmentProvider> logger)
    {
        _services = services;
        _mediaEncoder = mediaEncoder;
        _applicationPaths = applicationPaths;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => SegmentDetectionInfo.ProviderName;

    private string Folder => Path.Join(_applicationPaths.CachePath, "segment-detection");

    /// <inheritdoc />
    public ValueTask<bool> Supports(BaseItem item)
    {
        // Only episodes of a season that has the others to be compared with, and only those without chapters of their own
        var supported = item is Episode { SeasonId: var seasonId, ParentIndexNumber: not 0 } episode
            && !seasonId.Equals(Guid.Empty)
            && episode.IsFileProtocol
            && episode.RunTimeTicks > 0
            && !HasChapters(episode);

        return ValueTask.FromResult(supported);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var libraryManager = _services.GetRequiredService<ILibraryManager>();
        if (libraryManager.GetItemById(request.ItemId) is not Episode episode)
        {
            return [];
        }

        var result = await GetSeasonAsync(libraryManager, episode.SeasonId, cancellationToken).ConfigureAwait(false);
        if (!result.Segments.TryGetValue(episode.Id, out var segments))
        {
            return [];
        }

        return segments
            .Select(s => new MediaSegmentDto { ItemId = episode.Id, Type = s.Type, StartTicks = s.StartTicks, EndTicks = s.EndTicks })
            .ToArray();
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
        foreach (var gate in _seasonLocks.Values)
        {
            gate.Dispose();
        }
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

    private static string Version(Episode episode)
    {
        var info = new FileInfo(episode.Path);
        return FormattableString.Invariant($"{info.Length}{info.LastWriteTimeUtc.Ticks}");
    }

    private static string Signature(IReadOnlyList<Episode> episodes)
    {
        var text = new StringBuilder().Append(AnalysisVersion);
        foreach (var episode in episodes.OrderBy(e => e.Id))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{episode.Id:N}:{Version(episode)}");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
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

    private bool HasChapters(Episode episode)
    {
        // A chapter with a name is one somebody (or the file) put there; the ones made up every few minutes have none
        return _services.GetRequiredService<IChapterManager>().GetChapters(episode.Id).Count(c => !string.IsNullOrWhiteSpace(c.Name)) > 1;
    }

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
            var own = libraryManager
                .GetItemList(new InternalItemsQuery
                {
                    ParentId = seasonId,
                    IncludeItemTypes = [BaseItemKind.Episode],
                    IsVirtualItem = false,
                    Recursive = false
                })
                .OfType<Episode>()
                .Where(e => e.IsFileProtocol && e.RunTimeTicks > 0 && File.Exists(e.Path))
                .ToList();

            var others = own.Count > 0 ? OtherSeasons(libraryManager, own[0], own.Count) : [];
            var all = own.Concat(others).ToList();

            var signature = Signature(all);
            if (_results.TryGetValue(seasonId, out var known) && known.Signature == signature)
            {
                return known;
            }

            var result = await ReadFileAsync(FileOf(seasonId), cancellationToken).ConfigureAwait(false);
            if (result is null || result.Signature != signature)
            {
                result = await AnalyzeAsync(seasonId, own, others, signature, cancellationToken).ConfigureAwait(false);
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

    private async Task<SeasonResult> AnalyzeAsync(Guid seasonId, IReadOnlyList<Episode> own, IReadOnlyList<Episode> others, string signature, CancellationToken cancellationToken)
    {
        var name = own.Count > 0 ? $"{own[0].SeriesName} - {own[0].SeasonName}" : "a season";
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

        var started = DateTime.UtcNow;
        var analyzer = new SeasonAnalyzer(
            new FfmpegSampleReader(_mediaEncoder),
            _logger,
            Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            new FileFingerprintStore(Path.Join(Folder, "fingerprints")),
            Trace);

        var files = own.Concat(others)
            .Select(e => new EpisodeFile(e.Id, e.Path, TimeSpan.FromTicks(e.RunTimeTicks!.Value).TotalSeconds, Version(e)))
            .ToList();
        var found = await analyzer.AnalyzeAsync(files, cancellationToken).ConfigureAwait(false);

        // Only the episodes of the season itself get segments, the others were only there to compare with
        var segments = own
            .Where(e => found.ContainsKey(e.Id))
            .ToDictionary(
                e => e.Id,
                e => found[e.Id]
                    .Select(s => new StoredSegment(s.Type, TimeSpan.FromSeconds(s.StartSeconds).Ticks, TimeSpan.FromSeconds(s.EndSeconds).Ticks))
                    .ToList());

        Trace(FormattableString.Invariant($"Done in {(DateTime.UtcNow - started).TotalSeconds:0} seconds: found something in {segments.Count} of {own.Count} episodes"));
        _logger.LogInformation("Found an intro or credits in {Found} of {Count} episodes of {Season}", segments.Count, own.Count, name);

        var names = own.ToDictionary(e => e.Id, e => Path.GetFileName(e.Path));
        return new SeasonResult(seasonId, signature, name, DateTime.UtcNow, segments, names, trace);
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
        List<string> Trace);
}
