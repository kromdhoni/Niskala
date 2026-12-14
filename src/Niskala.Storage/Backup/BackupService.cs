using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Storage.Database;

namespace Niskala.Storage.Backup;

/// <summary>
/// Cadangkan dan pulihkan seluruh data vault dalam satu berkas terenkripsi.
/// Cadangan memuat vault.header, semua objek terenkripsi di objects/,
/// basis data metadata (database/vault.db) dan log audit — jadi pemulihan
/// mengembalikan koleksi media beserta nama, kategori, folder, dan riwayatnya.
/// Seluruh berkas cadangan dienkripsi AES-256-GCM dengan kunci turunan
/// password cadangan, sehingga aman disimpan di media mana pun.
/// </summary>
public sealed class BackupService : IDisposable
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>Penanda format cadangan v2 (memuat basis data metadata).</summary>
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("NSKB2\r\n");

    private readonly string _vaultRoot;
    private readonly AesGcmCryptoService _crypto;
    private bool _disposed;

    public BackupService(string vaultRoot, AesGcmCryptoService crypto)
    {
        _vaultRoot = vaultRoot ?? throw new ArgumentNullException(nameof(vaultRoot));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    /// <summary>
    /// Buat cadangan enkripsi dari vault ke <paramref name="backupPath"/>.
    /// Format: [magic][entryCount(4)] [per entri: nameLength(4)][name][length(8)][bytes]]
    ///   seluruhnya dienkripsi AES-256-GCM dengan kunci derivasi dari password.
    /// </summary>
    public void CreateBackup(string backupPath, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        if (!File.Exists(headerPath))
        {
            throw new FileNotFoundException("Vault belum dibuat: berkas vault.header tidak ditemukan.", headerPath);
        }

        var entries = new List<BackupEntry>();
        CollectVaultFiles(entries);
        CollectDataFiles(entries);

        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(entries.Count);

            foreach (var entry in entries)
            {
                var nameBytes = Encoding.UTF8.GetBytes(entry.Name);
                writer.Write(nameBytes.Length);
                writer.Write(nameBytes);
                writer.Write((long)entry.Bytes.Length);
                writer.Write(entry.Bytes);
            }
        }

        var backupPayload = ms.ToArray();

        // Enkripsi seluruh payload dengan kunci dari password
        var salt = RandomNumberGenerator.GetBytes(32);
        var argon = new Argon2KeyDerivation();
        var backupKey = argon.DeriveKey(password, salt, 65536, 3, 2);

        using var aes = new AesGcm(backupKey, TagSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[backupPayload.Length];
        var tag = new byte[TagSize];
        aes.Encrypt(nonce, backupPayload, ciphertext, tag);

        // Format output: [salt(32)][nonce(12)][tag(16)][ciphertext]
        var backupDir = Path.GetDirectoryName(backupPath);
        if (!string.IsNullOrEmpty(backupDir))
        {
            Directory.CreateDirectory(backupDir);
        }

        using var outStream = new FileStream(backupPath, FileMode.Create, FileAccess.Write, FileShare.None);
        outStream.Write(salt, 0, salt.Length);
        outStream.Write(nonce, 0, nonce.Length);
        outStream.Write(tag, 0, tag.Length);
        outStream.Write(ciphertext, 0, ciphertext.Length);
        outStream.Flush();
    }

    /// <summary>
    /// Pulihkan vault dari file backup enkripsi. Berkas vault ditulis ke
    /// <paramref name="targetVaultRoot"/>; basis data dan log audit ditulis ke
    /// folder data induknya (satu tingkat di atas target).
    /// </summary>
    public void RestoreBackup(string backupPath, string password, string targetVaultRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetVaultRoot);

        var fileBytes = File.ReadAllBytes(backupPath);
        if (fileBytes.Length < NonceSize + TagSize + 4)
        {
            throw new InvalidDataException("File backup terlalu kecil atau rusak.");
        }

        var salt = fileBytes.AsSpan(0, 32).ToArray();
        var nonce = fileBytes.AsSpan(32, 12).ToArray();
        var tag = fileBytes.AsSpan(32 + 12, 16).ToArray();
        var ciphertext = fileBytes.AsSpan(32 + 12 + 16).ToArray();

        // Dekripsi
        var argon = new Argon2KeyDerivation();
        var backupKey = argon.DeriveKey(password, salt, 65536, 3, 2);

        using var aes = new AesGcm(backupKey, TagSize);
        var plaintext = new byte[ciphertext.Length];
        aes.Decrypt(nonce, ciphertext, tag, plaintext);

        Directory.CreateDirectory(targetVaultRoot);
        var dataRoot = ParentOf(targetVaultRoot);

        if (plaintext.AsSpan().StartsWith(Magic))
        {
            RestoreArchive(plaintext, targetVaultRoot, dataRoot);
            return;
        }

        // Format lama (v1): header vault + objek saja, tanpa basis data metadata.
        RestoreLegacyArchive(plaintext, targetVaultRoot);
    }

    private void RestoreArchive(byte[] plaintext, string targetVaultRoot, string dataRoot)
    {
        using var ms = new MemoryStream(plaintext);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        reader.ReadBytes(Magic.Length);
        var count = reader.ReadInt32();

        for (var i = 0; i < count; i++)
        {
            var nameLength = reader.ReadInt32();
            var name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
            var length = reader.ReadInt64();
            var bytes = reader.ReadBytes((int)length);

            var (baseDir, relativePath) = SplitEntryName(name, targetVaultRoot, dataRoot);
            var targetPath = Path.GetFullPath(Path.Combine(baseDir, relativePath));
            EnsureInside(baseDir, targetPath);

            // Basis data metadata dipulihkan lewat SQLite, bukan dengan menimpa
            // berkas: aplikasi bisa masih memegang koneksi ke vault.db. Menulis
            // byte mentah di bawah koneksi hidup akan gagal atau merusak WAL.
            if (IsDatabaseEntry(relativePath))
            {
                RestoreDatabase(targetPath, bytes);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllBytes(targetPath, bytes);
        }
    }

    private static bool IsDatabaseEntry(string relativePath)
        => string.Equals(
            relativePath.Replace('\\', '/'),
            "database/vault.db",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Salin isi basis data cadangan ke basis data tujuan melalui SQLite.
    /// Tabel yang tidak ada di cadangan dilewati; kolom yang tidak ada di
    /// tujuan maupun cadangan tidak dipaksakan.
    /// </summary>
    private static void RestoreDatabase(string targetDbPath, byte[] backupBytes)
    {
        var directory = Path.GetDirectoryName(targetDbPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = targetDbPath + ".restore-" + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(tempPath, backupBytes);

        try
        {
            using var connection = new SqliteConnection($"Data Source={targetDbPath}");
            connection.Open();

            using (var schema = connection.CreateCommand())
            {
                schema.CommandText = Schema.CreateTable
                                     + Schema.CreateCategoryTable
                                     + Schema.CreateFolderTable;
                schema.ExecuteNonQuery();
            }

            EnsureRestoreColumns(connection);

            using (var attach = connection.CreateCommand())
            {
                attach.CommandText = "ATTACH DATABASE @temp AS backup;";
                attach.Parameters.AddWithValue("@temp", tempPath);
                attach.ExecuteNonQuery();
            }

            try
            {
                CopyTable(connection, Schema.TableName);
                CopyTable(connection, Schema.CategoryTableName);
                CopyTable(connection, Schema.FolderTableName);
            }
            finally
            {
                using var detach = connection.CreateCommand();
                detach.CommandText = "DETACH DATABASE backup;";
                detach.ExecuteNonQuery();
            }
        }
        finally
        {
            DeleteIfExists(tempPath);
        }
    }

    /// <summary>Tambahkan kolom migrasi bila basis data tujuan dibuat versi lama.</summary>
    private static void EnsureRestoreColumns(SqliteConnection connection)
    {
        EnsureColumn(connection, Schema.TableName, "is_deleted", Schema.AddIsDeletedColumn);
        EnsureColumn(connection, Schema.TableName, "folder", Schema.AddFolderColumn);
        EnsureColumn(connection, Schema.TableName, "is_hidden", Schema.AddIsHiddenColumn);
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string migrationSql)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA main.table_info({table});";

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
            using var migrate = connection.CreateCommand();
            migrate.CommandText = migrationSql;
            migrate.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Ganti isi tabel tujuan dengan isi tabel cadangan, hanya untuk kolom
    /// yang ada di keduanya. Satu transaksi per tabel agar kegagalan tidak
    /// meninggalkan basis data separuh terpulihkan.
    /// </summary>
    private static void CopyTable(SqliteConnection connection, string table)
    {
        if (!TableExists(connection, "backup", table))
        {
            return;
        }

        var columns = ReadColumns(connection, "main", table)
            .Intersect(ReadColumns(connection, "backup", table), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (columns.Count == 0)
        {
            return;
        }

        var list = string.Join(", ", columns.Select(column => $"\"{column}\""));

        using var command = connection.CreateCommand();
        command.CommandText = $"""
            BEGIN;
            DELETE FROM main."{table}";
            INSERT INTO main."{table}" ({list}) SELECT {list} FROM backup."{table}";
            COMMIT;
            """;
        command.ExecuteNonQuery();
    }

    private static bool TableExists(SqliteConnection connection, string schema, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {schema}.sqlite_master WHERE type = 'table' AND name = @name;";
        command.Parameters.AddWithValue("@name", table);
        return Convert.ToInt64(command.ExecuteScalar()) > 0;
    }

    private static List<string> ReadColumns(SqliteConnection connection, string schema, string table)
    {
        var columns = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {schema}.table_info({table});";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static void RestoreLegacyArchive(byte[] plaintext, string targetVaultRoot)
    {
        using var ms = new MemoryStream(plaintext);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        // Header vault
        var headerLength = reader.ReadInt32();
        var headerBytes = reader.ReadBytes(headerLength);
        Directory.CreateDirectory(targetVaultRoot);
        File.WriteAllBytes(Path.Combine(targetVaultRoot, "vault.header"), headerBytes);

        // Objek
        var objectCount = reader.ReadInt32();
        for (var i = 0; i < objectCount; i++)
        {
            var objectIdLength = reader.ReadInt32();
            _ = Encoding.UTF8.GetString(reader.ReadBytes(objectIdLength));
            var relativePathLength = reader.ReadInt32();
            var relativePath = Encoding.UTF8.GetString(reader.ReadBytes(relativePathLength));
            var fileLength = reader.ReadInt64();
            var objectBytes = reader.ReadBytes((int)fileLength);

            var targetPath = Path.GetFullPath(Path.Combine(targetVaultRoot, relativePath));
            EnsureInside(targetVaultRoot, targetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllBytes(targetPath, objectBytes);
        }
    }

    private void CollectVaultFiles(List<BackupEntry> entries)
    {
        if (!Directory.Exists(_vaultRoot))
        {
            return;
        }

        foreach (var filePath in Directory.GetFiles(_vaultRoot, "*", SearchOption.AllDirectories))
        {
            // Berkas sementara enkripsi tidak ikut dicadangkan.
            if (filePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(_vaultRoot, filePath).Replace('\\', '/');
            entries.Add(new BackupEntry("vault/" + relative, File.ReadAllBytes(filePath)));
        }
    }

    private void CollectDataFiles(List<BackupEntry> entries)
    {
        var dataRoot = ResolveDataRoot();
        if (dataRoot is null)
        {
            return;
        }

        var dbPath = Path.Combine(dataRoot, "database", "vault.db");
        if (File.Exists(dbPath))
        {
            // Snapshot konsisten lewat SQLite (VACUUM INTO). Membaca berkas
            // mentah saat WAL aktif bisa menghasilkan basis data tanpa
            // perubahan terbaru; snapshot menutup celah itu.
            var snapshotPath = dbPath + ".backup-" + Guid.NewGuid().ToString("N");
            try
            {
                TrySnapshotDatabase(dbPath, snapshotPath);
                entries.Add(new BackupEntry("data/database/vault.db", ReadAllBytesShared(snapshotPath)));
            }
            catch (SqliteException)
            {
                entries.Add(new BackupEntry("data/database/vault.db", ReadAllBytesShared(dbPath)));
            }
            finally
            {
                DeleteIfExists(snapshotPath);
            }
        }

        AddIfPresent(entries, Path.Combine(dataRoot, "audit", "audit.log"), "data/audit/audit.log");

        // Semua berkas media terenkripsi ikut dicadangkan; tanpa ini pemulihan
        // hanya mengembalikan metadata tanpa isi media.
        CollectObjectFiles(entries, dataRoot);
    }

    private static void CollectObjectFiles(List<BackupEntry> entries, string dataRoot)
    {
        var objectsRoot = Path.Combine(dataRoot, "objects");
        if (!Directory.Exists(objectsRoot))
        {
            return;
        }

        foreach (var filePath in Directory.GetFiles(objectsRoot, "*", SearchOption.AllDirectories))
        {
            if (ShouldSkipFile(filePath))
            {
                continue;
            }

            var relative = Path.GetRelativePath(dataRoot, filePath).Replace('\\', '/');
            entries.Add(new BackupEntry("data/" + relative, ReadAllBytesShared(filePath)));
        }
    }

    private static bool ShouldSkipFile(string filePath)
        => filePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
           || filePath.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
           || filePath.EndsWith(".restored", StringComparison.OrdinalIgnoreCase)
           || filePath.Contains(".backup-", StringComparison.OrdinalIgnoreCase);

    private static void AddIfPresent(List<BackupEntry> entries, string path, string entryName)
    {
        if (File.Exists(path))
        {
            entries.Add(new BackupEntry(entryName, ReadAllBytesShared(path)));
        }
    }

    /// <summary>
    /// Baca berkas yang mungkin sedang dipegang SQLite. Koneksi SQLite membuka
    /// berkasnya dengan share baca/tulis, sehingga File.ReadAllBytes (share
    /// baca saja) gagal dengan IOException saat vault sedang terbuka.
    /// </summary>
    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>Buat salinan konsisten basis data ke <paramref name="snapshotPath"/>.</summary>
    private static void TrySnapshotDatabase(string dbPath, string snapshotPath)
    {
        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO @target;";
        command.Parameters.AddWithValue("@target", snapshotPath);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Cari folder data (induk vault) yang memuat database/vault.db atau audit.
    /// Pada aplikasi ini vault berada di &lt;dataRoot&gt;/vaults.
    /// </summary>
    private string? ResolveDataRoot()
    {
        var candidate = Path.GetFullPath(_vaultRoot);
        for (var level = 0; level < 3; level++)
        {
            var parent = ParentOf(candidate);
            if (parent == candidate)
            {
                break;
            }

            candidate = parent;
            if (Directory.Exists(Path.Combine(candidate, "database"))
                || Directory.Exists(Path.Combine(candidate, "audit")))
            {
                return candidate;
            }
        }

        return null;
    }

    private static (string BaseDir, string RelativePath) SplitEntryName(
        string entryName,
        string targetVaultRoot,
        string dataRoot)
    {
        var normalized = entryName.Replace('\\', '/');

        if (normalized.StartsWith("data/", StringComparison.Ordinal))
        {
            return (dataRoot, normalized["data/".Length..]);
        }

        if (normalized.StartsWith("vault/", StringComparison.Ordinal))
        {
            return (targetVaultRoot, normalized["vault/".Length..]);
        }

        // Nama lama tanpa prefiks: perlakukan sebagai berkas vault.
        return (targetVaultRoot, normalized);
    }

    private static void EnsureInside(string baseDir, string targetPath)
    {
        var root = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(targetPath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cadangan memuat path yang tidak valid.");
        }
    }

    private static string ParentOf(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        return Path.GetDirectoryName(full) ?? full;
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }

    private sealed record BackupEntry(string Name, byte[] Bytes);
}
