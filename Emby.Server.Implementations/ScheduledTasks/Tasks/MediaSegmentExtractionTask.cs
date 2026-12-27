using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library.Segments;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Task to obtain media segments.
/// </summary>
public class MediaSegmentExtractionTask : IScheduledTask
{
    /// <summary>
    /// The library manager.
    /// </summary>
    private readonly ILibraryManager _libraryManager;
    private readonly ILocalizationManager _localization;
    private readonly IMediaSegmentManager _mediaSegmentManager;
    private readonly IServerConfigurationManager _configurationManager;
    private static readonly BaseItemKind[] _itemTypes = [BaseItemKind.Episode, BaseItemKind.Movie, BaseItemKind.Audio, BaseItemKind.AudioBook];

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaSegmentExtractionTask" /> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="localization">The localization manager.</param>
    /// <param name="mediaSegmentManager">The segment manager.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    public MediaSegmentExtractionTask(
        ILibraryManager libraryManager,
        ILocalizationManager localization,
        IMediaSegmentManager mediaSegmentManager,
        IServerConfigurationManager configurationManager)
    {
        _libraryManager = libraryManager;
        _localization = localization;
        _mediaSegmentManager = mediaSegmentManager;
        _configurationManager = configurationManager;
    }

    /// <inheritdoc/>
    public string Name => _localization.GetLocalizedString("TaskExtractMediaSegments");

    /// <inheritdoc/>
    public string Description
    {
        get
        {
            var description = _localization.GetLocalizedString("TaskExtractMediaSegmentsDescription");
            var off = _libraryManager.GetUserRootFolder().Children
                .OfType<CollectionFolder>()
                .Where(f => f.CollectionType is null or CollectionType.tvshows)
                .Where(f => !(_libraryManager.GetLibraryOptions(f).EnabledMediaSegmentProviders ?? []).Contains(SegmentDetectionInfo.ProviderName, StringComparer.OrdinalIgnoreCase))
                .Select(f => f.Name)
                .ToList();

            return off.Count == 0
                ? description
                : description + " " + string.Format(CultureInfo.CurrentCulture, _localization.GetLocalizedString("TaskExtractMediaSegmentsOff"), string.Join(", ", off));
        }
    }

    /// <inheritdoc/>
    public string Category => _localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc/>
    public string Key => "TaskExtractMediaSegments";

    /// <inheritdoc/>
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        progress.Report(0);

        var pagesize = 100;

        var query = new InternalItemsQuery
        {
            MediaTypes = [MediaType.Video, MediaType.Audio],
            IsVirtualItem = false,
            IncludeItemTypes = _itemTypes,
            DtoOptions = new DtoOptions(true),
            SourceTypes = [SourceType.Library],
            Recursive = true,
            IncludeOwnedItems = true,
            Limit = pagesize
        };

        var numberOfVideos = _libraryManager.GetCount(query);

        var numComplete = 0d;
        var progressLock = new Lock();

        // A new season starts as soon as another one is done, so the next page is read when it is needed
        IEnumerable<IGrouping<Guid, BaseItem>> Seasons()
        {
            for (var startIndex = 0; startIndex < numberOfVideos; startIndex += pagesize)
            {
                query.StartIndex = startIndex;
                foreach (var season in _libraryManager.GetItemList(query).GroupBy(e => e.ParentId))
                {
                    yield return season;
                }
            }
        }

        // Seasons side by side; the episodes of one season in turn, as the first one analyzes all of them
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = MachineLimits.SeasonsAtOnce(_configurationManager.Configuration.IntroDetectionOptions), CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Seasons(), parallel, async (group, token) =>
        {
            // The first episode of a season takes as long as the whole season, so progress is counted along the way
            var numOfGroup = 0;
            var counted = 0d;
            void Count(double items)
            {
                lock (progressLock)
                {
                    if (items > counted)
                    {
                        numComplete += items - counted;
                        counted = items;
                        progress.Report(100d * numComplete / numberOfVideos);
                    }
                }
            }

            var groupSize = group.Count();
            IntroCreditsSegmentProvider.SeasonProgress.Value = part => Count(part * groupSize);

            foreach (var item in group)
            {
                token.ThrowIfCancellationRequested();

                // Only local files supported
                if (item.IsFileProtocol && File.Exists(item.Path))
                {
                    var libraryOptions = _libraryManager.GetLibraryOptions(item);
                    await _mediaSegmentManager.RunSegmentPluginProviders(item, libraryOptions, false, token).ConfigureAwait(false);
                }

                Count(++numOfGroup);
            }
        }).ConfigureAwait(false);

        progress.Report(100);
    }

    /// <inheritdoc/>
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(12).Ticks
        };
    }
}
