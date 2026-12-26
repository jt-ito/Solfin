using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library.Segments;
using Emby.Server.Implementations.ScheduledTasks.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Trickplay;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Providers.Trickplay;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.EntryPoints;

/// <summary>
/// Makes the seek previews of videos that were just added and looks for their intros and credits, in the libraries that want it.
/// </summary>
public sealed class NewVideosHost : BackgroundService
{
    // More than this is a new library, which is left to the scheduled tasks, as those show how far they are
    private const int MostAtOnce = 100;

    // A video whose length is not known by then is broken, or its details could not be read
    private const int MostRounds = 10;

    private readonly ILibraryManager _libraryManager;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IMediaSegmentManager _segmentManager;
    private readonly ITrickplayManager _trickplayManager;
    private readonly ITaskManager _taskManager;
    private readonly ILogger<NewVideosHost> _logger;

    // The videos that were added, and how many times they were not ready
    private readonly ConcurrentDictionary<Guid, int> _added = new();
    private long _lastAdded;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewVideosHost"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="segmentManager">The segment manager.</param>
    /// <param name="trickplayManager">The trickplay manager.</param>
    /// <param name="taskManager">The task manager.</param>
    /// <param name="logger">The logger.</param>
    public NewVideosHost(
        ILibraryManager libraryManager,
        IServerConfigurationManager configurationManager,
        IMediaSegmentManager segmentManager,
        ITrickplayManager trickplayManager,
        ITaskManager taskManager,
        ILogger<NewVideosHost> logger)
    {
        _libraryManager = libraryManager;
        _configurationManager = configurationManager;
        _segmentManager = segmentManager;
        _trickplayManager = trickplayManager;
        _taskManager = taskManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets or sets how long nothing has to be added before it starts, so that a season is done as a whole and the details of the videos are read.
    /// </summary>
    internal TimeSpan Quiet { get; set; } = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemAdded;
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(Quiet / 4);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (_added.IsEmpty
                    || _libraryManager.IsScanRunning
                    || TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastAdded)) < Quiet)
                {
                    continue;
                }

                try
                {
                    await RunAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Could not prepare the videos that were added");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The server stops; what is left is done by the scheduled tasks
        }
        finally
        {
            _libraryManager.ItemAdded -= OnItemAdded;
        }
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Video { IsVirtualItem: false, IsFileProtocol: true } && (WantsSegments || WantsTrickplay(e.Item)))
        {
            _added.TryAdd(e.Item.Id, 0);
            Interlocked.Exchange(ref _lastAdded, Environment.TickCount64);
        }
    }

    private bool WantsSegments => _configurationManager.Configuration.IntroDetectionOptions.AnalyzeWhenAdded;

    private bool WantsTrickplay(BaseItem item)
        => _libraryManager.GetLibraryOptions(item) is { EnableTrickplayImageExtraction: true, ExtractTrickplayImagesWhenAdded: true };

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var added = _added.ToArray();
        var videos = new List<Video>();
        foreach (var (id, rounds) in added)
        {
            _added.TryRemove(id, out _);
            if (_libraryManager.GetItemById(id) is not Video video)
            {
                continue;
            }

            if (video.RunTimeTicks > 0)
            {
                videos.Add(video);
            }
            else if (rounds < MostRounds)
            {
                _added.TryAdd(id, rounds + 1);
            }
        }

        // The ones that were not ready wait for another round
        Interlocked.Exchange(ref _lastAdded, Environment.TickCount64);
        if (videos.Count == 0)
        {
            return;
        }

        var forTrickplay = videos.Where(WantsTrickplay).ToList();
        if (videos.Count > MostAtOnce)
        {
            _logger.LogInformation("{Count} videos were added, which the scheduled tasks prepare", videos.Count);
            if (WantsSegments)
            {
                _taskManager.QueueIfNotRunning<MediaSegmentExtractionTask>();
            }

            if (forTrickplay.Count > 0)
            {
                _taskManager.QueueIfNotRunning<TrickplayImagesTask>();
            }

            return;
        }

        _logger.LogInformation("Preparing {Count} videos that were added", videos.Count);
        if (WantsSegments)
        {
            // What is found in a new episode can also complete the others of its season, which are remembered and take no time
            var seasons = videos.OfType<Episode>().Select(e => e.SeasonId).Where(id => !id.Equals(Guid.Empty)).Distinct().ToList();
            var items = seasons
                .SelectMany(id => _libraryManager.GetItemList(new InternalItemsQuery { ParentId = id, IncludeItemTypes = [BaseItemKind.Episode], IsVirtualItem = false }))
                .Concat(videos)
                .DistinctBy(i => i.Id);
            foreach (var item in items)
            {
                await TryAsync(item, () => _segmentManager.RunSegmentPluginProviders(item, _libraryManager.GetLibraryOptions(item), false, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var video in forTrickplay)
        {
            await TryAsync(video, () => _trickplayManager.RefreshTrickplayDataAsync(video, false, _libraryManager.GetLibraryOptions(video), cancellationToken), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TryAsync(BaseItem item, Func<Task> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not prepare {Path}", item.Path);
        }
    }
}
