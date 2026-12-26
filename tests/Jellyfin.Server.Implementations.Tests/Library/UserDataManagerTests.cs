using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library;
using Jellyfin.Data;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Locking;
using Jellyfin.Database.Providers.Sqlite;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using AudioBook = MediaBrowser.Controller.Entities.AudioBook;

namespace Jellyfin.Server.Implementations.Tests.Library;

public sealed class UserDataManagerTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<JellyfinDbContext> _dbOptions;
    private readonly UserDataManager _userDataManager;
    private readonly User _user;

    public UserDataManagerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _dbOptions = new DbContextOptionsBuilder<JellyfinDbContext>()
            .UseSqlite(_connection)
            .Options;

        using (var ctx = CreateDbContext())
        {
            ctx.Database.EnsureCreated();
        }

        var factory = new Mock<IDbContextFactory<JellyfinDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(CreateDbContext);

        var config = new Mock<IServerConfigurationManager>();
        config.SetupGet(c => c.Configuration).Returns(new ServerConfiguration());

        _userDataManager = new UserDataManager(config.Object, factory.Object);
        _user = new User("user", "auth-provider", "reset-provider")
        {
            Id = Guid.NewGuid()
        };
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    private JellyfinDbContext CreateDbContext()
    {
        return new JellyfinDbContext(
            _dbOptions,
            NullLogger<JellyfinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
            new NoLockBehavior(NullLogger<NoLockBehavior>.Instance));
    }

    private AudioBook CreateAudioBook()
    {
        // GetUserDataKeys(): ["Author-Series-0001Book Title", "<item id N>"]
        return new AudioBook
        {
            Id = Guid.NewGuid(),
            Name = "Book Title",
            Album = "Series",
            AlbumArtists = new[] { "Author" },
            IndexNumber = 1
        };
    }

    private UserData CreateUserDataRow(AudioBook item, string key, long positionTicks)
    {
        return new UserData
        {
            ItemId = item.Id,
            Item = null,
            UserId = _user.Id,
            User = null,
            CustomDataKey = key,
            PlaybackPositionTicks = positionTicks
        };
    }

    [Fact]
    public void GetUserData_RowsUnderCurrentAndRetiredKeys_PrefersCurrentKeyRow()
    {
        var item = CreateAudioBook();
        var currentKey = item.GetUserDataKeys()[0];

        // the retired-key row comes first to ensure selection is by key, not row order
        item.UserData = new List<UserData>
        {
            CreateUserDataRow(item, "Author-Old Album-0001Old File Name", 111),
            CreateUserDataRow(item, currentKey, 222)
        };

        var userData = _userDataManager.GetUserData(_user, item);

        Assert.NotNull(userData);
        Assert.Equal(currentKey, userData.Key);
        Assert.Equal(222, userData.PlaybackPositionTicks);
    }

    [Fact]
    public void GetUserData_NoPrimaryKeyRow_UsesNextCurrentKeyRow()
    {
        var item = CreateAudioBook();
        var idKey = item.GetUserDataKeys()[1];

        item.UserData = new List<UserData>
        {
            CreateUserDataRow(item, "Author-Old Album-0001Old File Name", 111),
            CreateUserDataRow(item, idKey, 333)
        };

        var userData = _userDataManager.GetUserData(_user, item);

        Assert.NotNull(userData);
        Assert.Equal(idKey, userData.Key);
        Assert.Equal(333, userData.PlaybackPositionTicks);
    }

    [Fact]
    public void GetUserData_OnlyRetiredKeyRows_ReturnsRetiredKeyRow()
    {
        var item = CreateAudioBook();

        item.UserData = new List<UserData>
        {
            CreateUserDataRow(item, "Author-Old Album-0001Old File Name", 111)
        };

        var userData = _userDataManager.GetUserData(_user, item);

        Assert.NotNull(userData);
        Assert.Equal(111, userData.PlaybackPositionTicks);
    }

    [Fact]
    public void GetUserData_NoRows_ReturnsDefaultWithPrimaryKey()
    {
        var item = CreateAudioBook();
        item.UserData = new List<UserData>();

        var userData = _userDataManager.GetUserData(_user, item);

        Assert.NotNull(userData);
        Assert.Equal(item.GetUserDataKeys()[0], userData.Key);
        Assert.Equal(0, userData.PlaybackPositionTicks);
    }

    [Fact]
    public void GetUserData_RowsForOtherUsers_AreIgnored()
    {
        var item = CreateAudioBook();
        var currentKey = item.GetUserDataKeys()[0];

        var otherUserRow = CreateUserDataRow(item, currentKey, 999);
        otherUserRow.UserId = Guid.NewGuid();

        item.UserData = new List<UserData>
        {
            otherUserRow,
            CreateUserDataRow(item, currentKey, 222)
        };

        var userData = _userDataManager.GetUserData(_user, item);

        Assert.NotNull(userData);
        Assert.Equal(222, userData.PlaybackPositionTicks);
    }

    [Fact]
    public void GetUserDataBatch_DatabaseFallback_ResolvesRowsByKeyOrder()
    {
        // no preloaded navigation data, so the batch takes the database fallback
        var fossilItem = CreateAudioBook();
        var retiredItem = CreateAudioBook();

        using (var ctx = CreateDbContext())
        {
            ctx.Users.Add(_user);
            ctx.BaseItems.Add(new BaseItemEntity { Id = fossilItem.Id, Type = typeof(AudioBook).FullName! });
            ctx.BaseItems.Add(new BaseItemEntity { Id = retiredItem.Id, Type = typeof(AudioBook).FullName! });

            // the stale id-key row is inserted first so selection by row order would return it
            ctx.UserData.AddRange(
                CreateUserDataRow(fossilItem, fossilItem.GetUserDataKeys()[1], 111),
                CreateUserDataRow(fossilItem, fossilItem.GetUserDataKeys()[0], 222),
                CreateUserDataRow(retiredItem, "Author-Old Album-0001Old File Name", 333));
            ctx.SaveChanges();
        }

        var result = _userDataManager.GetUserDataBatch([fossilItem, retiredItem], _user);

        Assert.Equal(222, result[fossilItem.Id].PlaybackPositionTicks);
        Assert.Equal(333, result[retiredItem.Id].PlaybackPositionTicks);
    }

    [Fact]
    public void SaveUserData_RowUnderRetiredKey_IsKeptInAgreement()
    {
        var item = CreateAudioBook();

        using (var ctx = CreateDbContext())
        {
            ctx.Users.Add(_user);
            ctx.BaseItems.Add(new BaseItemEntity { Id = item.Id, Type = typeof(AudioBook).FullName! });
            ctx.UserData.Add(CreateUserDataRow(item, "Author-Old Album-0001Old File Name", 111));
            ctx.SaveChanges();
        }

        _userDataManager.SaveUserData(
            _user,
            item,
            new UserItemData { Key = item.GetUserDataKeys()[0], Played = true },
            UserDataSaveReason.UpdateUserRating,
            CancellationToken.None);

        using (var ctx = CreateDbContext())
        {
            var rows = ctx.UserData.Where(e => e.ItemId.Equals(item.Id)).ToList();

            // The retired-key row is what a re-added item reattaches by, so it survives, but it must
            // not keep a playback position that holds the item in Continue Watching.
            Assert.Equal(
                item.GetUserDataKeys().Append("Author-Old Album-0001Old File Name").OrderBy(e => e, StringComparer.Ordinal),
                rows.Select(e => e.CustomDataKey).OrderBy(e => e, StringComparer.Ordinal));
            Assert.All(rows, row =>
            {
                Assert.True(row.Played);
                Assert.Equal(0, row.PlaybackPositionTicks);
            });
        }
    }

    [Theory]
    [InlineData(UserDataSaveReason.PlaybackProgress, true)]
    [InlineData(UserDataSaveReason.PlaybackFinished, true)]
    [InlineData(UserDataSaveReason.TogglePlayed, false)]
    public void SaveUserData_WatchHistoryDisabled_OnlyPlaybackIsSkipped(UserDataSaveReason reason, bool skipped)
    {
        var item = CreateAudioBook();
        _user.SetPreference(PreferenceKind.DisableWatchHistory, new[] { "true" });

        using (var ctx = CreateDbContext())
        {
            ctx.Users.Add(_user);
            ctx.BaseItems.Add(new BaseItemEntity { Id = item.Id, Type = typeof(AudioBook).FullName! });
            ctx.SaveChanges();
        }

        _userDataManager.SaveUserData(
            _user,
            item,
            new UserItemData { Key = item.GetUserDataKeys()[0], PlaybackPositionTicks = 500 },
            reason,
            CancellationToken.None);

        using var verify = CreateDbContext();
        Assert.Equal(!skipped, verify.UserData.Any(e => e.ItemId.Equals(item.Id)));
    }

    [Fact]
    public async Task SaveUserData_AtTheSameTime_TakeTurns()
    {
        var item = CreateAudioBook();
        using (var ctx = CreateDbContext())
        {
            ctx.Users.Add(_user);
            ctx.BaseItems.Add(new BaseItemEntity { Id = item.Id, Type = typeof(AudioBook).FullName! });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        void Save(UserDataManager manager, long position) => manager.SaveUserData(
            _user,
            item,
            new UserItemData { Key = item.GetUserDataKeys()[0], PlaybackPositionTicks = position },
            UserDataSaveReason.PlaybackProgress,
            CancellationToken.None);

        // While the first save is busy with the database, a second one starts
        UserDataManager? manager = null;
        Task? second = null;
        using var secondIsIn = new ManualResetEventSlim();
        var overlapped = false;
        var factory = new Mock<IDbContextFactory<JellyfinDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() =>
        {
            if (second is null)
            {
                second = Task.Run(() => Save(manager!, 2));
                overlapped = secondIsIn.Wait(TimeSpan.FromMilliseconds(500));
            }
            else
            {
                secondIsIn.Set();
            }

            return CreateDbContext();
        });
        var config = new Mock<IServerConfigurationManager>();
        config.SetupGet(c => c.Configuration).Returns(new ServerConfiguration());
        manager = new UserDataManager(config.Object, factory.Object);

        Save(manager, 1);
        await second!;

        Assert.False(overlapped);
        using var verify = CreateDbContext();
        Assert.All(verify.UserData.Where(e => e.ItemId.Equals(item.Id)).ToList(), row => Assert.Equal(2, row.PlaybackPositionTicks));
    }

    [Fact]
    public void GetUserData_NullUser_ThrowsArgumentNullException()
    {
        var item = CreateAudioBook();
        Assert.Throws<ArgumentNullException>(() => _userDataManager.GetUserData(null!, item));
    }

    [Fact]
    public void GetUserDataBatch_NewUserWithReusedNumber_DoesNotSeeTheOldUsersData()
    {
        var item = CreateAudioBook();
        item.UserData = new List<UserData> { CreateUserDataRow(item, item.GetUserDataKeys()[0], 222) };
        Assert.Equal(222, _userDataManager.GetUserDataBatch([item], _user)[item.Id].PlaybackPositionTicks);

        // The number of a deleted user is given out again, their id is not
        var newUser = new User("other", "auth-provider", "reset-provider") { Id = Guid.NewGuid(), InternalId = _user.InternalId };

        Assert.Equal(0, _userDataManager.GetUserDataBatch([item], newUser)[item.Id].PlaybackPositionTicks);
    }

    [Theory]
    [InlineData(79, false)]
    [InlineData(81, true)]
    public void UpdatePlayState_StoppedInTheCredits_IsPlayed(int percent, bool expected)
    {
        var episode = new Episode { Id = Guid.NewGuid(), RunTimeTicks = TimeSpan.FromMinutes(25).Ticks };
        using (var context = CreateDbContext())
        {
            context.MediaSegments.Add(new MediaSegment
            {
                ItemId = episode.Id,
                Type = MediaSegmentType.Outro,
                StartTicks = episode.RunTimeTicks.Value * 80 / 100,
                EndTicks = episode.RunTimeTicks.Value,
                SegmentProviderId = "test"
            });
            context.SaveChanges();
        }

        var data = new UserItemData { Key = "key" };

        Assert.Equal(expected, _userDataManager.UpdatePlayState(episode, data, episode.RunTimeTicks * percent / 100));
        Assert.Equal(expected, data.Played);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, true)]
    public void UpdatePlayState_UnknownRuntime_IsOnlyPlayedWhenSomethingPlayed(int seconds, bool expected)
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var data = new UserItemData { Key = "key" };

        Assert.Equal(expected, _userDataManager.UpdatePlayState(movie, data, TimeSpan.FromSeconds(seconds).Ticks));
        Assert.Equal(expected, data.Played);
    }
}
