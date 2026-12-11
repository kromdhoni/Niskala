using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Niskala.Security.ChunkedStorage;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;

namespace Niskala.UnitTests.ObjectStorage;

/// <summary>
/// Uji ObjectCryptoService (enkripsi/dekripsi chunked) dan
/// ObjectStorageService (simpan/baca objek terenkripsi ke berkas).
/// </summary>
public sealed class ObjectStorageTests : IDisposable
{
    private readonly string _root;
    private readonly SqliteDbConnectionFactory _dbFactory;
    private readonly VaultDbContext _dbContext;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly AesGcmCryptoService _crypto;
    private readonly SecureBuffer _vmk;
    private readonly VaultKeyManager _keyManager;
    private readonly ObjectStorageService _storage;

    public ObjectStorageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-objtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        var dbPath = Path.Combine(_root, "database", "vault.db");
        _dbFactory = new SqliteDbConnectionFactory(dbPath);
        _dbContext = new VaultDbContext(_dbFactory);
        _metadataStore = new EncryptedObjectStore(_dbFactory, new AesGcmCryptoService(), CreateVmK());
        _vmk = CreateVmK();
        _crypto = new AesGcmCryptoService();
        _keyManager = new VaultKeyManager(new Argon2KeyDerivation(), _crypto);

