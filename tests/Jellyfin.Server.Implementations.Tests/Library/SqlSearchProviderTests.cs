using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Data;
using Emby.Server.Implementations.Library.Search;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Item;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using BaseItemKind = Jellyfin.Data.Enums.BaseItemKind;

namespace Jellyfin.Server.Implementations.Tests.Library;

/// <summary>
/// Covers what <see cref="SqlSearchProvider"/> returns for a version group merged across two
/// libraries: the primary represents the group wherever it is visible, and the version stands in
/// for it for a user who cannot open the library the primary lives in.
/// </summary>
public sealed class SqlSearchProviderTests : SqliteDbTestFixture
{
    private static readonly Guid _movieLibraryId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _movie4KLibraryId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid _primaryId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid _titanId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly Guid _versionId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    private readonly SqlSearchProvider _provider;
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly ServerConfiguration _config = new();
    private readonly User _user = new("test", "auth-provider", "reset-provider");

    private readonly ITestOutputHelper _output;

    public SqlSearchProviderTests(ITestOutputHelper output)
    {
        _output = output;

        var itemTypeLookup = new ItemTypeLookup();
        var movieTypeName = itemTypeLookup.BaseItemKindNames[BaseItemKind.Movie]!;
        var folderTypeName = itemTypeLookup.BaseItemKindNames[BaseItemKind.Folder]!;

        using (var context = CreateDbContext())
        {
            context.Users.Add(_user);
            context.BaseItems.Add(CreateLibrary(_movieLibraryId, folderTypeName, "Movies", "/movies"));
            context.BaseItems.Add(CreateLibrary(_movie4KLibraryId, folderTypeName, "Movies-4K", "/movies-4k"));
            context.BaseItems.Add(CreateMovie(_primaryId, movieTypeName, _movie4KLibraryId, null));
            context.BaseItems.Add(CreateMovie(_versionId, movieTypeName, _movieLibraryId, _primaryId));
            context.BaseItems.Add(CreateNamedMovie(_titanId, movieTypeName, _movieLibraryId, "Attack on Titan"));
            context.SaveChanges();
        }

        var userManager = new Mock<IUserManager>();
        userManager.Setup(u => u.GetUserById(_user.Id)).Returns(_user);

        var serverConfigurationManager = new Mock<IServerConfigurationManager>();
        serverConfigurationManager.Setup(scm => scm.Configuration)
            .Returns(_config);

        _provider = new SqlSearchProvider(
            CreateDbContextFactory(),
            itemTypeLookup,
            _libraryManager.Object,
            userManager.Object,
            CreateBaseItemRepository(itemTypeLookup),
            serverConfigurationManager.Object);
    }

    [Fact]
    public async Task SearchAsync_UserWithoutThePrimarysLibrary_FindsTheVersion()
    {
        RestrictUserTo(_movieLibraryId);

        var hits = await SearchAsync().ConfigureAwait(true);

        Assert.Equal([_versionId], hits);
    }

    [Fact]
    public async Task SearchAsync_UserWithBothLibraries_FindsThePrimaryOnce()
    {
        RestrictUserTo(_movieLibraryId, _movie4KLibraryId);

        var hits = await SearchAsync().ConfigureAwait(true);

        Assert.Equal([_primaryId], hits);
    }

