using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.ScheduledTasks.Tasks;
using Jellyfin.Database.Implementations;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ScheduledTasks;

/// <summary>
/// Optimizing the database blocks writers (playback progress, device activity), so it must not run under a viewer.
/// </summary>
public class OptimizeDatabaseTaskTests
{
    private readonly Mock<IJellyfinDatabaseProvider> _provider = new();
    private readonly Mock<ISessionManager> _sessions = new();
    private readonly Mock<ILibraryManager> _library = new();

    private OptimizeDatabaseTask CreateTask(params SessionInfo[] sessions)
    {
        _sessions.Setup(s => s.Sessions).Returns(sessions);
        _provider.Setup(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new OptimizeDatabaseTask(
            NullLogger<OptimizeDatabaseTask>.Instance,
            Mock.Of<ILocalizationManager>(),
            _provider.Object,
            _library.Object,
            _sessions.Object)
        {
            MaxWait = TimeSpan.FromMilliseconds(300),
            PollInterval = TimeSpan.FromMilliseconds(20)
        };
    }

    private SessionInfo Session(bool playing)
        => new SessionInfo(_sessions.Object, NullLogger.Instance)
        {
            NowPlayingItem = playing ? new BaseItemDto { Name = "Something" } : null
        };

    [Fact]
    public async Task ExecuteAsync_StillPlayingAfterWaiting_SkipsRun()
    {
        var task = CreateTask(Session(false), Session(true));

        await task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        _provider.Verify(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_NothingIsPlaying_Optimizes()
    {
        var task = CreateTask(Session(false));

        await task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        _provider.Verify(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_LibraryScanRunning_DoesNotOptimize()
    {
        _library.Setup(l => l.IsScanRunning).Returns(true);
        var task = CreateTask();

        await task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        _provider.Verify(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_PlaybackEndsWhileWaiting_Optimizes()
    {
        var playing = Session(true);
        var task = CreateTask(playing);
        task.MaxWait = TimeSpan.FromSeconds(10);
        var run = task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        await Task.Delay(100, TestContext.Current.CancellationToken);
        _provider.Verify(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>()), Times.Never);
        playing.NowPlayingItem = null;
        await run;

        _provider.Verify(p => p.RunScheduledOptimisation(It.IsAny<CancellationToken>()), Times.Once);
    }
}
