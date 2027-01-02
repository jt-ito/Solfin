using System;
using System.Collections.Generic;
using System.Threading;
using Emby.Server.Implementations.SyncPlay;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay.GroupStates;
using MediaBrowser.Controller.SyncPlay.PlaybackRequests;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SyncPlay;

public class GroupTests
{
    public GroupTests()
    {
        var mockLogger = new Mock<ILogger<Emby.Server.Implementations.SyncPlay.Group>>();
        MockLoggerFactory = new Mock<ILoggerFactory>();
        MockLoggerFactory.Setup(x => x.CreateLogger(It.IsAny<string>())).Returns(mockLogger.Object);

        MockUserManager = new Mock<IUserManager>();
        MockSessionManager = new Mock<ISessionManager>();
        MockLibraryManager = new Mock<ILibraryManager>();
        MockItem = new Mock<BaseItem>();
        MockItem.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns(true);
    }

    private Mock<ILoggerFactory> MockLoggerFactory { get; }

    private Mock<IUserManager> MockUserManager { get; }

    private Mock<ISessionManager> MockSessionManager { get; }

    private Mock<ILibraryManager> MockLibraryManager { get; }

    private Mock<BaseItem> MockItem { get; }

    [Fact]
    public void HasAccessToPlayQueue_ReturnsTrue_WhenItemsAreVisible()
    {
        MockLibraryManager.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns(MockItem.Object);

        var group = new Emby.Server.Implementations.SyncPlay.Group(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);
        var itemId = Guid.NewGuid();
        var playlist = new List<Guid> { itemId };
        group.PlayQueue.Reset();
        group.PlayQueue.SetPlaylist(playlist);

        Assert.Single(group.PlayQueue.GetPlaylist());
        Assert.Equal(itemId, group.PlayQueue.GetPlaylist()[0].ItemId);

        var user = new User("test-user", "auth-provider", "pwdreset-provider");
        var result = group.HasAccessToPlayQueue(user);

        Assert.True(result);
    }

    [Fact]
    public void HasAccessToPlayQueue_ReturnsFalse_WhenLibraryReturnsNullForItem()
    {
        MockLibraryManager.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns((BaseItem?)null);

        Assert.Null(MockLibraryManager.Object.GetItemById(Guid.NewGuid()));

        var group = new Emby.Server.Implementations.SyncPlay.Group(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);
        var itemId = Guid.NewGuid();
        var playlist = new List<Guid> { itemId };
        group.PlayQueue.Reset();
        group.PlayQueue.SetPlaylist(playlist);

        Assert.Single(group.PlayQueue.GetPlaylist());
        Assert.Equal(itemId, group.PlayQueue.GetPlaylist()[0].ItemId);

        var user = new User("test-user", "auth-provider", "pwdreset-provider");
        var result = group.HasAccessToPlayQueue(user);

        Assert.False(result);
    }