    [Theory]
    [InlineData("attack titan")]
    [InlineData("titan attack")]
    [InlineData("atack on titan")]
    public async Task SearchAsync_WordsOutOfOrderOrWithATypo_FindsTheTitle(string term)
    {
        RestrictUserTo(_movieLibraryId);

        Assert.Equal([_titanId], await SearchAsync(term).ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_DeclaredShortName_FindsTheTitle()
    {
        RestrictUserTo(_movieLibraryId);
        Assert.Empty(await SearchAsync("aot").ConfigureAwait(true));

        _config.SearchAliases = "Attack on Titan = AoT";

        Assert.Equal([_titanId], await SearchAsync("aot").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_UnrelatedWords_FindsNothing()
    {
        RestrictUserTo(_movieLibraryId);

        Assert.Empty(await SearchAsync("naruto shippuden").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_SameKindOfMatch_ShorterNameFirst()
    {
        RestrictUserTo(_movieLibraryId);
        var movieTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Movie]!;

        // The longer one has the lower id, which is what used to decide between them
        var longer = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
        var shorter = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffa2");
        using (var context = CreateDbContext())
        {
            context.BaseItems.Add(CreateNamedMovie(longer, movieTypeName, _movieLibraryId, "Questionable Long Title Of A Movie"));
            context.BaseItems.Add(CreateNamedMovie(shorter, movieTypeName, _movieLibraryId, "Questions"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        Assert.Equal([shorter, longer], await SearchAsync("quest").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_TypoInTheOriginalTitle_FindsTheTitle()
    {
        RestrictUserTo(_movieLibraryId);
        var movieTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Movie]!;

        var id = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
        using (var context = CreateDbContext())
        {
            var movie = CreateNamedMovie(id, movieTypeName, _movieLibraryId, "Some English Name");
            movie.OriginalTitle = "Shingeki no Kyojin";
            context.BaseItems.Add(movie);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        Assert.Equal([id], await SearchAsync("shingeki no kyojn").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_TitleAddedAfterTheNamesWereRead_IsFoundOnceTheyAreRead()
    {
        RestrictUserTo(_movieLibraryId);
        var movieTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Movie]!;

        // Reads the names for the first time
        Assert.Empty(await SearchAsync("zzzzzz").ConfigureAwait(true));

        var id = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
        using (var context = CreateDbContext())
        {
            context.BaseItems.Add(CreateNamedMovie(id, movieTypeName, _movieLibraryId, "Cowboy Bebop"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        _provider.InvalidateNameIndex();

        Assert.Equal([id], await SearchAsync("cowboy bepop").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_TitleTheUserMayNotSee_IsNotFoundWithATypoEither()
    {
        var movieTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Movie]!;
        var hiddenLibraryId = Guid.Parse("00000000-0000-0000-0000-0000000000d0");
        var id = Guid.Parse("00000000-0000-0000-0000-0000000000d1");
        var folderTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Folder]!;
        using (var context = CreateDbContext())
        {
            context.BaseItems.Add(CreateLibrary(hiddenLibraryId, folderTypeName, "Hidden", "/hidden"));
            context.BaseItems.Add(CreateNamedMovie(id, movieTypeName, hiddenLibraryId, "Berserk Of Gluttony"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        RestrictUserTo(_movieLibraryId);
        _provider.InvalidateNameIndex();

        Assert.Empty(await SearchAsync("berserk of gluton").ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchAsync_LargeLibrary_StaysQuick()
    {
        RestrictUserTo(_movieLibraryId);
        var movieTypeName = new ItemTypeLookup().BaseItemKindNames[BaseItemKind.Movie]!;

        var words = new[]
        {
            "attack", "titan", "night", "dragon", "river", "shadow", "storm", "silent", "golden", "broken", "last", "first",
            "return", "legend", "city", "ocean", "winter", "summer", "ghost", "iron", "crimson", "paper", "glass", "blade"
        };
        var random = new Random(42);
        const int Total = 60000;
        using (var context = CreateDbContext())
        {
            context.ChangeTracker.AutoDetectChangesEnabled = false;
            for (var i = 0; i < Total; i++)
            {
                var name = string.Join(' ', Enumerable.Range(0, random.Next(2, 6)).Select(_ => words[random.Next(words.Length)])) + " " + i;
                context.BaseItems.Add(CreateNamedMovie(Guid.NewGuid(), movieTypeName, _movieLibraryId, name));
            }

            await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        async Task<long> Time(string label, string term)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var hits = await SearchAsync(term).ConfigureAwait(true);
            _output.WriteLine($"{Total} items - {label} ('{term}'): {clock.ElapsedMilliseconds} ms, {hits.Count} hits");
            return clock.ElapsedMilliseconds;
        }

        // The first search pays for getting everything started, which is not what is measured here
        await SearchAsync("warm up").ConfigureAwait(true);

        var results = new[]
        {
            await Time("phrase", "dragon night").ConfigureAwait(true),
            await Time("all the words", "night dragon").ConfigureAwait(true),
            await Time("typo, first (reads the names)", "dragn nigth").ConfigureAwait(true),
            await Time("typo, again", "shadw stom").ConfigureAwait(true),
            await Time("nothing", "qwertyuiop").ConfigureAwait(true)
        };

        // Far looser than what is expected, only there to catch it becoming slow
        Assert.All(results, ms => Assert.True(ms < 3000, $"a search took {ms} ms"));
    }

    private void RestrictUserTo(params Guid[] libraryIds)
    {
        _libraryManager
            .Setup(l => l.ConfigureUserAccess(It.IsAny<InternalItemsQuery>(), It.IsAny<User>()))
            .Callback<InternalItemsQuery, User>((query, _) => query.TopParentIds = libraryIds);
    }

    private Task<List<Guid>> SearchAsync() => SearchAsync("coco");

    private async Task<List<Guid>> SearchAsync(string term)
    {
        var results = await _provider.SearchAsync(
            new SearchProviderQuery { SearchTerm = term, UserId = _user.Id, Limit = 10 },
            CancellationToken.None).ConfigureAwait(false);

        return results.Select(r => r.ItemId).ToList();
    }

    private static BaseItemEntity CreateLibrary(Guid id, string typeName, string name, string path)
        => new()
        {
            Id = id,
            Type = typeName,
            Name = name,
            Path = path,
            IsFolder = true
        };

    private static BaseItemEntity CreateNamedMovie(Guid id, string typeName, Guid libraryId, string name)
    {
        var movie = CreateMovie(id, typeName, libraryId, null);
        movie.Name = name;
        movie.CleanName = name.ToLowerInvariant();
        movie.SortName = name;
        return movie;
    }

    private static BaseItemEntity CreateMovie(Guid id, string typeName, Guid libraryId, Guid? primaryVersionId)
        => new()
        {
            Id = id,
            Type = typeName,
            Name = "Coco",
            CleanName = "coco",
            SortName = "Coco",
            MediaType = "Video",
            IsMovie = true,
            IsFolder = false,
            IsVirtualItem = false,
            ParentId = libraryId,
            TopParentId = libraryId,
            PresentationUniqueKey = (primaryVersionId ?? id).ToString("N"),
            PrimaryVersionId = primaryVersionId
        };
}
