using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;
using Microsoft.Extensions.DependencyInjection;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Takes the intro and the credits of episodes from their chapters (see <see cref="ChapterSegments"/>). Nothing has to be
/// read from the files for it, so it is on in every library until it is turned off there.
/// </summary>
public sealed class ChapterSegmentProvider : IMediaSegmentProvider
{
    private readonly IServiceProvider _services;
    private readonly IServerConfigurationManager _configurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChapterSegmentProvider"/> class.
    /// </summary>
    /// <param name="services">The service provider; the managers are not asked for until they are needed.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    public ChapterSegmentProvider(IServiceProvider services, IServerConfigurationManager configurationManager)
    {
        _services = services;
        _configurationManager = configurationManager;
    }

    /// <inheritdoc />
    public string Name => "Intro and credits from chapters";

    /// <inheritdoc />
    // Only episodes: "Opening" and "Ending" are the names of ordinary scenes in films
    public ValueTask<bool> Supports(BaseItem item) => ValueTask.FromResult(item is Episode { RunTimeTicks: > 0 });

    /// <inheritdoc />
    public Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var options = _configurationManager.Configuration.IntroDetectionOptions;
        var libraryManager = _services.GetRequiredService<ILibraryManager>();
        if (libraryManager.GetItemById(request.ItemId) is not Episode { RunTimeTicks: { } length } episode || SegmentOutput.IsExcluded(episode, options))
        {
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>([]);
        }

        // When what was heard goes first, the detection offers the chapters itself, for what it did not find
        if (options.PreferDetection
            && IntroCreditsSegmentProvider.CanDetect(episode, options)
            && libraryManager.GetLibraryOptions(episode).EnabledMediaSegmentProviders?.Contains(SegmentDetectionInfo.ProviderName, StringComparer.OrdinalIgnoreCase) == true)
        {
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>([]);
        }

        var segments = ChapterSegments.Find(_services.GetRequiredService<IChapterManager>().GetChapters(episode.Id), length, options);
        return Task.FromResult(SegmentOutput.Finish(SegmentOutput.WithPreview(segments, options, length), options, episode.IndexNumber, length));
    }

    /// <inheritdoc />
    public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken) => Task.CompletedTask;
}
