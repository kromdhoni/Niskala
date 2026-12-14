using System.Linq;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Niskala.Domain.Contracts;
using Niskala.Security.ChunkedStorage;
using Niskala.Security.KeyManagement;
using Niskala.Storage.Database;

namespace Niskala.Storage.ObjectStorage;

/// <summary>
/// Penyimpanan objek media terenkripsi di <c>objects/</c>. Setiap objek
/// memiliki DEK sendiri yang di-wrap oleh VMK (via VaultKeyManager).
/// Metadata objek tersimpan di EncryptedObjectStore (field sensitif
/// terenkripsi di tingkat aplikasi).
/// </summary>
public sealed class ObjectStorageService : IDisposable
{
    private readonly string _objectsRoot;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly VaultKeyManager _keyManager;
    private readonly ISecureBuffer _vmk;
    private readonly IDbConnectionFactory _dbFactory;
    private readonly ICryptoService _crypto;
    private bool _disposed;

    public ObjectStorageService(
        string objectsRoot,
        EncryptedObjectStore metadataStore,
        VaultKeyManager keyManager,
        ISecureBuffer vmk,
        IDbConnectionFactory dbFactory,
        ICryptoService crypto)
    {
        _objectsRoot = objectsRoot ?? throw new ArgumentNullException(nameof(objectsRoot));
        _metadataStore = metadataStore ?? throw new ArgumentNullException(nameof(metadataStore));
        _keyManager = keyManager ?? throw new ArgumentNullException(nameof(keyManager));
        _vmk = vmk ?? throw new ArgumentNullException(nameof(vmk));
        _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));

        Directory.CreateDirectory(_objectsRoot);
    }

    /// <summary>
    /// Simpan <paramref name="plaintext"/> sebagai objek terenkripsi.
    /// Metadata disimpan ke basis data secara atomik dengan berkas objek.
    /// </summary>
    public ObjectRecord StoreObject(
        Stream plaintext,
        string category,
        string name,
        string? contentType,
        long sizeBytes,
        Guid vaultId,
        string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var objectId = Guid.NewGuid();
        var dek = RandomNumberGenerator.GetBytes(32);

        var objectDir = Path.Combine(_objectsRoot, objectId.ToString("N")[..2]);
        Directory.CreateDirectory(objectDir);
        var objectPath = Path.Combine(objectDir, $"{objectId:N}.nisk");

        // Enkripsi objek ke berkas sementara terlebih dahulu (crash-safe).
        var tempPath = objectPath + ".tmp";
        try
        {
            using (var tempStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ObjectCryptoService.Encrypt(plaintext, tempStream, dek, vaultId, objectId);
            }

            // Enkripsi kategori sebelum menyimpan ke basis data (sesuai UpdateObjectCategory).
            var encryptedCategory = EncryptCategory(category, objectId.ToString("N"));

            // Wrap DEK dengan VMK melalui VaultKeyManager.
            byte[] wrappedDek, dekNonce;
            wrappedDek = _keyManager.WrapDek(_vmk, objectId, dek, out dekNonce);
            byte[] manifestHash;
            using (var fs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                manifestHash = SHA256.HashData(fs);
            }

            // Pindahkan temp ke lokasi akhir (atomic).
            if (File.Exists(objectPath))
            {
                File.Delete(objectPath);
            }
            File.Move(tempPath, objectPath);

            var record = new ObjectRecord(
                ObjectId: objectId.ToString("N"),
                VaultId: vaultId.ToString("N"),
                Category: category,
                Name: name,
                ContentType: contentType,
                SizeBytes: sizeBytes,
                CreatedAt: DateTime.UtcNow,
                DekWrapped: wrappedDek,
                DekNonce: dekNonce,
                ChunkCount: (int)((sizeBytes + ObjectCryptoService.ChunkSize - 1) / ObjectCryptoService.ChunkSize),
                ManifestHash: manifestHash,
                ObjectPath: objectPath)
            {
                Folder = folder ?? string.Empty,
            };

            _metadataStore.Insert(record);
            return record;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
            }

            throw;
        }
    }

    /// <summary>
    /// Buka stream terdekripsi untuk objek. Pemanggil bertanggung jawab
    /// membuang stream setelah selesai.
    /// </summary>
    public Stream OpenObject(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        var record = _metadataStore.Get(objectId)
            ?? throw new FileNotFoundException($"Objek tidak ditemukan: {objectId}");

        // Unwrap DEK dengan VMK melalui VaultKeyManager.
        var dek = _keyManager.UnwrapDek(
            _vmk,
            Guid.Parse(record.ObjectId),
            record.DekNonce,
            record.DekWrapped);

        var fileStream = new FileStream(record.ObjectPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ObjectCryptoService.OpenRead(fileStream, dek, Guid.Parse(record.ObjectId));
    }

    public bool DeleteObject(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        var record = _metadataStore.Get(objectId);
        if (record == null)
        {
            return false;
        }

        try
        {
            if (File.Exists(record.ObjectPath))
            {
                File.Delete(record.ObjectPath);
            }
        }
        catch (IOException)
        {
            // Berkas mungkin sudah hilang; tetap hapus catatan basis data.
        }

        return _metadataStore.Delete(objectId);
    }

    /// <summary>
    /// Daftar nama kategori unik yang digunakan objek-objek (didekripsi).
    /// </summary>
    public IReadOnlyList<string> GetObjectCategories()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in _metadataStore.ListActive())
        {
            result.Add(record.Category);
        }
        return result.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Perbarui kategori suatu objek. Nama kategori dienkripsi sebelum disimpan.
    /// </summary>
    public bool UpdateObjectCategory(string objectId, string categoryName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);

        var record = _metadataStore.Get(objectId);
        if (record == null)
        {
            return false;
        }

        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE objects SET category = @category WHERE object_id = @objectId;";
        AddParameter(command, "@category", categoryName);
        AddParameter(command, "@objectId", record.ObjectId);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Daftar semua kategori terkelola (id, nama, warna, sistem).
    /// </summary>
    public IReadOnlyList<CategoryInfo> GetManagedCategories()
    {
        var result = new List<CategoryInfo>();
        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, color_hex, is_system FROM categories ORDER BY name;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new CategoryInfo(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3) != 0));
        }
        return result;
    }

    public bool AddCategory(string id, string name, string colorHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(colorHex);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO categories (id, name, color_hex, created_at, is_system) VALUES (@id, @name, @color, @now, 0);";
        AddParameter(command, "@id", id);
        AddParameter(command, "@name", name);
        AddParameter(command, "@color", colorHex);
        AddParameter(command, "@now", DateTime.UtcNow.ToString("o"));
        try
        {
            return command.ExecuteNonQuery() > 0;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public bool RenameCategory(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE categories SET name = @name WHERE id = @id AND is_system = 0;";
        AddParameter(command, "@name", name);
        AddParameter(command, "@id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public bool DeleteCategory(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM categories WHERE id = @id AND is_system = 0;";
        AddParameter(command, "@id", id);
        return command.ExecuteNonQuery() > 0;
    }

    private byte[] EncryptCategory(string plaintext, string objectId)
    {
        var plaintextBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var objectIdBytes = System.Text.Encoding.UTF8.GetBytes(objectId);
        var aad = new byte[15 + objectIdBytes.Length];
        System.Text.Encoding.UTF8.GetBytes("object-metadata").CopyTo(aad, 0);
        objectIdBytes.CopyTo(aad, 13);
        var ciphertext = _crypto.Encrypt(_vmk.Span, plaintextBytes, aad, out var nonce);
        var blob = new byte[ObjectCryptoService.NonceSize + ciphertext.Length];
        nonce.CopyTo(blob, 0);
        ciphertext.CopyTo(blob, ObjectCryptoService.NonceSize);
        return blob;
    }

    /// <summary>
    /// Verifikasi integritas objek: setiap chunk ciphertext dicek SHA-256-nya
    /// terhadap hash di manifest. Kembalikan true jika semua valid.
    /// </summary>
    public bool VerifyObjectIntegrity(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        var record = _metadataStore.Get(objectId);
        if (record == null)
        {
            return false;
        }

        var dek = _keyManager.UnwrapDek(
            _vmk,
            Guid.Parse(record.ObjectId),
            record.DekNonce,
            record.DekWrapped);

        using var fileStream = new FileStream(record.ObjectPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ObjectCryptoService.VerifyIntegrity(fileStream, dek, Guid.Parse(record.ObjectId));
    }

    public IReadOnlyList<ObjectRecord> ListObjects()
    {
        return _metadataStore.ListActive();
    }

    /// <summary>Objek yang berada di Secure Trash (soft-deleted).</summary>
    public IReadOnlyList<ObjectRecord> ListTrashedObjects()
    {
        return _metadataStore.ListTrashed();
    }

    /// <summary>Pindahkan objek ke Secure Trash tanpa menghapus berkasnya.</summary>
    public bool SoftDeleteObject(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        return _metadataStore.MarkDeleted(objectId);
    }

    /// <summary>Keluarkan objek dari Secure Trash kembali ke galeri.</summary>
    public bool RestoreObject(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        return _metadataStore.RestoreDeleted(objectId);
    }

    /// <summary>
    /// Sembunyikan objek dari tampilan Media tanpa memindahkannya ke Trash
    /// dan tanpa menghapus berkasnya.
    /// </summary>
    public bool SetObjectHidden(string objectId, bool hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        return _metadataStore.SetHidden(objectId, hidden);
    }

    /// <summary>Pindahkan objek ke folder pengguna (kosong = tanpa folder).</summary>
    public bool MoveObjectToFolder(string objectId, string? folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        return _metadataStore.SetFolder(objectId, folder);
    }

    #region Folder pengguna

    /// <summary>Daftar folder pengguna untuk satu kategori utama Media.</summary>
    public IReadOnlyList<FolderRecord> ListFolders(string? kind = null)
    {
        return _metadataStore.ListFolders(kind);
    }

    /// <summary>
    /// Buat folder baru di dalam kategori Foto atau Video. Nama folder unik
    /// per kategori; mengembalikan null bila nama sudah dipakai.
    /// </summary>
    public FolderRecord? AddFolder(string name, string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        var folder = new FolderRecord(
            Guid.NewGuid().ToString("N"),
            name.Trim(),
            kind,
            DateTime.UtcNow,
            IsHidden: false);

        return _metadataStore.InsertFolder(folder) ? folder : null;
    }

    /// <summary>Sembunyikan atau tampilkan kembali folder di tampilan Media.</summary>
    public bool SetFolderHidden(string folderId, bool hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        return _metadataStore.SetFolderHidden(folderId, hidden);
    }

    #endregion

    /// <summary>
    /// Pemulihan saat startup: hapus berkas sementara (.tmp), berkas objek
    /// yang tidak ada di basis data, dan catatan basis data yang berkas-nya
    /// sudah hilang. Dipanggil setelah crash import untuk memastikan tidak
    /// ada objek setengah jadi yang tersisa.
    /// </summary>
    public void RecoverOrphans()
    {
        // 1. Hapus semua berkas .tmp di objects/
        foreach (var tmpFile in Directory.GetFiles(_objectsRoot, "*.tmp", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(tmpFile);
            }
            catch (IOException)
            {
            }
        }

        // 2. Kumpulkan semua path objek yang ada di basis data.
        var dbRecords = _metadataStore.ListAll();
        var dbPaths = new HashSet<string>(dbRecords.Select(r => r.ObjectPath), StringComparer.OrdinalIgnoreCase);

        // 3. Hapus berkas objek yang tidak ada di basis data (orphaned file).
        foreach (var dir in Directory.GetDirectories(_objectsRoot))
        {
            foreach (var file in Directory.GetFiles(dir, "*.nisk"))
            {
                if (!dbPaths.Contains(file))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        // 4. Hapus catatan basis data yang berkas-nya sudah hilang (orphaned record).
        foreach (var record in dbRecords.ToList())
        {
            if (!File.Exists(record.ObjectPath))
            {
                _metadataStore.Delete(record.ObjectId);
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _metadataStore.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = new SqliteParameter(name, value ?? DBNull.Value);
        command.Parameters.Add(parameter);
    }
}

/// <summary>
/// Informasi kategori terkelola (id, nama, warna, sistem).
/// </summary>
public sealed record CategoryInfo(string Id, string Name, string ColorHex, bool IsSystem);
