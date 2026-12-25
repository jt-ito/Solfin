using System;
using Emby.Server.Implementations.ScheduledTasks.Triggers;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.ScheduledTasks;

public class IntervalTriggerTests
{
    private static readonly DateTime _now = new(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(48, 1 / 60d)] // overdue: a minute after startup
    [InlineData(20, 4)] // the rest of the interval, a restart does not begin it anew
    public void GetNextRun_CountsFromTheLastRun(int hoursAgo, double expectedHours)
    {
        var next = IntervalTrigger.GetNextRun(_now.AddHours(-hoursAgo), DateTime.MinValue, TimeSpan.FromHours(24), _now);

        Assert.Equal(expectedHours, (next - _now).TotalHours, 3);
    }
}
