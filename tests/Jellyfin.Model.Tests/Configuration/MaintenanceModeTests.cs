using System;
using MediaBrowser.Model.Configuration;
using Xunit;

namespace Jellyfin.Model.Tests.Configuration;

public class MaintenanceModeTests
{
    private static readonly DateTime _noon = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    private static MaintenanceStatus Status(ServerConfiguration config, DateTime now)
        => MaintenanceMode.GetStatus(config, now, TimeZoneInfo.Utc);

    private static ServerConfiguration Scheduled(string start, int minutes) => new()
    {
        MaintenanceScheduleEnabled = true,
        MaintenanceScheduleStart = start,
        MaintenanceScheduleMinutes = minutes
    };

    [Fact]
    public void Default_IsNotInMaintenance()
    {
        var status = Status(new ServerConfiguration(), _noon);

        Assert.False(status.Active);
        Assert.Null(status.EndsAt);
        Assert.Null(status.StartsAt);
    }

    [Fact]
    public void SwitchedOnByHand_WithoutEnd_LastsUntilSwitchedOff()
    {
        var status = Status(new ServerConfiguration { MaintenanceModeEnabled = true }, _noon);

        Assert.True(status.Active);
        Assert.Null(status.EndsAt);
    }

    [Fact]
    public void SwitchedOnByHand_WithEnd_EndsThere()
    {
        var end = _noon.AddHours(2);
        var config = new ServerConfiguration { MaintenanceModeEnabled = true, MaintenanceEndsAt = end };

        Assert.Equal(end, Status(config, _noon).EndsAt);
        Assert.True(Status(config, _noon).Active);
        Assert.False(Status(config, end.AddMinutes(1)).Active);
    }

    [Theory]
    [InlineData(2, 59, false)]
    [InlineData(3, 0, true)]
    [InlineData(4, 59, true)]
    [InlineData(5, 0, false)]
    public void DailyWindow_IsOnOnlyInsideTheWindow(int hour, int minute, bool expected)
    {
        var now = new DateTime(2026, 11, 6, hour, minute, 0, DateTimeKind.Utc);

        Assert.Equal(expected, Status(Scheduled("03:00", 120), now).Active);
    }

    [Fact]
    public void DailyWindow_ReportsWhenItEndsAndWhenTheNextOneStarts()
    {
        var during = Status(Scheduled("03:00", 120), new DateTime(2026, 11, 6, 3, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 6, 5, 0, 0, DateTimeKind.Utc), during.EndsAt);
        Assert.Null(during.StartsAt);

        var before = Status(Scheduled("03:00", 120), new DateTime(2026, 11, 6, 1, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 6, 3, 0, 0, DateTimeKind.Utc), before.StartsAt);

        var after = Status(Scheduled("03:00", 120), _noon);
        Assert.Equal(new DateTime(2026, 11, 7, 3, 0, 0, DateTimeKind.Utc), after.StartsAt);
    }

    [Fact]
    public void DailyWindow_CanRunPastMidnight()
    {
        var config = Scheduled("23:00", 120);

        Assert.True(Status(config, new DateTime(2026, 11, 6, 23, 30, 0, DateTimeKind.Utc)).Active);

        var after = Status(config, new DateTime(2026, 11, 7, 0, 30, 0, DateTimeKind.Utc));
        Assert.True(after.Active);
        Assert.Equal(new DateTime(2026, 11, 7, 1, 0, 0, DateTimeKind.Utc), after.EndsAt);
        Assert.False(Status(config, new DateTime(2026, 11, 7, 1, 0, 0, DateTimeKind.Utc)).Active);
    }

    [Theory]
    [InlineData("3am", 120)]
    [InlineData("25:00", 120)]
    [InlineData("", 120)]
    [InlineData("03:00", 0)]
    public void DailyWindow_WithBadSettings_IsIgnored(string start, int minutes)
    {
        Assert.False(Status(Scheduled(start, minutes), new DateTime(2026, 11, 6, 3, 30, 0, DateTimeKind.Utc)).Active);
    }

    [Fact]
    public void ByHandAndDaily_AreBothCounted()
    {
        var config = Scheduled("03:00", 120);
        config.MaintenanceModeEnabled = true;
        config.MaintenanceEndsAt = new DateTime(2026, 11, 6, 4, 0, 0, DateTimeKind.Utc);

        // Both are going on; it ends when the later one ends.
        var status = Status(config, new DateTime(2026, 11, 6, 3, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 6, 5, 0, 0, DateTimeKind.Utc), status.EndsAt);
    }

    [Fact]
    public void Message_IsTrimmedAndCapped()
    {
        var config = new ServerConfiguration { MaintenanceModeEnabled = true, MaintenanceMessage = "  Back soon  " };
        Assert.Equal("Back soon", Status(config, _noon).Message);

        config.MaintenanceMessage = new string('x', MaintenanceMode.MaxMessageLength + 50);
        Assert.Equal(MaintenanceMode.MaxMessageLength, Status(config, _noon).Message.Length);
    }

