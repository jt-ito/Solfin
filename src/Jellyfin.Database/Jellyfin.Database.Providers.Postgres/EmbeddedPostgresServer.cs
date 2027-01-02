using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jellyfin.Database.Providers.Postgres;

/// <summary>
/// Starts and stops the PostgreSQL server that ships with the server, and does the few jobs that need a connection
/// to the server itself rather than to the Jellyfin database (creating, copying, renaming and dropping databases).
/// </summary>
public sealed class EmbeddedPostgresServer
{
    private const string ConfigFileName = "postgresql.solfin.conf";
    private static readonly ConcurrentDictionary<string, EmbeddedPostgresServer> _servers = new();

    private readonly PostgresSettings _settings;
    private readonly ILogger _logger;
    private readonly object _lock = new();
    private bool _running;

    private EmbeddedPostgresServer(PostgresSettings settings, ILogger logger)
    {
        _settings = settings;
        _logger = logger;
    }

    /// <summary>
    /// Gets the one server object for the settings, so the database provider and the import share it.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="logger">A logger.</param>
    /// <returns>The server.</returns>
    public static EmbeddedPostgresServer GetOrCreate(PostgresSettings settings, ILogger logger)
    {
        PostgresRuntime.Initialize();
        return _servers.GetOrAdd(Path.GetFullPath(settings.DataDirectory), _ => new EmbeddedPostgresServer(settings, logger));
    }

    /// <summary>
    /// Whether the PostgreSQL programs are there.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>True when the server can be started.</returns>
    public static bool BinariesExist(PostgresSettings settings) => File.Exists(Executable(settings, "pg_ctl")) && File.Exists(Executable(settings, "initdb"));

    /// <summary>
    /// Makes sure the server is running and the database exists. Safe to call again and again.
    /// </summary>
    public void EnsureRunning()
    {
        if (_running)
        {
            return;
        }

        lock (_lock)
        {
            if (_running)
            {
                return;
            }

            if (_settings.Embedded)
            {
                Start();
            }

            CreateDatabaseIfMissing(_settings.Database);
            _running = true;
        }
    }

    /// <summary>
    /// Stops the server, if this process started it.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            NpgsqlConnection.ClearAllPools();
            if (!_running || !_settings.Embedded)
            {
                return;
            }

