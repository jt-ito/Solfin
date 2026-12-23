using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.DbConfiguration;
using Jellyfin.Database.Implementations.Locking;
using Jellyfin.Database.Providers.Postgres;
using Jellyfin.Database.Providers.Sqlite;
using Jellyfin.Server.Implementations.DatabaseConfiguration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jellyfin.Server.Implementations.DatabaseUpgrade;

/// <summary>
/// Moves a server that stores its data in SQLite to the PostgreSQL that ships with the server, and sets up new servers
/// on PostgreSQL right away.
/// </summary>
/// <remarks>
/// The old database is never changed or deleted. The data is copied into a separate database, every row is compared
/// with its original, and only when everything matches is the new database put in place and the configuration
/// switched. Any failure leaves the server on SQLite, with the old file where it was.
/// </remarks>
public static class SqliteToPostgresUpgrade
{
    private const string ImportDatabase = "jellyfin_import";
    private const string SqliteFileName = "jellyfin.db";
    private const string MigratedSuffix = ".migrated-to-postgres";
    private const string AttemptsFileName = "postgres-upgrade-attempts.txt";
    private const int MaxAttempts = 3;
    private const int BatchSize = 1000;

    private static readonly JsonSerializerOptions _hashOptions = CreateHashOptions();

    /// <summary>
    /// Decides which database this server uses and, if it is an SQLite server that can move, moves it.
    /// </summary>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="logger">The logger that reports on the startup screen.</param>
    /// <returns>A task.</returns>
    public static async Task RunAsync(IServerConfigurationManager configurationManager, ILoggerFactory loggerFactory, ILogger logger)
    {
        var paths = configurationManager.ApplicationPaths;
        var configuration = configurationManager.GetConfiguration<DatabaseConfigurationOptions>(DatabaseConfigurationStore.StoreKey);

        if (configuration?.DatabaseType is not null
            && !configuration.DatabaseType.Equals("Jellyfin-SQLite", StringComparison.OrdinalIgnoreCase))
        {
            // Already on PostgreSQL, or on a database from a plugin.
            return;
        }

        if (configuration is { KeepSqlite: true })
        {
            return;
        }

        var sqlitePath = Path.Combine(paths.DataPath, SqliteFileName);
        var settings = PostgresSettings.From(null, paths);
        if (!EmbeddedPostgresServer.BinariesExist(settings))
        {
            logger.LogInformation("The built-in PostgreSQL is not part of this build, so the server stays on SQLite");
            return;
        }

        if (!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess)
        {
            logger.LogWarning("PostgreSQL refuses to run as root, so the server stays on SQLite. Start the server as a normal user to use the built-in PostgreSQL.");
            return;
        }

        if (!File.Exists(sqlitePath))
        {
            if (configuration?.DatabaseType is null)
            {
                // A new server: there is nothing to move, so start out on PostgreSQL.
                logger.LogInformation("Setting up a new server on the built-in PostgreSQL");
                SaveConfiguration(configurationManager, NewOptions(), configuration);
            }

            return;
        }

        var attemptsFile = Path.Combine(paths.DataPath, AttemptsFileName);
        var attempts = File.Exists(attemptsFile) && int.TryParse((await File.ReadAllTextAsync(attemptsFile).ConfigureAwait(false)).Trim(), out var count) ? count : 0;
        if (attempts >= MaxAttempts)
        {
            logger.LogWarning(
                "Moving to PostgreSQL failed {Attempts} times, so the server stays on SQLite. Delete {File} to try again.",
                attempts,
                attemptsFile);
            return;
        }

        try
        {
            if (!await UpgradeAsync(configurationManager, configuration, loggerFactory, logger, sqlitePath).ConfigureAwait(false))
            {
                return;
            }

            File.Delete(attemptsFile);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(attemptsFile, (attempts + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
            logger.LogError(
                ex,
                "Moving the database to PostgreSQL failed. The server keeps using SQLite and nothing was changed in {File}. It will try again at the next start ({Attempt} of {Max} tries).",
                sqlitePath,
                attempts + 1,
                MaxAttempts);
        }
    }

    private static CustomDatabaseOptions NewOptions() => PostgresSettings.NewEmbeddedOptions();

    private static void SaveConfiguration(IServerConfigurationManager configurationManager, CustomDatabaseOptions options, DatabaseConfigurationOptions? previous)
    {
        configurationManager.SaveConfiguration(
            DatabaseConfigurationStore.StoreKey,
            new DatabaseConfigurationOptions
            {
                DatabaseType = PostgresSettings.ProviderKey,
                CustomProviderOptions = options,
                LockingBehavior = previous?.LockingBehavior ?? DatabaseLockingBehaviorTypes.NoLock
            });
    }

    private static async Task<bool> UpgradeAsync(
        IServerConfigurationManager configurationManager,
        DatabaseConfigurationOptions? previous,
        ILoggerFactory loggerFactory,
        ILogger logger,
        string sqlitePath)
    {
        var paths = configurationManager.ApplicationPaths;
        var options = NewOptions();
        var settings = PostgresSettings.From(new DatabaseConfigurationOptions { DatabaseType = PostgresSettings.ProviderKey, CustomProviderOptions = options }, paths);

        var sqliteProvider = new SqliteDatabaseProvider(paths, loggerFactory.CreateLogger<SqliteDatabaseProvider>());
        var postgresProvider = new PostgresDatabaseProvider(paths, loggerFactory.CreateLogger<PostgresDatabaseProvider>());

        await using var source = CreateSourceContext(paths, loggerFactory, sqliteProvider);
        var pending = (await source.Database.GetPendingMigrationsAsync().ConfigureAwait(false)).ToArray();
        if (pending.Length > 0)
        {
            logger.LogInformation(
                "The SQLite database still has {Count} upgrades to apply. It moves to PostgreSQL at the start after they are done.",
                pending.Length);
            return false;
        }

        logger.LogInformation("Moving the database from SQLite to the built-in PostgreSQL. {File} is kept as it is.", sqlitePath);

        await source.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)").ConfigureAwait(false);
        var backupFolder = Path.Combine(paths.DataPath, "SQLiteBackups");
        Directory.CreateDirectory(backupFolder);
        var backup = Path.Combine(backupFolder, DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-before-postgres_" + SqliteFileName);
        File.Copy(sqlitePath, backup);
        logger.LogInformation("A copy of the SQLite database was saved as {Backup}", backup);

        SetAsideLeftovers(settings, logger);

        var server = EmbeddedPostgresServer.GetOrCreate(settings, logger);
        server.EnsureRunning();
        try
        {
            server.DropDatabase(ImportDatabase);
            server.CreateDatabase(ImportDatabase);

            var targetOptions = new DbContextOptionsBuilder<JellyfinDbContext>()
                .UseNpgsql(settings.ConnectionString(ImportDatabase), o => o.MigrationsAssembly(typeof(PostgresDatabaseProvider).Assembly))
                .Options;
            await using var target = new JellyfinDbContext(targetOptions, loggerFactory.CreateLogger<JellyfinDbContext>(), postgresProvider, new NoLockBehavior(loggerFactory.CreateLogger<NoLockBehavior>()));
            await target.Database.MigrateAsync().ConfigureAwait(false);

            await target.Database.OpenConnectionAsync().ConfigureAwait(false);

            // Every row is loaded with its keys already set, in whatever order the tables come, so the checks on
            // related rows wait until all of them are in.
            await target.Database.ExecuteSqlRawAsync("SET session_replication_role = replica").ConfigureAwait(false);

            var tables = EntityTypes().ToArray();

            // The schema comes with a few rows of its own (the placeholder item, for one). The originals have them too.
            await postgresProvider.PurgeDatabase(target, tables.Select(e => target.Model.FindEntityType(e.Type)!.GetTableName()!)).ConfigureAwait(false);
            var sanitized = 0L;
            for (var i = 0; i < tables.Length; i++)
            {
                logger.LogInformation("Copying {Table} ({Index} of {Total})", tables[i].Name, i + 1, tables[i].Count);
                sanitized += await InvokeAsync<long>(nameof(CopyTableAsync), tables[i].Type, source, target, logger).ConfigureAwait(false);
            }

            await CopyMigrationHistoryAsync(source, target).ConfigureAwait(false);
            await target.Database.ExecuteSqlRawAsync("SET session_replication_role = DEFAULT").ConfigureAwait(false);
            await postgresProvider.AfterBulkImport(target, CancellationToken.None).ConfigureAwait(false);

            logger.LogInformation("Checking every copied row against the original");
            foreach (var table in tables)
            {
                var (sourceCount, sourceHash) = await InvokeAsync<(long, ulong)>(nameof(DigestAsync), table.Type, source).ConfigureAwait(false);
                var (targetCount, targetHash) = await InvokeAsync<(long, ulong)>(nameof(DigestAsync), table.Type, target).ConfigureAwait(false);
                if (sourceCount != targetCount || sourceHash != targetHash)
                {
                    throw new InvalidOperationException(
                        $"The table {table.Name} does not match after the copy (SQLite: {sourceCount} rows, PostgreSQL: {targetCount} rows). Nothing was changed.");
                }
            }

            if (sanitized > 0)
            {
                logger.LogWarning("{Count} text values held a NUL character, which PostgreSQL cannot store, and had it removed", sanitized);
            }

            await target.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
        catch
        {
            server.DropDatabase(ImportDatabase);
            server.Stop();
            throw;
        }

        // Everything matched: put the new database in place and switch over.
        server.DropDatabase(settings.Database);
        server.RenameDatabase(ImportDatabase, settings.Database);
        SaveConfiguration(configurationManager, options, previous);
        server.Stop();

        SqliteConnection.ClearAllPools();
        var moved = sqlitePath + MigratedSuffix;
        File.Move(sqlitePath, moved, overwrite: true);
        foreach (var extra in new[] { "-wal", "-shm" })
        {
            if (File.Exists(sqlitePath + extra))
            {
                File.Move(sqlitePath + extra, moved + extra, overwrite: true);
            }
        }

        logger.LogInformation("The database now lives in the built-in PostgreSQL. The old file was renamed to {File}", moved);
        return true;
    }

    private static void SetAsideLeftovers(PostgresSettings settings, ILogger logger)
    {
        // A data folder that exists although the configuration is not on PostgreSQL is what an earlier try that did not
        // finish left behind. Its password is unknown, so it is moved aside (not deleted) and a new one is made.
        var folder = Path.GetFullPath(settings.DataDirectory);
        if (!Directory.Exists(folder))
        {
            return;
        }

        var aside = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".old-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        logger.LogWarning("Found an unfinished PostgreSQL folder from an earlier try, moving it to {Folder}", aside);
        Directory.Move(folder, aside);
    }

    private static JellyfinDbContext CreateSourceContext(MediaBrowser.Common.Configuration.IApplicationPaths paths, ILoggerFactory loggerFactory, SqliteDatabaseProvider provider)
    {
        var builder = new DbContextOptionsBuilder<JellyfinDbContext>();
        provider.Initialise(builder, new DatabaseConfigurationOptions { DatabaseType = "Jellyfin-SQLite" });
        return new JellyfinDbContext(builder.Options, loggerFactory.CreateLogger<JellyfinDbContext>(), provider, new NoLockBehavior(loggerFactory.CreateLogger<NoLockBehavior>()));
    }

    private static IEnumerable<(string Name, Type Type, int Count)> EntityTypes()
    {
        var sets = typeof(JellyfinDbContext).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(e => e.PropertyType.IsGenericType && e.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .Select(e => e.PropertyType.GetGenericArguments()[0])
            .ToArray();
        return sets.Select((e, i) => (e.Name, e, sets.Length));
    }

    private static async Task<T> InvokeAsync<T>(string method, Type entityType, params object[] arguments)
    {
        var info = typeof(SqliteToPostgresUpgrade).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entityType);
        return await ((Task<T>)info.Invoke(null, arguments)!).ConfigureAwait(false);
    }

    private static async Task<long> CopyTableAsync<T>(JellyfinDbContext source, JellyfinDbContext target, ILogger logger)
        where T : class
    {
        var textProperties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(e => e.PropertyType == typeof(string) && e.CanRead && e.CanWrite && e.GetIndexParameters().Length == 0)
            .ToArray();
        var sanitized = 0L;
        var written = 0L;
        var batch = new List<T>(BatchSize);

        async Task FlushAsync()
        {
            if (batch.Count == 0)
            {
                return;
            }

            target.AddRange(batch);
            await target.SaveChangesAsync().ConfigureAwait(false);
            target.ChangeTracker.Clear();
            written += batch.Count;
            batch.Clear();
        }

        await foreach (var entity in source.Set<T>().AsNoTracking().AsAsyncEnumerable().ConfigureAwait(false))
        {
            foreach (var property in textProperties)
            {
                if (property.GetValue(entity) is string text && text.Contains('\0', StringComparison.Ordinal))
                {
                    property.SetValue(entity, text.Replace("\0", string.Empty, StringComparison.Ordinal));
                    sanitized++;
                }
            }

            batch.Add(entity);
            if (batch.Count >= BatchSize)
            {
                await FlushAsync().ConfigureAwait(false);
            }
        }

        await FlushAsync().ConfigureAwait(false);
        logger.LogInformation("Copied {Rows} rows of {Table}", written, typeof(T).Name);
        return sanitized;
    }

    private static async Task CopyMigrationHistoryAsync(JellyfinDbContext source, JellyfinDbContext target)
    {
        var sourceHistory = source.GetService<IHistoryRepository>();
        var targetHistory = target.GetService<IHistoryRepository>();
        var present = (await targetHistory.GetAppliedMigrationsAsync().ConfigureAwait(false)).Select(e => e.MigrationId).ToHashSet(StringComparer.Ordinal);
        foreach (var row in await sourceHistory.GetAppliedMigrationsAsync().ConfigureAwait(false))
        {
            // The SQLite schema migrations mean nothing to PostgreSQL, but the code migrations that were already done
            // must not run again, and both share this table.
            if (present.Add(row.MigrationId))
            {
                await target.Database.ExecuteSqlRawAsync(targetHistory.GetInsertScript(row)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Counts the rows of a table and adds up a fingerprint of their contents that does not depend on their order.
    /// </summary>
    private static async Task<(long Count, ulong Hash)> DigestAsync<T>(JellyfinDbContext context)
        where T : class
    {
        long count = 0;
        ulong hash = 0;
        await foreach (var entity in context.Set<T>().AsNoTracking().AsAsyncEnumerable().ConfigureAwait(false))
        {
            var json = JsonSerializer.Serialize(entity, _hashOptions).Replace("\\u0000", string.Empty, StringComparison.Ordinal);
            hash = unchecked(hash + BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(json)), 0));
            count++;
        }

        return (count, hash);
    }

    private static JsonSerializerOptions CreateHashOptions()
    {
        var options = new JsonSerializerOptions
        {
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        options.Converters.Add(new MicrosecondDateTimeConverter());
        options.Converters.Add(new MicrosecondDateTimeOffsetConverter());
        return options;
    }

    // PostgreSQL keeps microseconds, SQLite kept a tenth of that. Both sides are compared at the coarser precision, and
    // a date is the same moment whatever offset it was written with.
    private sealed class MicrosecondDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteNumberValue((value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value).Ticks / 10);
    }

    private sealed class MicrosecondDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTimeOffset();

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value.UtcTicks / 10);
    }
}
