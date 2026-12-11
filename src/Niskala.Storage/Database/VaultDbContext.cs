using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Niskala.Storage.Database;

/// <summary>
/// Kelola siklus hidup koneksi SQLite dan inisialisasi skema. Setiap
/// operasi basis data membuka koneksi baru dari pabrik, menjamin tidak
/// ada koneksi bocor dan transaksi tunggal per operasi.
/// </summary>
public sealed class VaultDbContext : IDisposable
{
    private readonly IDbConnectionFactory _factory;
    private bool _disposed;

    public VaultDbContext(IDbConnectionFactory factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));

        var directory = Path.GetDirectoryName(_factory.DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = _factory.CreateConnection();
        connection.Open();
        ExecuteNonQuery(connection, Schema.CreateTable);
        EnsureIsDeletedColumn(connection);
        ExecuteNonQuery(connection, Schema.CreateIndexes);
        ExecuteNonQuery(connection, Schema.CreateCategoryTable);
        ExecuteNonQuery(connection, Schema.InsertDefaultCategories,
            ("$now", DateTime.UtcNow.ToString("o")));
        SetWalMode(connection);
    }

    public DbConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var connection = _factory.CreateConnection();
        connection.Open();
        return connection;
    }

    private static void ExecuteNonQuery(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Tambah kolom <c>is_deleted</c> pada basis data lama yang dibuat
    /// sebelum fitur Secure Trash ada (CREATE TABLE IF NOT EXISTS tidak
    /// mengubah tabel yang sudah ada).
    /// </summary>
    private static void EnsureIsDeletedColumn(DbConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(objects);";

        var hasColumn = false;
        using (var reader = check.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "is_deleted", StringComparison.OrdinalIgnoreCase))
                {
                    hasColumn = true;
                    break;
                }
            }
        }

        if (!hasColumn)
        {
            ExecuteNonQuery(connection, Schema.AddIsDeletedColumn);
        }
    }

    private static void ExecuteNonQuery(DbConnection connection, string sql, (string Name, string Value) parameter)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new SqliteParameter(parameter.Name, parameter.Value));
        command.ExecuteNonQuery();
    }

    private static void SetWalMode(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;";
        command.ExecuteNonQuery();

        using var syncCommand = connection.CreateCommand();
        syncCommand.CommandText = "PRAGMA synchronous=NORMAL;";
        syncCommand.ExecuteNonQuery();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }
}