            _logger.LogInformation("Stopping the PostgreSQL server");
            RunPgCtl("stop -m fast -w -t 60", throwOnFailure: false);
            _running = false;
        }
    }

    /// <summary>
    /// Whether a database exists on the server.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it exists.</returns>
    public bool DatabaseExists(string name)
    {
        using var connection = OpenAdminConnection();
        using var command = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        command.Parameters.AddWithValue("name", name);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// Creates a database, optionally as a copy of another one that nobody is connected to.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="template">The database to copy, or null for an empty one.</param>
    public void CreateDatabase(string name, string? template = null)
    {
        NpgsqlConnection.ClearAllPools();
        var sql = template is null
            ? $"CREATE DATABASE {Quote(name)} ENCODING 'UTF8' LC_COLLATE 'C' LC_CTYPE 'C' TEMPLATE template0"
            : $"CREATE DATABASE {Quote(name)} TEMPLATE {Quote(template)}";
        Execute(sql);
    }

    /// <summary>
    /// Drops a database, disconnecting anybody who is still connected.
    /// </summary>
    /// <param name="name">The name.</param>
    public void DropDatabase(string name)
    {
        NpgsqlConnection.ClearAllPools();
        Execute($"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)");
    }

    /// <summary>
    /// Renames a database.
    /// </summary>
    /// <param name="name">The current name.</param>
    /// <param name="newName">The new name.</param>
    public void RenameDatabase(string name, string newName)
    {
        NpgsqlConnection.ClearAllPools();
        Execute($"ALTER DATABASE {Quote(name)} RENAME TO {Quote(newName)}");
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Executable(PostgresSettings settings, string name)
        => Path.Combine(settings.BinariesPath, "bin", OperatingSystem.IsWindows() ? name + ".exe" : name);

    private void CreateDatabaseIfMissing(string name)
    {
        if (!DatabaseExists(name))
        {
            _logger.LogInformation("Creating the PostgreSQL database {Database}", name);
            CreateDatabase(name);
        }
    }

    // The connection is only disposed on the path that does not return it.
#pragma warning disable IDISP011 // Don't return disposed instance
    private NpgsqlConnection OpenAdminConnection()
    {
        // The server can still be starting up when pg_ctl returns on a slow disk, so retry for a moment.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var connection = new NpgsqlConnection(_settings.ConnectionString("postgres"));
            try
            {
                connection.Open();
                return connection;
            }
            catch (NpgsqlException) when (DateTime.UtcNow < deadline)
            {
                connection.Dispose();
                System.Threading.Thread.Sleep(500);
            }
        }
    }
#pragma warning restore IDISP011

    private void Execute(string sql)
    {
        using var connection = OpenAdminConnection();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private void Start()
    {
        if (!BinariesExist(_settings))
        {
            throw new InvalidOperationException(
                $"The built-in PostgreSQL was not found in '{_settings.BinariesPath}'. It should be in a 'postgres' folder next to the server program.");
        }

        var dataDirectory = Path.GetFullPath(_settings.DataDirectory);
        if (!File.Exists(Path.Combine(dataDirectory, "PG_VERSION")))
        {
            InitialiseDataDirectory(dataDirectory);
        }

        WriteConfiguration(dataDirectory);

        if (RunPgCtl("status", throwOnFailure: false) == 0)
        {
            _logger.LogInformation("The PostgreSQL server is already running");
            return;
        }

        _logger.LogInformation("Starting the PostgreSQL server on port {Port}", _settings.Port);
        var logFile = Path.Combine(Path.GetDirectoryName(dataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!, "postgres.log");
        var code = RunPgCtl($"start -w -t 120 -l \"{logFile}\"", throwOnFailure: false);
        if (code != 0)
        {
            throw new InvalidOperationException($"The PostgreSQL server did not start (exit code {code}). See {logFile} for the reason.");
        }
    }

    private void InitialiseDataDirectory(string dataDirectory)
    {
        if (!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(
                "PostgreSQL refuses to run as the root user. Start the server as a normal user, or set the 'embedded' option to false in database.xml and point it at your own PostgreSQL.");
        }

        _logger.LogInformation("Creating the PostgreSQL data folder {Folder}", dataDirectory);
        Directory.CreateDirectory(dataDirectory);
        var passwordFile = Path.Combine(Path.GetTempPath(), "solfin-pg-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(passwordFile, _settings.Password);
            var info = new ProcessStartInfo(Executable(_settings, "initdb"))
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            // The C locale sorts by bytes, which is how SQLite sorted, so lists keep their order.
            foreach (var argument in new[] { "-D", dataDirectory, "-U", _settings.Username, "-E", "UTF8", "--locale=C", "--auth=scram-sha-256", "--pwfile=" + passwordFile })
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start initdb.");
            var output = new StringBuilder();
            process.OutputDataReceived += (_, e) => output.AppendLine(e.Data);
            process.ErrorDataReceived += (_, e) => output.AppendLine(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(180_000) || process.ExitCode != 0)
            {
                throw new InvalidOperationException("initdb failed: " + output);
            }
        }
        finally
        {
            File.Delete(passwordFile);
        }
    }

    private void WriteConfiguration(string dataDirectory)
    {
        var content = new StringBuilder()
            .AppendLine("# Written by the server on every start. Change the options in database.xml instead.")
            .AppendLine("listen_addresses = '" + _settings.Host + "'")
            .AppendLine("port = " + _settings.Port)
            .AppendLine("max_connections = 100")
            .AppendLine("shared_buffers = 64MB")
            .AppendLine("effective_cache_size = 512MB")
            .AppendLine("work_mem = 8MB")
            .AppendLine("maintenance_work_mem = 64MB")
            // A crash can lose the last fraction of a second of writes, but never corrupts the database. Playback
            // progress is saved all the time, so waiting for the disk each time is not worth it.
            .AppendLine("synchronous_commit = off")
            .AppendLine("wal_compression = on")
            .AppendLine("max_wal_size = 1GB")
            .AppendLine("checkpoint_timeout = 15min")
            .AppendLine("log_min_messages = warning");
        if (!OperatingSystem.IsWindows())
        {
            content.AppendLine("unix_socket_directories = ''");
        }

        File.WriteAllText(Path.Combine(dataDirectory, ConfigFileName), content.ToString());

        var main = Path.Combine(dataDirectory, "postgresql.conf");
        var include = "include_if_exists = '" + ConfigFileName + "'";
        if (!File.ReadAllText(main).Contains(include, StringComparison.Ordinal))
        {
            File.AppendAllText(main, Environment.NewLine + include + Environment.NewLine);
        }
    }

    private int RunPgCtl(string arguments, bool throwOnFailure)
    {
        // The output is not captured: the server that pg_ctl starts keeps the pipes open, which would make waiting for
        // them hang. The server writes its log to a file instead.
        var info = new ProcessStartInfo(Executable(_settings, "pg_ctl"), "-D \"" + Path.GetFullPath(_settings.DataDirectory) + "\" " + arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start pg_ctl.");
        if (!process.WaitForExit(180_000))
        {
            process.Kill(true);
            throw new TimeoutException("pg_ctl " + arguments + " did not finish.");
        }

        if (throwOnFailure && process.ExitCode != 0)
        {
            throw new InvalidOperationException("pg_ctl " + arguments + " failed with exit code " + process.ExitCode);
        }

        return process.ExitCode;
    }
}
