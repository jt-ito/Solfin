using System;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Moq;
using Xunit;

namespace Jellyfin.Controller.Tests.Entities;

[Collection("LibraryManagerTests")]
public class FolderKeepDateAddedTests
{
    private static readonly DateTime _added = new(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime _now = new(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void KeepDateAdded_UpgradedMovie_KeepsTheDate()
    {
        var upgraded = new Movie { Path = "/movies/A (2020)/A 1080p.mkv", DateCreated = _now };

        Folder.KeepDateAdded([upgraded], [new Movie { Path = "/movies/A (2020)/A 720p.mkv", DateCreated = _added }]);

        Assert.Equal(_added, upgraded.DateCreated);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void KeepDateAdded_Episode_OnlyForTheSameNumber(int number, bool kept)
    {
        var added = new Episode { Path = "/tv/S/Season 1/new.mkv", ParentIndexNumber = 1, IndexNumber = number, DateCreated = _now };

        Folder.KeepDateAdded([added], [new Episode { Path = "/tv/S/Season 1/old.mkv", ParentIndexNumber = 1, IndexNumber = 1, DateCreated = _added }]);

        Assert.Equal(kept ? _added : _now, added.DateCreated);
    }

    [Fact]
    public void KeepDateAdded_NewEpisodeWithoutANumberYet_ReadsItFromThePath()
    {
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.FillMissingEpisodeNumbersFromPath(It.IsAny<Episode>(), false))
            .Callback((Episode e, bool _) => e.IndexNumber = 1)
            .Returns(true);
        BaseItem.LibraryManager = library.Object;
        var added = new Episode { Path = "/tv/S/Season 1/new.mkv", ParentIndexNumber = 1, DateCreated = _now };

        Folder.KeepDateAdded([added], [new Episode { Path = "/tv/S/Season 1/old.mkv", ParentIndexNumber = 1, IndexNumber = 1, DateCreated = _added }]);

        Assert.Equal(_added, added.DateCreated);
    }

    [Fact]
    public void KeepDateAdded_UnrelatedMovieInAFlatFolder_IsNew()
    {
        var added = new Movie { Path = "/movies/B.mkv", IsInMixedFolder = true, DateCreated = _now };

        Folder.KeepDateAdded([added], [new Movie { Path = "/movies/A.mkv", IsInMixedFolder = true, DateCreated = _added }]);

        Assert.Equal(_now, added.DateCreated);
    }
}
