using System;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Moq;
using Xunit;

namespace Jellyfin.Controller.Tests;

[Collection("LibraryManagerTests")]
public class PrivateLibraryAccessTests
{
    private static readonly Guid _library = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static User CreateUser(params Guid[] privateLibraries)
    {
        var user = new User("tester", "auth", "reset");
        if (privateLibraries.Length > 0)
        {
            user.Preferences.Add(new Preference(PreferenceKind.PrivateLibraries, string.Join(',', privateLibraries)));
        }

        return user;
    }

    [Fact]
    public void GetLockedLibraryIds_NoPrivateLibraries_IsEmpty()
        => Assert.Empty(PrivateLibraryAccess.GetLockedLibraryIds(CreateUser()));

    [Fact]
    public void GetLockedLibraryIds_ReturnsTheLibrariesUntilUnlocked()
    {
        var user = CreateUser(_library);
        PrivateLibraryAccess.Lock(user.Id);

        Assert.Equal([_library], PrivateLibraryAccess.GetLockedLibraryIds(user));

        var until = PrivateLibraryAccess.Unlock(user.Id);
        Assert.True(until > DateTime.UtcNow);
        Assert.True(PrivateLibraryAccess.IsUnlocked(user.Id, out _));
        Assert.Empty(PrivateLibraryAccess.GetLockedLibraryIds(user));
        Assert.Equal([_library], PrivateLibraryAccess.GetPrivateLibraryIds(user));

        PrivateLibraryAccess.Lock(user.Id);
        Assert.Equal([_library], PrivateLibraryAccess.GetLockedLibraryIds(user));
    }

    [Fact]
    public void GetLockedIdsForQuery_IncludesTheFoldersOfTheLibrary()
    {
        var folder = Guid.NewGuid();
        var previous = BaseItem.LibraryManager;
        var manager = new Mock<ILibraryManager>();
        manager.Setup(m => m.GetItemById(_library)).Returns(new CollectionFolder { Id = _library, PhysicalFolderIds = [folder] });
        try
        {
            BaseItem.LibraryManager = manager.Object;
            Assert.Equal([_library, folder], PrivateLibraryAccess.GetLockedIdsForQuery(CreateUser(_library)));
            Assert.Empty(PrivateLibraryAccess.GetLockedIdsForQuery(CreateUser()));
        }
        finally
        {
            BaseItem.LibraryManager = previous;
        }
    }

    [Fact]
    public void Unlock_IsPerUser()
    {
        var one = CreateUser(_library);
        var two = CreateUser(_library);
        PrivateLibraryAccess.Unlock(one.Id);

        Assert.Empty(PrivateLibraryAccess.GetLockedLibraryIds(one));
        Assert.Equal([_library], PrivateLibraryAccess.GetLockedLibraryIds(two));
    }

    [Fact]
    public void KeepPlaying_OnlyWhatThatUserOpened()
    {
        var user = Guid.NewGuid();
        var item = Guid.NewGuid();
        Assert.False(PrivateLibraryAccess.KeepPlaying(user, item));
        Assert.False(PrivateLibraryAccess.KeepPlaying(Guid.Empty, item));

        PrivateLibraryAccess.StartPlaying(user, item);
        PrivateLibraryAccess.Lock(user);

        Assert.True(PrivateLibraryAccess.KeepPlaying(user, item));
        Assert.True(PrivateLibraryAccess.KeepPlaying(Guid.Empty, item));
        Assert.False(PrivateLibraryAccess.KeepPlaying(Guid.NewGuid(), item));
        Assert.False(PrivateLibraryAccess.KeepPlaying(user, Guid.NewGuid()));
    }
}
