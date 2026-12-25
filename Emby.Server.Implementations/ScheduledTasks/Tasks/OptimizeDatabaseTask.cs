using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Optimizes Jellyfin's database by issuing VACUUM (when there is space to reclaim) and ANALYZE commands, while nothing is playing (waiting a while for playback to end first).
/// </summary>
public class OptimizeDatabaseTask : IScheduledTask, IConfigurableScheduledTask
{
    private readonly ILogger<OptimizeDatabaseTask> _logger;
    private readonly ILocalizationManager _localization;
    private readonly IJellyfinDatabaseProvider _jellyfinDatabaseProvider;
    private readonly ILibraryManager _libraryManager;
    private readonly ISessionManager _sessionManager;
    private readonly ITaskManager _taskManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="OptimizeDatabaseTask" /> class.
    /// </summary>
    /// <param name="logger">Instance of the <see cref="ILogger"/> interface.</param>
    /// <param name="localization">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    /// <param name="jellyfinDatabaseProvider">Instance of the JellyfinDatabaseProvider that can be used for provider specific operations.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="sessionManager">Instance of the <see cref="ISessionManager"/> interface.</param>
    /// <param name="taskManager">Instance of the <see cref="ITaskManager"/> interface.</param>
    public OptimizeDatabaseTask(
        ILogger<OptimizeDatabaseTask> logger,
        ILocalizationManager localization,
        IJellyfinDatabaseProvider jellyfinDatabaseProvider,
        ILibraryManager libraryManager,
        ISessionManager sessionManager,
        ITaskManager taskManager)
    {
        _taskManager = taskManager;
        _sessionManager = sessionManager;
        _logger = logger;
        _localization = localization;
        _jellyfinDatabaseProvider = jellyfinDatabaseProvider;
        _libraryManager = libraryManager;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskOptimizeDatabase");

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskOptimizeDatabaseDescription");

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksMaintenanceCategory");

    /// <inheritdoc />
    public string Key => "OptimizeDatabaseTask";

    /// <inheritdoc />
    public bool IsHidden => false;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => true;

    /// <summary>
    /// Gets or sets how long to wait for playback to end before skipping this run.
    /// </summary>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Gets or sets how often to look again while waiting.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(6).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Vacuuming/checkpointing requires an exclusive lock on the database. Running it while a library scan is in
        // progress causes both operations to contend for the database and can stall the scan, so defer optimization
        // until no scan is running. The task will run again on its next trigger.
        if (_libraryManager.IsScanRunning)
        {
            _logger.LogInformation("Skipping database optimization because a library scan is currently running.");
            return;
        }

        // Rebuilding the database blocks everything that writes to it, including the saves that go with playback
        // (progress, device activity). If someone is watching, give them a while to finish and run right after; if they
        // are still watching when the wait is over, give up on this run. It is skipped, not queued: the next one
        // comes with the next trigger.
        if (!await WaitForPlaybackToEndAsync(cancellationToken).ConfigureAwait(false))
        {
            _logger.LogInformation("Skipping database optimization because something is still being played after waiting {Minutes} minutes.", MaxWait.TotalMinutes);
            return;
        }

        _logger.LogInformation("Optimizing and analyzing jellyfin.db...");

        try
        {
            await _jellyfinDatabaseProvider.RunScheduledOptimisation(cancellationToken).ConfigureAwait(false);

            // Giving space back locks tables, so it is stricter: nobody around and nothing else at work
            if (IsIdle())
            {
                await _jellyfinDatabaseProvider.CompactAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error while optimizing jellyfin.db");
        }
    }

    private bool IsIdle()
    {
        var recent = DateTime.UtcNow.AddMinutes(-10);
        return !_libraryManager.IsScanRunning
            && !_sessionManager.Sessions.Any(s => s.NowPlayingItem is not null || s.LastActivityDate > recent)
            && !_taskManager.ScheduledTasks.Any(t => t.State != TaskState.Idle && t.ScheduledTask.Key != Key);
    }

    private bool IsSomethingPlaying() => _sessionManager.Sessions.Any(s => s.NowPlayingItem is not null);

    private async Task<bool> WaitForPlaybackToEndAsync(CancellationToken cancellationToken)
    {
        if (!IsSomethingPlaying())
        {
            return true;
        }

        _logger.LogInformation("Database optimization is waiting for playback to end (up to {Minutes} minutes).", MaxWait.TotalMinutes);
        var deadline = DateTime.UtcNow + MaxWait;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            if (!IsSomethingPlaying())
            {
                return true;
            }
        }

        return false;
    }
}
