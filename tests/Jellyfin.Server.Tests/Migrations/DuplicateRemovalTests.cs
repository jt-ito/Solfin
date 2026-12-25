using Jellyfin.Server.Migrations.Routines;
using Xunit;

namespace Jellyfin.Server.Tests.Migrations;

public class DuplicateRemovalTests
{
    private const string Video = "MediaBrowser.Controller.Entities.Video";
    private const string Movie = "MediaBrowser.Controller.Entities.Movies.Movie";
    private const string Folder = "MediaBrowser.Controller.Entities.Folder";
    private const string Series = "MediaBrowser.Controller.Entities.TV.Series";

    [Theory]
    [InlineData(Video, Movie, false, false, true)]
    [InlineData(Folder, Series, false, false, true)]
    [InlineData(Folder, Series, true, false, false)]
    [InlineData(Movie, Movie, false, true, false)]
    [InlineData(Folder, Movie, false, false, false)]
    public void IsSafeToRemove_NeverTakesALibraryFolderOrData(string first, string second, bool libraryFolder, bool holdsData, bool safe)
        => Assert.Equal(safe, FixIncorrectOwnerIdRelationships.IsSafeToRemove([first, second], libraryFolder, holdsData));
}
