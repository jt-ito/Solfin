using System;
using Emby.Server.Implementations.ScheduledTasks;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ScheduledTasks;

public class ProgressEstimatorTests
{
    private static readonly DateTime _start = new(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void GetRemaining_TooLittleToGoBy_IsNull()
    {
        var estimator = new ProgressEstimator();
        Assert.Null(estimator.GetRemaining(_start));

        estimator.Add(_start, 1);
        Assert.Null(estimator.GetRemaining(_start.AddMinutes(1)));

        estimator.Add(_start.AddSeconds(2), 2);
        Assert.Null(estimator.GetRemaining(_start.AddSeconds(2)));
        Assert.NotNull(estimator.GetRemaining(_start.AddSeconds(3)));
    }

    [Fact]
    public void GetRemaining_ItemsDoneBeforeAtTheStart_SoonForgotten()
    {
        var estimator = new ProgressEstimator();
        estimator.Add(_start, 0);
        estimator.Add(_start.AddSeconds(0.5), 24);
        Assert.Null(estimator.GetRemaining(_start.AddSeconds(5)));

        // Another two quick seconds, then one percent every ten seconds
        estimator.Add(_start.AddSeconds(2), 50);
        for (var i = 1; i <= 6; i++)
        {
            estimator.Add(_start.AddSeconds(2 + (i * 10)), 50 + i);
        }

        Assert.Equal(440, estimator.GetRemaining(_start.AddSeconds(62))!.Value.TotalSeconds, 3);
    }

    [Fact]
    public void GetRemaining_NoProgressYet_GoesByTheLastRun()
    {
        var lastRun = TimeSpan.FromSeconds(60);
        var estimator = new ProgressEstimator();
        estimator.Add(_start, 0);

        Assert.Equal(50, estimator.GetRemaining(_start, _start.AddSeconds(10), lastRun)!.Value.TotalSeconds, 3);
        Assert.Null(estimator.GetRemaining(_start, _start.AddSeconds(70), lastRun));
        Assert.Null(estimator.GetRemaining(_start, _start.AddSeconds(10), null));

        // The first progress is worth more than the last run
        estimator.Add(_start.AddSeconds(10), 50);
        Assert.Equal(10, estimator.GetRemaining(_start, _start.AddSeconds(10), lastRun)!.Value.TotalSeconds, 3);
    }

    [Fact]
    public void GetRemaining_SteadyProgress_IsTheRest()
    {
        var estimator = new ProgressEstimator();
        for (var minute = 0; minute <= 20; minute++)
        {
            estimator.Add(_start.AddMinutes(minute), minute);
        }

        Assert.Equal(80, estimator.GetRemaining(_start.AddMinutes(20))!.Value.TotalMinutes, 3);
    }

    [Fact]
    public void GetRemaining_FastStart_IsForgotten()
    {
        var estimator = new ProgressEstimator();

        // Half of the items were done before and take no time, the others 0.1 % per minute
        estimator.Add(_start, 0);
        estimator.Add(_start.AddSeconds(30), 50);
        for (var minute = 1; minute <= 10; minute++)
        {
            estimator.Add(_start.AddSeconds(30).AddMinutes(minute), 50 + (minute * 0.1));
        }

        Assert.Equal(490, estimator.GetRemaining(_start.AddSeconds(30).AddMinutes(10))!.Value.TotalMinutes, 1);
    }

    [Fact]
    public void GetRemaining_BetweenSteps_CountsDown()
    {
        var estimator = new ProgressEstimator();
        estimator.Add(_start, 0);
        estimator.Add(_start.AddMinutes(1), 25);

        Assert.Equal(180, estimator.GetRemaining(_start.AddMinutes(1))!.Value.TotalSeconds, 3);
        Assert.Equal(140, estimator.GetRemaining(_start.AddMinutes(1).AddSeconds(40))!.Value.TotalSeconds, 3);
    }

    [Fact]
    public void GetRemaining_Stalled_Grows()
    {
        var estimator = new ProgressEstimator();
        estimator.Add(_start, 10);
        estimator.Add(_start.AddMinutes(1), 20);

        Assert.True(estimator.GetRemaining(_start.AddMinutes(4)) > estimator.GetRemaining(_start.AddMinutes(1)));
    }

    [Fact]
    public void Add_OutOfOrder_IsIgnored_StepBack_StartsAnew()
    {
        var estimator = new ProgressEstimator();
        estimator.Add(_start, 10);
        estimator.Add(_start.AddMinutes(1), 20);
        estimator.Add(_start.AddMinutes(1).AddSeconds(6), 19.9);
        Assert.Equal(8, estimator.GetRemaining(_start.AddMinutes(1))!.Value.TotalMinutes, 3);

        estimator.Add(_start.AddMinutes(2), 0);
        Assert.Null(estimator.GetRemaining(_start.AddMinutes(3)));
    }
}
