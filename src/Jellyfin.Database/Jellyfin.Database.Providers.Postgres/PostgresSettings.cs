using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Database.Implementations.DbConfiguration;
using MediaBrowser.Common.Configuration;
using Npgsql;

namespace Jellyfin.Database.Providers.Postgres;

/// <summary>
/// The settings of the PostgreSQL database, read from the options in <c>database.xml</c>.
/// </summary>
public sealed class PostgresSettings
{
    /// <summary>The key of the provider in <c>database.xml</c>.</summary>
    public const string ProviderKey = "Solfin-PostgreSQL";

    /// <summary>The name of the option that holds the password of the built-in server.</summary>
    public const string PasswordOption = "password";

    /// <summary>Gets the host to connect to.</summary>
    public string Host { get; init; } = "127.0.0.1";

    /// <summary>Gets the port to connect to.</summary>
    public int Port { get; init; } = 54329;

    /// <summary>Gets the name of the database.</summary>
    public string Database { get; init; } = "jellyfin";

    /// <summary>Gets the user name.</summary>
    public string Username { get; init; } = "jellyfin";

    /// <summary>Gets the password.</summary>
    public string Password { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the server ships its own PostgreSQL and starts and stops it.</summary>
    public bool Embedded { get; init; } = true;

    /// <summary>Gets the folder with the PostgreSQL programs (it holds <c>bin/pg_ctl</c>).</summary>
    public string BinariesPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "postgres");

    /// <summary>Gets the folder where the built-in server keeps its files.</summary>
    public string DataDirectory { get; init; } = string.Empty;

    /// <summary>Gets the command timeout in seconds.</summary>
    public int CommandTimeout { get; init; } = 60;

    /// <summary>Gets the largest number of connections in the pool.</summary>
    public int MaxPoolSize { get; init; } = 40;

    /// <summary>
    /// Reads the settings.
    /// </summary>
    /// <param name="configuration">The database configuration.</param>
    /// <param name="applicationPaths">The application paths.</param>
    /// <returns>The settings.</returns>
    public static PostgresSettings From(DatabaseConfigurationOptions? configuration, IApplicationPaths applicationPaths)
    {
        var options = configuration?.CustomProviderOptions?.Options ?? [];

        string? Get(string key) => options.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
        int GetInt(string key, int fallback) => int.TryParse(Get(key), out var value) ? value : fallback;

        var defaults = new PostgresSettings();
        return new PostgresSettings
        {
            Host = Get("host") ?? defaults.Host,
            Port = GetInt("port", defaults.Port),
            Database = Get("database") ?? defaults.Database,
            Username = Get("username") ?? defaults.Username,
            Password = Get(PasswordOption) ?? string.Empty,
            Embedded = !string.Equals(Get("embedded"), bool.FalseString, StringComparison.OrdinalIgnoreCase),
            BinariesPath = Get("binaries") ?? defaults.BinariesPath,
            DataDirectory = Get("datadir") ?? Path.Combine(applicationPaths.DataPath, "postgres"),
            CommandTimeout = GetInt("command-timeout", defaults.CommandTimeout),
            MaxPoolSize = GetInt("max-pool-size", defaults.MaxPoolSize)
        };
    }

    /// <summary>
    /// Builds the connection string for a database on the server.
    /// </summary>
    /// <param name="database">The database name, or null for the configured one.</param>
    /// <returns>The connection string.</returns>
    public string ConnectionString(string? database = null)
        => new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = database ?? Database,
            Username = Username,
            Password = Password,
            CommandTimeout = CommandTimeout,
            MaxPoolSize = MaxPoolSize,
            Pooling = true,
            // Planning the large item queries takes as long as running them, so their plans are kept
            MaxAutoPrepare = 100,
            AutoPrepareMinUsages = 2,
            // The embedded server is on this machine and can be busy right after it started.
            Timeout = 30
        }.ToString();

    /// <summary>
    /// Creates the options for a new <c>database.xml</c> that uses the built-in server.
    /// </summary>
    /// <returns>The options.</returns>
    public static CustomDatabaseOptions NewEmbeddedOptions()
    {
        var bytes = new byte[24];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new CustomDatabaseOptions
        {
            PluginName = string.Empty,
            PluginAssembly = string.Empty,
            ConnectionString = string.Empty,
            Options = new System.Collections.ObjectModel.Collection<CustomDatabaseOption>(new List<CustomDatabaseOption>
            {
                new() { Key = PasswordOption, Value = Convert.ToHexString(bytes).ToLowerInvariant() }
            })
        };
    }
}