    [Fact]
    public void LockingOutUsers_NeedsMaintenanceToBeOn()
    {
        var config = new ServerConfiguration { MaintenanceLockOutUsers = true };
        Assert.False(MaintenanceMode.IsLockingOutUsers(config, _noon));

        config.MaintenanceModeEnabled = true;
        Assert.True(MaintenanceMode.IsLockingOutUsers(config, _noon));

        config.MaintenanceLockOutUsers = false;
        Assert.False(MaintenanceMode.IsLockingOutUsers(config, _noon));
    }

    // US clocks: they went forward at 02:00 on 2026-03-08 (02:00-03:00 never happens) and back at 02:00 on 2026-11-01
    // (01:00-02:00 happens twice). The daily window is set in the server's time zone, so these nights are the risky ones.
    private static TimeZoneInfo NewYork()
    {
        foreach (var id in new[] { "America/New_York", "Eastern Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
                // Try the other kind of name; Windows and Linux call the zone differently.
            }
        }

        throw new InvalidOperationException("No Eastern time zone on this machine.");
    }

    private static DateTime Utc(int month, int day, int hour, int minute)
        => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void SpringForward_WindowAtATimeThatDoesNotExist_StartsAtTheNextHour()
    {
        var zone = NewYork();
        var config = Scheduled("02:30", 60);

        // 02:30 is skipped that night, so the window starts at 03:30 summer time, which is 07:30 UTC.
        Assert.Equal(Utc(3, 8, 7, 30), MaintenanceMode.GetStatus(config, Utc(3, 8, 6, 0), zone).StartsAt);
        Assert.False(MaintenanceMode.GetStatus(config, Utc(3, 8, 7, 29), zone).Active);
        Assert.True(MaintenanceMode.GetStatus(config, Utc(3, 8, 7, 31), zone).Active);
        Assert.False(MaintenanceMode.GetStatus(config, Utc(3, 8, 8, 31), zone).Active);
    }

    [Fact]
    public void SpringForward_WindowAcrossTheChange_LastsItsRealLength()
    {
        var zone = NewYork();
        var config = Scheduled("01:00", 120);

        // 01:00 winter time is 06:00 UTC. Two real hours later it is 08:00 UTC, which the clock calls 04:00 (not 03:00).
        var during = MaintenanceMode.GetStatus(config, Utc(3, 8, 7, 30), zone);
        Assert.True(during.Active);
        Assert.Equal(Utc(3, 8, 8, 0), during.EndsAt);
        Assert.False(MaintenanceMode.GetStatus(config, Utc(3, 8, 8, 0), zone).Active);
    }

    [Fact]
    public void SpringForward_NextDayStartsAtTheSameClockTimeAnHourEarlierInUtc()
    {
        var zone = NewYork();
        var config = Scheduled("03:00", 60);

        // 03:00 on 7 March is 08:00 UTC (winter), and on 8 March it is 07:00 UTC (summer).
        Assert.Equal(Utc(3, 7, 8, 0), MaintenanceMode.GetStatus(config, Utc(3, 7, 0, 0), zone).StartsAt);
        Assert.Equal(Utc(3, 8, 7, 0), MaintenanceMode.GetStatus(config, Utc(3, 7, 9, 30), zone).StartsAt);
    }

    [Fact]
    public void FallBack_WindowAtATimeThatHappensTwice_HappensOnce()
    {
        var zone = NewYork();
        var config = Scheduled("01:30", 60);

        // 01:30 happens twice that night; the later one (winter time, 06:30 UTC) is the one used.
        Assert.False(MaintenanceMode.GetStatus(config, Utc(11, 1, 5, 45), zone).Active);
        Assert.True(MaintenanceMode.GetStatus(config, Utc(11, 1, 6, 45), zone).Active);
        Assert.Equal(Utc(11, 1, 7, 30), MaintenanceMode.GetStatus(config, Utc(11, 1, 6, 45), zone).EndsAt);

        // And it does not start again an hour later.
        Assert.False(MaintenanceMode.GetStatus(config, Utc(11, 1, 8, 0), zone).Active);
        Assert.Equal(Utc(11, 2, 6, 30), MaintenanceMode.GetStatus(config, Utc(11, 1, 8, 0), zone).StartsAt);
    }

    [Fact]
    public void FallBack_WindowAcrossTheChange_LastsItsRealLength()
    {
        var zone = NewYork();
        var config = Scheduled("00:30", 180);

        // 00:30 summer time is 04:30 UTC; three real hours later is 07:30 UTC, although the clock repeats an hour.
        var during = MaintenanceMode.GetStatus(config, Utc(11, 1, 6, 30), zone);
        Assert.True(during.Active);
        Assert.Equal(Utc(11, 1, 7, 30), during.EndsAt);
        Assert.False(MaintenanceMode.GetStatus(config, Utc(11, 1, 7, 30), zone).Active);
    }

    [Fact]
    public void FallBack_NextDayStartsAtTheSameClockTimeAnHourLaterInUtc()
    {
        var zone = NewYork();
        var config = Scheduled("03:00", 60);

        // 03:00 on 31 October is 07:00 UTC (summer), and on 1 November it is 08:00 UTC (winter).
        Assert.Equal(Utc(10, 31, 7, 0), MaintenanceMode.GetStatus(config, Utc(10, 31, 0, 0), zone).StartsAt);
        Assert.Equal(Utc(11, 1, 8, 0), MaintenanceMode.GetStatus(config, Utc(10, 31, 9, 0), zone).StartsAt);
    }
}
