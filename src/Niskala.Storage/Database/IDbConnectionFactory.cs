using System.Data.Common;

namespace Niskala.Storage.Database;

/// <summary>
/// Pembuat koneksi basis data. Diekspor sebagai interface agar dapat di-stub
/// dalam tes tanpa membuka berkas SQLite asli.
/// </summary>
public interface IDbConnectionFactory : IDisposable
{
    /// <summary>Path berkas database SQLite.</summary>
    string DatabasePath { get; }

    /// <summary>Buat koneksi baru (belum dibuka).</summary>
    DbConnection CreateConnection();
}
