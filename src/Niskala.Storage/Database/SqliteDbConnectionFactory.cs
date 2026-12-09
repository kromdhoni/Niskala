using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Niskala.Storage.Database;

/// <summary>
/// Implementasi <see cref="IDbConnectionFactory"/> menggunakan
/// Microsoft.Data.Sqlite. Setiap panggilan <see cref="CreateConnection"/>
/// menghasilkan <see cref="SqliteConnection"/> baru yang belum dibuka.
/// </summary>
public sealed class SqliteDbConnectionFactory : IDbConnectionFactory
{
    private readonly string _databasePath;

    public SqliteDbConnectionFactory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path tidak boleh kosong.", nameof(databasePath));
        }

        DatabasePath = databasePath;
    }

    public string DatabasePath { get; }

    public DbConnection CreateConnection() => new SqliteConnection($"Data Source={DatabasePath}");

    public void Dispose()
    {
        // Tidak ada sumber daya terkelola untuk dibuang saat ini.
        GC.SuppressFinalize(this);
    }
}
