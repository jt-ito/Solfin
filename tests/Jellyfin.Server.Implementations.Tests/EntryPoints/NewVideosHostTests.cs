using System;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.EntryPoints;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Trickplay;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.MediaInfo;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.EntryPoints;

public class NewVideosHostTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AddedEpisode_IsPreparedAsFarAsWanted(bool segments, bool trickplay)
    {
        var sources = new Mock<IMediaSourceManager>();
        sources.Setup(s => s.GetPathProtocol(It.IsAny<string>())).Returns(MediaProtocol.File);
        BaseItem.MediaSourceManager = sources.Object;

        var season = Guid.NewGuid();
        var known = new Episode { Id = Guid.NewGuid(), Path = "/tv/1.mkv", RunTimeTicks = 1, SeasonId = season };
        var added = new Episode { Id = Guid.NewGuid(), Path = "/tv/2.mkv", RunTimeTicks = 1, SeasonId = season };
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(added.Id)).Returns(added);
        library.Setup(l => l.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([known, added]);
        library.Setup(l => l.GetLibraryOptions(It.IsAny<BaseItem>())).Returns(new LibraryOptions { EnableTrickplayImageExtraction = true, ExtractTrickplayImagesWhenAdded = trickplay });
        var config = new Mock<IServerConfigurationManager>();
        config.SetupGet(c => c.Configuration).Returns(new ServerConfiguration { IntroDetectionOptions = new IntroDetectionOptions { AnalyzeWhenAdded = segments } });
        var detection = new Mock<IMediaSegmentManager>();
        var images = new Mock<ITrickplayManager>();

        using var host = new NewVideosHost(library.Object, config.Object, detection.Object, images.Object, Mock.Of<ITaskManager>(), NullLogger<NewVideosHost>.Instance) { Quiet = TimeSpan.FromMilliseconds(40) };
        await host.StartAsync(TestContext.Current.CancellationToken);
        library.Raise(l => l.ItemAdded += null, library.Object, new ItemChangeEventArgs { Item = added });
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        detection.Verify(d => d.RunSegmentPluginProviders(It.IsAny<BaseItem>(), It.IsAny<LibraryOptions>(), false, It.IsAny<CancellationToken>()), Times.Exactly(segments ? 2 : 0));
        images.Verify(i => i.RefreshTrickplayDataAsync(added, false, It.IsAny<LibraryOptions>(), It.IsAny<CancellationToken>()), Times.Exactly(trickplay ? 1 : 0));
    }
}
