using System;
using System.IO;
using System.Threading.Tasks;
using Jellyfin.Database.Providers.Sqlite;
using MediaBrowser.Common.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Data;

public sealed class SqliteMigrationBackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public async Task MigrationBackupFast_CopiesWhatIsStillInTheWriteAheadLog()
    {
        var paths = Mock.Of<IApplicationPaths>(p => p.DataPath == _folder);
        using var writer = new SqliteConnection($"Data Source={Path.Combine(_folder, "jellyfin.db")};Pooling=False");
        await writer.OpenAsync(TestContext.Current.CancellationToken);
        using (var command = writer.CreateCommand())
        {
            command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE t(x); INSERT INTO t VALUES (7);";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var key = await new SqliteDatabaseProvider(paths, NullLogger<SqliteDatabaseProvider>.Instance).MigrationBackupFast(TestContext.Current.CancellationToken);

        using var copy = new SqliteConnection($"Data Source={Path.Combine(_folder, "SQLiteBackups", key + "_jellyfin.db")};Pooling=False");
        await copy.OpenAsync(TestContext.Current.CancellationToken);
        using var read = copy.CreateCommand();
        read.CommandText = "SELECT x FROM t";
        Assert.Equal(7L, await read.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
