using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.DbConfiguration;
using MediaBrowser.Common.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jellyfin.Database.Providers.Postgres;

/// <summary>
/// Configures jellyfin to use a PostgreSQL database, by default the one that ships with the server.
/// </summary>
[JellyfinDatabaseProviderKey(PostgresSettings.ProviderKey)]
public sealed class PostgresDatabaseProvider : IJellyfinDatabaseProvider
{
    private const string BackupPrefix = "jellyfin_backup_";

    // Tables over 64 MB that are at least four times the size their rows need. Run after ANALYZE.
    internal const string BloatedTablesSql =
        """
        SELECT c.oid::regclass::text AS "Value"
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind = 'r' AND n.nspname = current_schema() AND c.reltuples >= 0
          AND pg_relation_size(c.oid) > 67108864
          AND pg_relation_size(c.oid) > 4 * c.reltuples * (28 + COALESCE(
              (SELECT SUM(s.avg_width * (1 - s.null_frac)) FROM pg_stats s WHERE s.schemaname = n.nspname AND s.tablename = c.relname), 0))
        """;

    private readonly IApplicationPaths _applicationPaths;
    private readonly ILogger<PostgresDatabaseProvider> _logger;
    private PostgresSettings? _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="PostgresDatabaseProvider"/> class.
    /// </summary>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="logger">A logger.</param>
    public PostgresDatabaseProvider(IApplicationPaths applicationPaths, ILogger<PostgresDatabaseProvider> logger)
    {
        _applicationPaths = applicationPaths;
        _logger = logger;
    }

    /// <inheritdoc/>
    public IDbContextFactory<JellyfinDbContext>? DbContextFactory { get; set; }

    private EmbeddedPostgresServer Server => EmbeddedPostgresServer.GetOrCreate(_settings!, _logger);

    /// <inheritdoc/>
    public void Initialise(DbContextOptionsBuilder options, DatabaseConfigurationOptions databaseConfiguration)
    {
        PostgresRuntime.Initialize();
        _settings ??= PostgresSettings.From(databaseConfiguration, _applicationPaths);
        Server.EnsureRunning();

        options
            .UseNpgsql(_settings.ConnectionString(), npgsql => npgsql.MigrationsAssembly(GetType().Assembly))
            .AddInterceptors(new NullsLikeSqliteInterceptor())
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.MultipleCollectionIncludeWarning));
    }

    /// <inheritdoc/>
    public void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.SetDefaultDateTimeKind(DateTimeKind.Utc);
    }

    /// <inheritdoc/>
    public void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
    }

    /// <inheritdoc/>
    public Task RunScheduledOptimisation(CancellationToken cancellationToken)
        => ExecuteAsync("VACUUM (ANALYZE)", cancellationToken);

    /// <inheritdoc/>
    public async Task CompactAsync(CancellationToken cancellationToken)
    {
        if (DbContextFactory is null)
        {
            return;
        }

        var context = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var tables = await context.Database.SqlQueryRaw<string>(BloatedTablesSql).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (tables.Count == 0)
            {
                return;
            }

            context.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));

            // One connection for everything, so the setting applies: give up rather than queue behind a long query.
            await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("SET lock_timeout = '5s'", cancellationToken).ConfigureAwait(false);
            foreach (var table in tables)
            {
                _logger.LogInformation("Compacting the database table {Table}", table);

                // The name comes from the server's own catalogue, already quoted
                var sql = "VACUUM (FULL, ANALYZE) " + table;
                await context.Database.ExecuteSqlRawAsync(sql, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public Task RefreshStatistics(CancellationToken cancellationToken)
        => ExecuteAsync("ANALYZE", cancellationToken);

    /// <inheritdoc/>
    public Task RunShutdownTask(CancellationToken cancellationToken)
    {
        if (_settings is not null)
        {
            Server.Stop();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string> MigrationBackupFast(CancellationToken cancellationToken)
    {
        // A copy of the database made by the server itself, which is quick and needs no extra programs.
        var key = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        Server.CreateDatabase(BackupPrefix + key, _settings!.Database);
        return Task.FromResult(key);
    }

    /// <inheritdoc/>
    public Task RestoreBackupFast(string key, CancellationToken cancellationToken)
    {
        var backup = BackupPrefix + key;
        if (!Server.DatabaseExists(backup))
        {
            _logger.LogCritical("Tried to restore a backup that does not exist: {Key}", key);
            return Task.CompletedTask;
        }

        Server.DropDatabase(_settings!.Database);
        Server.CreateDatabase(_settings.Database, backup);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DeleteBackup(string key)
    {
        Server.DropDatabase(BackupPrefix + key);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task PurgeDatabase(JellyfinDbContext dbContext, IEnumerable<string>? tableNames)
    {
        ArgumentNullException.ThrowIfNull(tableNames);

        var tables = string.Join(", ", tableNames.Select(e => "\"" + e + "\""));
        if (tables.Length > 0)
        {
#pragma warning disable EF1002 // Table names come from the model, and names cannot be SQL parameters
            await dbContext.Database.ExecuteSqlRawAsync($"TRUNCATE TABLE {tables} RESTART IDENTITY CASCADE").ConfigureAwait(false);
#pragma warning restore EF1002
        }
    }

    /// <inheritdoc/>
    public async Task AfterBulkImport(JellyfinDbContext dbContext, CancellationToken cancellationToken)
    {
        await ResetIdentitySequencesAsync(dbContext, cancellationToken).ConfigureAwait(false);
        await dbContext.Database.ExecuteSqlRawAsync("ANALYZE", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves every identity counter past the highest value in its table. Rows that were inserted with their ids set
    /// (an import or a restore) do not advance the counter, and the next new row would then collide with one of them.
    /// </summary>
    /// <param name="dbContext">The context.</param>
    /// <param name="cancellationToken">The token to abort the operation.</param>
    /// <returns>A task.</returns>
    public static async Task ResetIdentitySequencesAsync(JellyfinDbContext dbContext, CancellationToken cancellationToken)
    {
        await dbContext.Database.ExecuteSqlRawAsync(
            """
            DO $$
            DECLARE r record;
            BEGIN
                FOR r IN SELECT table_name, column_name FROM information_schema.columns
                         WHERE table_schema = current_schema() AND is_identity = 'YES'
                LOOP
                    EXECUTE format(
                        'SELECT setval(pg_get_serial_sequence(%L, %L), COALESCE((SELECT MAX(%I) FROM %I), 0) + 1, false)',
                        quote_ident(r.table_name), r.column_name, r.column_name, r.table_name);
                END LOOP;
            END $$;
            """,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        if (DbContextFactory is null)
        {
            return;
        }

        var context = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.ExecuteSqlRawAsync(sql, cancellationToken).ConfigureAwait(false);
        }
    }
}
