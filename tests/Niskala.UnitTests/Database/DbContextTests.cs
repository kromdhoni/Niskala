using System.IO;
using Microsoft.Data.Sqlite;
using Niskala.Storage.Database;
using Xunit;

namespace Niskala.UnitTests.Database;

/// <summary>
/// Uji inisialisasi basis data SQLite: pembuatan berkas, tabel, dan mode WAL.
/// </summary>
public sealed class DbContextTests : IDisposable
{
    private readonly string _dbPath;

    public DbContextTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), "niskala-dbtest-" + Guid.NewGuid().ToString("N") + ".db");
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }

            var walPath = _dbPath + "-wal";
            if (File.Exists(walPath))
            {
                File.Delete(walPath);
            }

            var shmPath = _dbPath + "-shm";
            if (File.Exists(shmPath))
            {
                File.Delete(shmPath);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void DbContext_CreatesDatabaseAndTables()
    {
        using var factory = new SqliteDbConnectionFactory(_dbPath);
        using var context = new VaultDbContext(factory);

        Assert.True(File.Exists(_dbPath), "Berkas database harus dibuat.");

        using var connection = factory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='objects';";
        var result = command.ExecuteScalar();
        Assert.Equal("objects", result);
    }

    [Fact]
    public void DbContext_WalModeEnabled()
    {
        using var factory = new SqliteDbConnectionFactory(_dbPath);
        using var context = new VaultDbContext(factory);

        using var connection = factory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        var mode = command.ExecuteScalar()?.ToString();
        Assert.Equal("wal", mode, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void DbContext_CanOpenMultipleConnections()
    {
        using var factory = new SqliteDbConnectionFactory(_dbPath);
        using var context = new VaultDbContext(factory);

        using var conn1 = context.OpenConnection();
        using var conn2 = context.OpenConnection();

        Assert.Equal(System.Data.ConnectionState.Open, conn1.State);
        Assert.Equal(System.Data.ConnectionState.Open, conn2.State);
    }
}
