using System;
using System.Collections.Generic;
using System.Security.Claims;
using Jellyfin.Api.Attributes;
using Jellyfin.Api.Constants;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Jellyfin.Api.Tests.Controllers;

public class BlockLockedMediaAttributeTests
{
    // The film itself is what the user made private, which saves setting up the folders around it
    private readonly Movie _film = new() { Id = Guid.NewGuid() };
    private readonly User _owner = new("owner", "auth", "reset");
    private readonly User _other = new("other", "auth", "reset");

    public BlockLockedMediaAttributeTests()
    {
        _owner.Preferences.Add(new Preference(PreferenceKind.PrivateLibraries, _film.Id.ToString()));
    }

    [Fact]
    public void LockedTitle_IsNotFoundForItsOwnerAndForStrangers()
    {
        Assert.True(IsBlocked(_owner));
        Assert.True(IsBlocked(null));
        Assert.True(IsBlocked(_owner, "routeItemId"));
        Assert.True(IsBlocked(_owner, "videoId"));
        Assert.False(IsBlocked(_owner, "somethingElse"));
        Assert.False(IsBlocked(_owner, isApiKey: true));
    }

    [Fact]
    public void LockedTitle_PlaysOnWhenItWasOpenedBefore()
    {
        PrivateLibraryAccess.StartPlaying(_owner.Id, _film.Id);

        Assert.False(IsBlocked(_owner));
        Assert.False(IsBlocked(null));
    }

    [Fact]
    public void PlainTitle_IsNeverBlocked()
    {
        _owner.Preferences.Clear();

        Assert.False(IsBlocked(_owner));
        Assert.False(IsBlocked(_other));
        Assert.False(IsBlocked(null));
    }

    private bool IsBlocked(User? caller, string argument = "itemId", bool isApiKey = false)
    {
        var libraryManager = new Mock<ILibraryManager>();
        libraryManager.Setup(m => m.GetItemById(_film.Id)).Returns(_film);
        var userManager = new Mock<IUserManager>();
        userManager.Setup(m => m.GetUsers()).Returns([_owner, _other]);
        userManager.Setup(m => m.GetUserById(_owner.Id)).Returns(_owner);

        var identity = caller is null
            ? new ClaimsIdentity()
            : new ClaimsIdentity(
                [
                    new Claim(InternalClaimTypes.UserId, caller.Id.ToString("N")),
                    new Claim(InternalClaimTypes.IsApiKey, isApiKey.ToString())
                ],
                "test");
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity),
            RequestServices = new ServiceCollection().AddSingleton(libraryManager.Object).AddSingleton(userManager.Object).BuildServiceProvider()
        };
        var context = new ActionExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            [],
            new Dictionary<string, object?> { [argument] = _film.Id },
            new object());

        new BlockLockedMediaAttribute().OnActionExecuting(context);
        return context.Result is NotFoundResult;
    }
}
