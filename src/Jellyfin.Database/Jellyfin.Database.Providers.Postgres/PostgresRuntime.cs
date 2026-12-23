using System;

namespace Jellyfin.Database.Providers.Postgres;

/// <summary>
/// Process wide settings that have to be made before the first connection.
/// </summary>
public static class PostgresRuntime
{
    private static bool _initialized;

    /// <summary>
    /// Makes Npgsql accept dates of any kind. Jellyfin stores all dates as UTC, but not every value carries that in
    /// its kind, which the stricter default refuses to write.
    /// </summary>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);
        _initialized = true;
    }
}
