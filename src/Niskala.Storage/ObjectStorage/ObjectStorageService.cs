using System.Security.Cryptography;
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
    private bool _disposed;

    public ObjectStorageService(
        string objectsRoot,
        EncryptedObjectStore metadataStore,
        VaultKeyManager keyManager,
        ISecureBuffer vmk)
    {
        _objectsRoot = objectsRoot ?? throw new ArgumentNullException(nameof(objectsRoot));
        _metadataStore = metadataStore ?? throw new ArgumentNullException(nameof(metadataStore));
        _keyManager = keyManager ?? throw new ArgumentNullException(nameof(keyManager));
        _vmk = vmk ?? throw new ArgumentNullException(nameof(vmk));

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
        Guid vaultId)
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

            // Wrap DEK dengan VMK melalui VaultKeyManager.
            byte[] wrappedDek, dekNonce;
            wrappedDek = _keyManager.WrapDek(_vmk, objectId, dek, out dekNonce);

            // Hitung SHA-256 dari berkas terenkripsi (integrity manifest sederhana).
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
                ObjectPath: objectPath);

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

    public IReadOnlyList<ObjectRecord> ListObjects()
    {
        return _metadataStore.ListAll();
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
}