    [Fact]
    public void IgnoreWait_WhenAllParticipantsStopFollowing_TransitionsToIdleAndSendsStopToNewJoiner()
    {
        var group = new Emby.Server.Implementations.SyncPlay.Group(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);
        var host = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "host-session",
            UserName = "host",
            UserId = Guid.NewGuid()
        };
        var joiner = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "joiner-session",
            UserName = "joiner",
            UserId = Guid.NewGuid()
        };

        group.CreateGroup(host, new NewGroupRequest("Test group"), CancellationToken.None);
        group.SetState(new PlayingGroupState(MockLoggerFactory.Object));

        group.HandleRequest(host, new IgnoreWaitGroupRequest(true), CancellationToken.None);

        Assert.Equal(GroupStateType.Idle, group.GetInfo().State);

        MockSessionManager.Invocations.Clear();
        group.SessionJoin(joiner, new JoinGroupRequest(group.GroupId), CancellationToken.None);

        MockSessionManager.Verify(
            m => m.SendSyncPlayGroupUpdate("joiner-session", It.IsAny<SyncPlayPlayQueueUpdate>(), It.IsAny<CancellationToken>()),
            Times.Never);
        MockSessionManager.Verify(
            m => m.SendSyncPlayCommand("joiner-session", It.Is<SendCommand>(c => c.Command == SendCommandType.Stop), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void PrivateGroup_VerifiesPinAndEnforcesHostOnlyPermissions()
    {
        var group = new Emby.Server.Implementations.SyncPlay.Group(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);
        var host = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "host-session",
            UserName = "host",
            UserId = Guid.NewGuid()
        };
        var guest = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "guest-session",
            UserName = "guest",
            UserId = Guid.NewGuid()
        };

        group.CreateGroup(
            host,
            new NewGroupRequest("Private Party", isPrivate: true, pin: "1234", allowAllPlaybackControl: false, allowAllQueueControl: false, allowAllReactions: false),
            CancellationToken.None);

        Assert.True(group.GetInfo().IsPrivate);
        var visitor = Guid.NewGuid();
        Assert.False(group.VerifyPin(visitor, "0000"));
        Assert.True(group.VerifyPin(visitor, "1234"));
        // Once in, a lost connection doesn't ask again.
        Assert.True(group.VerifyPin(visitor, null));
        // Five wrong guesses lock a user out, even with the right PIN.
        var guesser = Guid.NewGuid();
        for (var i = 0; i < 5; i++)
        {
            Assert.False(group.VerifyPin(guesser, "9999"));
        }

        Assert.False(group.VerifyPin(guesser, "1234"));

        group.SessionJoin(guest, new JoinGroupRequest(group.GroupId, "1234"), CancellationToken.None);

        Assert.True(group.CanControlPlayback(host));
        Assert.False(group.CanControlPlayback(guest));
        Assert.True(group.CanEditQueue(host));
        Assert.False(group.CanEditQueue(guest));
        Assert.True(group.CanSendReaction(host));
        Assert.False(group.CanSendReaction(guest));

        // Guest cannot update settings
        Assert.False(group.UpdateSettings(guest, null, false, null, true, true, true, CancellationToken.None));

        // Host can update settings and broadcast GroupUpdate
        Assert.True(group.UpdateSettings(host, "Public Party", false, null, true, false, true, CancellationToken.None));
        var info = group.GetInfo();
        Assert.Equal("Public Party", info.GroupName);
        Assert.False(info.IsPrivate);
        Assert.True(info.AllowAllPlaybackControl);
        Assert.False(info.AllowAllQueueControl);
        Assert.True(info.AllowAllReactions);
        Assert.True(group.CanControlPlayback(guest));
        Assert.False(group.CanEditQueue(guest));
        Assert.True(group.CanSendReaction(guest));
    }

    [Fact]
    public void SessionLeave_PromotesNextParticipantWhenHostLeaves()
    {
        var group = new Emby.Server.Implementations.SyncPlay.Group(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);
        var host = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "host-session",
            UserName = "host",
            UserId = Guid.NewGuid()
        };
        var guest = new SessionInfo(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = "guest-session",
            UserName = "guest",
            UserId = Guid.NewGuid()
        };

        group.CreateGroup(host, new NewGroupRequest("Party"), CancellationToken.None);
        group.SessionJoin(guest, new JoinGroupRequest(group.GroupId), CancellationToken.None);
        group.SessionLeave(host, new LeaveGroupRequest(), CancellationToken.None);

        Assert.Equal(guest.UserId, group.HostUserId);
    }

    [Fact]
    public void Owner_IsHostAgain_AfterReturning()
    {
        var group = NewGroup();
        var host = NewSession("host");
        var guest = NewSession("guest");
        group.CreateGroup(host, new NewGroupRequest("Party", isPrivate: true, pin: "1234"), CancellationToken.None);
        group.SessionJoin(guest, new JoinGroupRequest(group.GroupId, "1234"), CancellationToken.None);
        group.SessionLeave(host, new LeaveGroupRequest(), CancellationToken.None);
        Assert.True(group.UpdateSettings(guest, null, true, "5678", null, null, null, CancellationToken.None));

        // The new PIN doesn't shut out whoever created the group.
        Assert.True(group.VerifyPin(host.UserId, null));
        group.SessionJoin(host, new JoinGroupRequest(group.GroupId), CancellationToken.None);

        Assert.Equal(host.UserId, group.HostUserId);
    }

    [Fact]
    public void NextItem_WhenQueueIsHostOnly_IsAllowedForGuestsOnlyAtTheEnd()
    {
        var runTime = TimeSpan.FromMinutes(20).Ticks;
        MockItem.Object.RunTimeTicks = runTime;
        MockLibraryManager.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns(MockItem.Object);
        var group = NewGroup();
        var host = NewSession("host");
        var guest = NewSession("guest");
        group.CreateGroup(host, new NewGroupRequest("Party", allowAllQueueControl: false), CancellationToken.None);
        group.SessionJoin(guest, new JoinGroupRequest(group.GroupId), CancellationToken.None);
        group.HandleRequest(host, new PlayGroupRequest(new[] { Guid.NewGuid(), Guid.NewGuid() }, 0, 0), CancellationToken.None);
        var playing = group.PlayQueue.GetPlayingItemPlaylistId();

        group.HandleRequest(guest, new NextItemGroupRequest(playing), CancellationToken.None);
        Assert.Equal(playing, group.PlayQueue.GetPlayingItemPlaylistId());

        group.PositionTicks = runTime - TimeSpan.FromSeconds(2).Ticks;
        group.HandleRequest(guest, new NextItemGroupRequest(playing), CancellationToken.None);
        Assert.NotEqual(playing, group.PlayQueue.GetPlayingItemPlaylistId());
    }

    [Fact]
    public void Reactions_AreRateLimited_AndWrongPinsReportALockout()
    {
        var group = NewGroup();
        var host = NewSession("host");
        group.CreateGroup(host, new NewGroupRequest("Party", isPrivate: true, pin: "1234"), CancellationToken.None);

        Assert.True(group.TryReact(host));
        Assert.False(group.TryReact(host));

        var guesser = Guid.NewGuid();
        Assert.False(group.IsPinLocked(guesser));
        for (var i = 0; i < 5; i++)
        {
            group.VerifyPin(guesser, "0000");
        }

        Assert.True(group.IsPinLocked(guesser));
    }

    private Emby.Server.Implementations.SyncPlay.Group NewGroup()
        => new(MockLoggerFactory.Object, MockUserManager.Object, MockSessionManager.Object, MockLibraryManager.Object);

    private SessionInfo NewSession(string name)
        => new(MockSessionManager.Object, MockLoggerFactory.Object.CreateLogger<SessionInfo>())
        {
            Id = name + "-session",
            UserName = name,
            UserId = Guid.NewGuid()
        };
}
