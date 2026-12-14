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
        EnsureColumn(connection, Schema.TableName, "is_deleted", Schema.AddIsDeletedColumn);
        EnsureColumn(connection, Schema.TableName, "folder", Schema.AddFolderColumn);
        EnsureColumn(connection, Schema.TableName, "is_hidden", Schema.AddIsHiddenColumn);
        ExecuteNonQuery(connection, Schema.CreateIndexes);
        ExecuteNonQuery(connection, Schema.CreateCategoryTable);
        ExecuteNonQuery(connection, Schema.InsertDefaultCategories,
            ("$now", DateTime.UtcNow.ToString("o")));
        ExecuteNonQuery(connection, Schema.CreateFolderTable);
        ExecuteNonQuery(connection, Schema.CreateFolderIndex);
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
    /// Tambah kolom yang belum ada pada basis data lama (CREATE TABLE IF NOT
    /// EXISTS tidak mengubah tabel yang sudah ada). Dipakai untuk migrasi
    /// kolom Secure Trash, folder media, dan sembunyikan media.
    /// </summary>
    private static void EnsureColumn(DbConnection connection, string table, string column, string migrationSql)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table});";

        var hasColumn = false;
        using (var reader = check.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    hasColumn = true;
                    break;
                }
            }
        }

        if (!hasColumn)
        {
            ExecuteNonQuery(connection, migrationSql);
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
