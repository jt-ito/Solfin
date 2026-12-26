using System;
using System.Collections.Generic;
using System.Threading;

namespace Emby.Server.Implementations.ScheduledTasks;

/// <summary>
/// Estimates how long a task still takes from its progress over the last minutes. The average since the start would be
/// far off for tasks that first pass over thousands of items that were done before.
/// </summary>
public class ProgressEstimator
{
    private static readonly TimeSpan _maximumWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _minimumWindow = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _sampleInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _minimumSpan = TimeSpan.FromSeconds(3);

    private readonly Lock _lock = new();
    private readonly LinkedList<(DateTime Time, double Progress)> _samples = new();
    private DateTime? _start;

    /// <summary>
    /// Gets the estimated time until the task is done, going by its last run while it has not reported any progress.
    /// </summary>
    /// <param name="start">When the task started.</param>
    /// <param name="now">The current time.</param>
    /// <param name="lastRun">How long the last complete run took.</param>
    /// <returns>The time left, or <c>null</c> while there is too little to go by.</returns>
    public TimeSpan? GetRemaining(DateTime start, DateTime now, TimeSpan? lastRun)
    {
        lock (_lock)
        {
            if (_samples.Count > 1)
            {
                return GetRemaining(now);
            }
        }

        // Most tasks report something right away, and that says more than a run that may have had more to do
        var left = lastRun - (now - start);
        return now - start >= _minimumSpan && left > TimeSpan.Zero ? left : null;
    }

    /// <summary>
    /// Adds the progress at a moment.
    /// </summary>
    /// <param name="time">The moment.</param>
    /// <param name="progress">The progress in percent.</param>
    public void Add(DateTime time, double progress)
    {
        lock (_lock)
        {
            _start ??= time;
            if (_samples.Last is { } last)
            {
                // Reports of parallel work can arrive out of order; a real step back is a new round of the task
                if (progress < last.Value.Progress - 1)
                {
                    _samples.Clear();
                }
                else if (progress <= last.Value.Progress)
                {
                    return;
                }
                else if (time - last.Value.Time < _sampleInterval)
                {
                    if (_samples.Count > 1)
                    {
                        return;
                    }

                    // What goes by in the first moment was done before, so the real work is measured from here
                    _samples.Clear();
                }
            }

            _samples.AddLast((time, progress));

            // Shorter at first, so that a quick pass over items that were done before is soon forgotten
            var window = TimeSpan.FromTicks(Math.Clamp((time - _start.Value).Ticks / 2, _minimumWindow.Ticks, _maximumWindow.Ticks));
            while (_samples.Count > 2 && time - _samples.First!.Next!.Value.Time >= window)
            {
                _samples.RemoveFirst();
            }
        }
    }

    /// <summary>
    /// Gets the estimated time until the task is done.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The time left, or <c>null</c> while there is too little to go by.</returns>
    public TimeSpan? GetRemaining(DateTime now)
    {
        lock (_lock)
        {
            if (_samples.Count < 2)
            {
                return null;
            }

            var (startTime, startProgress) = _samples.First!.Value;
            var (lastTime, progress) = _samples.Last!.Value;
            if (now - startTime < _minimumSpan)
            {
                return null;
            }

            // The time counts down until the next step is due. When that is late the task has become slower.
            var span = (lastTime - startTime).TotalSeconds;
            var step = span / (_samples.Count - 1);
            var sinceLast = (now - lastTime).TotalSeconds;
            var late = Math.Max(sinceLast - step, 0);
            var seconds = ((span + late) * (100 - progress) / (progress - startProgress)) - Math.Min(sinceLast, step);

            // Slower than that says nothing
            return seconds < TimeSpan.FromDays(365).TotalSeconds ? TimeSpan.FromSeconds(Math.Max(seconds, 0)) : null;
        }
    }
}
