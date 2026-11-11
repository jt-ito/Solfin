using System;

namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Works out whether the server is in maintenance, from what the administrator set up and the time.
/// Maintenance is on while it is switched on by hand (until the end time, if there is one) or inside the daily window.
/// </summary>
public static class MaintenanceMode
{
    /// <summary>
    /// The longest message that is shown.
    /// </summary>
    public const int MaxMessageLength = 500;

    private const int MaxWindowMinutes = 24 * 60;

    /// <summary>
    /// Gets the maintenance status.
    /// </summary>
    /// <param name="config">The server configuration.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="zone">The time zone the daily window is set in. Defaults to the server's.</param>
    /// <returns>The status.</returns>
    public static MaintenanceStatus GetStatus(ServerConfiguration config, DateTime utcNow, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        zone ??= TimeZoneInfo.Local;

        var active = false;
        var openEnded = false;
        DateTime? endsAt = null;
        DateTime? startsAt = null;

        if (config.MaintenanceModeEnabled)
        {
            if (config.MaintenanceEndsAt is null)
            {
                active = true;
                openEnded = true;
            }
            else if (config.MaintenanceEndsAt.Value > utcNow)
            {
                active = true;
                endsAt = config.MaintenanceEndsAt.Value;
            }
        }

        if (config.MaintenanceScheduleEnabled
            && config.MaintenanceScheduleMinutes > 0
            && TimeSpan.TryParseExact(config.MaintenanceScheduleStart, "hh\\:mm", null, out var start))
        {
            var minutes = Math.Min(config.MaintenanceScheduleMinutes, MaxWindowMinutes);
            var today = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone).Date;

            // Yesterday's window may still be going on after midnight, and tomorrow's is the next one to start.
            for (var day = -1; day <= 1; day++)
            {
                var windowStart = ToUtc(today.AddDays(day) + start, zone);
                var windowEnd = windowStart.AddMinutes(minutes);

                if (utcNow >= windowStart && utcNow < windowEnd)
                {
                    active = true;
                    endsAt = endsAt is null || windowEnd > endsAt ? windowEnd : endsAt;
                }
                else if (windowStart > utcNow && (startsAt is null || windowStart < startsAt))
                {
                    startsAt = windowStart;
                }
            }
        }

        var message = config.MaintenanceMessage?.Trim() ?? string.Empty;
        return new MaintenanceStatus
        {
            Active = active,
            EndsAt = active && !openEnded ? endsAt : null,
            StartsAt = active ? null : startsAt,
            Message = message.Length > MaxMessageLength ? message[..MaxMessageLength] : message,
            LocksOutUsers = config.MaintenanceLockOutUsers
        };
    }

    /// <summary>
    /// Tells whether people other than administrators are kept out right now.
    /// </summary>
    /// <param name="config">The server configuration.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns>True while maintenance is on and it locks users out.</returns>
    public static bool IsLockingOutUsers(ServerConfiguration config, DateTime utcNow)
    {
        var status = GetStatus(config, utcNow);
        return status.Active && status.LocksOutUsers;
    }

    private static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            return TimeZoneInfo.ConvertTimeToUtc(unspecified, zone);
        }
        catch (ArgumentException)
        {
            // The clock skips this time when it goes forward for summer time; use the hour after it.
            return TimeZoneInfo.ConvertTimeToUtc(unspecified.AddHours(1), zone);
        }
    }
}
