using System;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using Xunit;

namespace Jellyfin.Controller.Tests;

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
    public void Unlock_IsPerUser()
    {
        var one = CreateUser(_library);
        var two = CreateUser(_library);
        PrivateLibraryAccess.Unlock(one.Id);

        Assert.Empty(PrivateLibraryAccess.GetLockedLibraryIds(one));
        Assert.Equal([_library], PrivateLibraryAccess.GetLockedLibraryIds(two));
    }
}