        var objectsRoot = Path.Combine(_root, "objects");
        _storage = new ObjectStorageService(objectsRoot, _metadataStore, _keyManager, _vmk, _dbFactory, _crypto);
    }

    public void Dispose()
    {
        _storage.Dispose();
        _vmk.Dispose();
        _dbContext.Dispose();
        _dbFactory.Dispose();

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static SecureBuffer CreateVmK()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return SecureBuffer.From(bytes);
    }

    [Fact]
    public void Crypto_EncryptDecrypt_Roundtrip()
    {
        var plaintext = RandomNumberGenerator.GetBytes(10 * 1024 * 1024); // 10 MB
        using var ms = new MemoryStream(plaintext);
        var dek = RandomNumberGenerator.GetBytes(32);

        using var output = new MemoryStream();
        var result = ObjectCryptoService.Encrypt(ms, output, dek, Guid.NewGuid(), Guid.NewGuid());

        Assert.True(result.EncryptedLength > plaintext.Length);

        // Buka kembali dan verifikasi
        output.Position = 0;
        using var decrypted = ObjectCryptoService.OpenRead(output, dek, result.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        while (totalRead < readBack.Length)
        {
            var n = decrypted.Read(readBack, totalRead, readBack.Length - totalRead);
            if (n == 0)
            {
                break;
            }
            totalRead += n;
        }

        Assert.Equal(plaintext, readBack);
    }

    [Fact]
    public void Crypto_AfterLock_ReadThrows()
    {
        var plaintext = RandomNumberGenerator.GetBytes(1024);
        using var ms = new MemoryStream(plaintext);
        var dek = RandomNumberGenerator.GetBytes(32);
        var objectId = Guid.NewGuid();

        using var output = new MemoryStream();
        ObjectCryptoService.Encrypt(ms, output, dek, Guid.NewGuid(), objectId);
        output.Position = 0;

        using var stream = (DecryptedObjectStream)ObjectCryptoService.OpenRead(output, dek, objectId);
        stream.Lock();

        Assert.Throws<ObjectDisposedException>(() => stream.Read(new byte[10], 0, 10));
        Assert.Throws<ObjectDisposedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.True(stream.IsLocked);
    }

    [Fact]
    public void Storage_StoreAndOpenObject_Roundtrip()
    {
        var plaintext = RandomNumberGenerator.GetBytes(5 * 1024 * 1024); // 5 MB
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms,
            "Foto Pribadi",
            "foto_sensitif.jpg",
            "image/jpeg",
            plaintext.Length,
            Guid.NewGuid());

        Assert.NotNull(record);
        Assert.Equal("Foto Pribadi", record.Category);
        Assert.Equal("foto_sensitif.jpg", record.Name);
        Assert.Equal("image/jpeg", record.ContentType);
        Assert.Equal(plaintext.Length, record.SizeBytes);

        // Buka kembali dan verifikasi isi
        using var stream = _storage.OpenObject(record.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        while (totalRead < readBack.Length)
        {
            var n = stream.Read(readBack, totalRead, readBack.Length - totalRead);
            if (n == 0)
            {
                break;
            }
            totalRead += n;
        }

        Assert.Equal(plaintext, readBack);
    }

    [Fact]
    public void Storage_DeleteObject_RemovesRecordAndFile()
    {
        var plaintext = RandomNumberGenerator.GetBytes(1024);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Kat", "file.txt", "text/plain", plaintext.Length, Guid.NewGuid());

        Assert.True(_storage.DeleteObject(record.ObjectId));
        Assert.Null(_metadataStore.Get(record.ObjectId));
        Assert.False(File.Exists(record.ObjectPath));
    }

    [Fact]
    public void Storage_DeleteMissing_ReturnsFalse()
    {
        Assert.False(_storage.DeleteObject("nonexistent-id"));
    }

    [Fact]
    public void Storage_SoftDelete_MovesBetweenActiveAndTrash()
    {
        var plaintext = RandomNumberGenerator.GetBytes(64);
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms, "Kat", "soft.txt", "text/plain", plaintext.Length, Guid.NewGuid());

        // Sebelum dihapus: aktif, bukan trash.
        Assert.Contains(_storage.ListObjects(), r => r.ObjectId == record.ObjectId);
        Assert.DoesNotContain(_storage.ListTrashedObjects(), r => r.ObjectId == record.ObjectId);

        // Soft delete: pindah ke trash, berkas tetap utuh.
        Assert.True(_storage.SoftDeleteObject(record.ObjectId));
        Assert.DoesNotContain(_storage.ListObjects(), r => r.ObjectId == record.ObjectId);
        Assert.Contains(_storage.ListTrashedObjects(), r => r.ObjectId == record.ObjectId);
        Assert.True(File.Exists(record.ObjectPath));

        // Restore: kembali aktif, trash kosong.
        Assert.True(_storage.RestoreObject(record.ObjectId));
        Assert.Contains(_storage.ListObjects(), r => r.ObjectId == record.ObjectId);
        Assert.Empty(_storage.ListTrashedObjects());
    }

    [Fact]
    public void Storage_ListObjects_ReturnsAll()
    {
        var records = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var plaintext = RandomNumberGenerator.GetBytes(100);
            using var ms = new MemoryStream(plaintext);
            var record = _storage.StoreObject(
                ms, "Kat", $"file{i}.txt", "text/plain", plaintext.Length, Guid.NewGuid());
            records.Add(record.ObjectId);
        }

        var listed = _storage.ListObjects();
        Assert.Equal(3, listed.Count);
        foreach (var id in records)
        {
            Assert.Contains(listed, r => r.ObjectId == id);
        }
    }

    [Fact]
    public void Storage_OpenMissing_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => _storage.OpenObject("nonexistent-id"));
    }

    [Fact]
    public void Category_AddRenameDelete_Works()
    {
        using var store = _storage;

        Assert.True(store.AddCategory("k1", "Kategori Satu", "#2ECC9B"));
        Assert.True(store.AddCategory("k2", "Kategori Dua", "#10B981"));
        Assert.False(store.AddCategory("k1", "Duplikat", "#000000")); // duplikat id

        var categories = store.GetManagedCategories();
        Assert.Equal(2, categories.Count(c => !c.IsSystem)); // default 5 + 2 baru = 7, non-sistem 2

        Assert.True(store.RenameCategory("k1", "Kategori Satu Baru"));
        var renamed = store.GetManagedCategories().First(c => c.Id == "k1");
        Assert.Equal("Kategori Satu Baru", renamed.Name);

        Assert.True(store.DeleteCategory("k2"));
        Assert.True(store.DeleteCategory("k1"));
        Assert.False(store.DeleteCategory("k1")); // sudah tidak ada
    }

    [Fact]
    public void Category_UpdateObjectCategory_UpdatesRecord()
    {
        using var store = _storage;
        var plaintext = RandomNumberGenerator.GetBytes(128);
        using var ms = new MemoryStream(plaintext);
        var record = store.StoreObject(ms, "Lama", "kat.jpg", "image/jpeg", plaintext.Length, Guid.NewGuid());

        Assert.True(store.UpdateObjectCategory(record.ObjectId, "Baru"));

        var updated = _metadataStore.Get(record.ObjectId);
        Assert.NotNull(updated);
        Assert.Equal("Baru", updated.Category);
    }

    [Fact]
    public void Category_GetObjectCategories_ReturnsDistinct()
    {
        using var store = _storage;
        var plaintext = RandomNumberGenerator.GetBytes(64);
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            using var ms = new MemoryStream(plaintext);
            store.StoreObject(ms, "Kategori X", name, "text/plain", plaintext.Length, Guid.NewGuid());
        }

        var categories = store.GetObjectCategories();
        Assert.Single(categories);
        Assert.Equal("Kategori X", categories.Single());
    }

    [Fact]
    public void VerifyIntegrity_ValidObject_ReturnsTrue()
    {
        var plaintext = RandomNumberGenerator.GetBytes(2048);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Kat", "integrity.pdf", "application/pdf", plaintext.Length, Guid.NewGuid());

        Assert.True(_storage.VerifyObjectIntegrity(record.ObjectId));
    }

    [Fact]
    public void VerifyIntegrity_TamperedByte_ReturnsFalse()
    {
        var plaintext = RandomNumberGenerator.GetBytes(2048);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Kat", "integrity2.pdf", "application/pdf", plaintext.Length, Guid.NewGuid());

        // Ubah 1 byte ciphertext di tengah file.
        var bytes = File.ReadAllBytes(record.ObjectPath);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(record.ObjectPath, bytes);

        Assert.False(_storage.VerifyObjectIntegrity(record.ObjectId));
    }

    [Fact]
    public void VerifyIntegrity_TruncatedFile_ReturnsFalse()
    {
        var plaintext = RandomNumberGenerator.GetBytes(2048);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Kat", "integrity3.pdf", "application/pdf", plaintext.Length, Guid.NewGuid());

        // Potong file menjadi separuh.
        var bytes = File.ReadAllBytes(record.ObjectPath);
        File.WriteAllBytes(record.ObjectPath, bytes[..(bytes.Length / 2)]);

        Assert.False(_storage.VerifyObjectIntegrity(record.ObjectId));
    }

    [Fact]
    public void GetObjectMetadata_ReturnsRecord()
    {
        var plaintext = RandomNumberGenerator.GetBytes(100);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Kat", "meta.pdf", "application/pdf", plaintext.Length, Guid.NewGuid());

        var listed = _storage.ListObjects();
        var found = listed.FirstOrDefault(r => r.ObjectId == record.ObjectId);
        Assert.NotNull(found);
        Assert.Equal("Kat", found.Category);
        Assert.Equal("meta.pdf", found.Name);
        Assert.Equal("application/pdf", found.ContentType);
        Assert.Equal(plaintext.Length, found.SizeBytes);
    }

    [Fact]
    public void Import_Atomic_Success()
    {
        var plaintext = RandomNumberGenerator.GetBytes(2048);
        using var ms = new MemoryStream(plaintext);

        var record = _storage.StoreObject(
            ms, "Dokumen", "rahasia.pdf", "application/pdf", plaintext.Length, Guid.NewGuid());

        // File ada di disk dan record ada di DB.
        Assert.True(File.Exists(record.ObjectPath));
        var dbRecord = _metadataStore.Get(record.ObjectId);
        Assert.NotNull(dbRecord);
        Assert.Equal(record.ObjectId, dbRecord.ObjectId);

        // Buka kembali dan verifikasi isi.
        using var stream = _storage.OpenObject(record.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        while (totalRead < readBack.Length)
        {
            var n = stream.Read(readBack, totalRead, readBack.Length - totalRead);
            if (n == 0)
            {
                break;
            }
            totalRead += n;
        }
        Assert.Equal(plaintext, readBack);
    }

    [Fact]
    public void RecoverOrphans_CleansTempFiles()
    {
        var tempFile = Path.Combine(_root, "objects", "xx", "orphan.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(tempFile)!);
        File.WriteAllBytes(tempFile, RandomNumberGenerator.GetBytes(16));

        _storage.RecoverOrphans();

        Assert.False(File.Exists(tempFile));
    }

    [Fact]
    public void RecoverOrphans_CleansOrphanedFile()
    {
        var orphanPath = Path.Combine(_root, "objects", "yy", "orphan.nisk");
        Directory.CreateDirectory(Path.GetDirectoryName(orphanPath)!);
        File.WriteAllBytes(orphanPath, RandomNumberGenerator.GetBytes(16));

        _storage.RecoverOrphans();

        Assert.False(File.Exists(orphanPath));
    }

    [Fact]
    public void RecoverOrphans_CleansOrphanedDbRecord()
    {
        // Simpan record ke DB tanpa berkas objek.
        var record = new ObjectRecord(
            ObjectId: Guid.NewGuid().ToString("N"),
            VaultId: Guid.NewGuid().ToString("N"),
            Category: "Kat",
            Name: "missing.pdf",
            ContentType: "application/pdf",
            SizeBytes: 100,
            CreatedAt: DateTime.UtcNow,
            DekWrapped: RandomNumberGenerator.GetBytes(60),
            DekNonce: RandomNumberGenerator.GetBytes(12),
            ChunkCount: 1,
            ManifestHash: RandomNumberGenerator.GetBytes(32),
            ObjectPath: Path.Combine(_root, "objects", "zz", "missing.nisk"));

        _metadataStore.Insert(record);

        _storage.RecoverOrphans();

        Assert.Null(_metadataStore.Get(record.ObjectId));
    }
}
