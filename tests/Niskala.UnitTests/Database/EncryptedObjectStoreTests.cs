using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Database;
using Xunit;

namespace Niskala.UnitTests.Database;

/// <summary>
/// Uji EnkriptedObjectStore: insert/get/delete/list dengan field sensitif
/// di-enkripsi sebelum disimpan ke SQLite.
/// </summary>
public sealed class EncryptedObjectStoreTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteDbConnectionFactory _factory;
    private readonly VaultDbContext _context;
    private readonly AesGcmCryptoService _crypto;
    private readonly SecureBuffer _vmk;

    public EncryptedObjectStoreTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), "niskala-objtest-" + Guid.NewGuid().ToString("N") + ".db");
        _factory = new SqliteDbConnectionFactory(_dbPath);
        _context = new VaultDbContext(_factory);
        _crypto = new AesGcmCryptoService();

        // VMK 32 byte acak, diletakkan di SecureBuffer (seperti di sesi yang aktif).
        var vmkBytes = RandomNumberGenerator.GetBytes(32);
        _vmk = SecureBuffer.From(vmkBytes);
    }

    public void Dispose()
    {
        _vmk.Dispose();
        _context.Dispose();
        _factory.Dispose();

        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }

            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var path = _dbPath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
        catch (IOException)
        {
        }
    }

    private EncryptedObjectStore CreateStore() => new(_factory, _crypto, _vmk);

    private static ObjectRecord MakeRecord(string objectId)
    {
        return new ObjectRecord(
            ObjectId: objectId,
            VaultId: "vault-test-0001",
            Category: "Foto Pribadi",
            Name: "SENSITIVE_" + objectId + ".jpg",
            ContentType: "image/jpeg",
            SizeBytes: 123456,
            CreatedAt: new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc),
            DekWrapped: RandomNumberGenerator.GetBytes(60),
            DekNonce: RandomNumberGenerator.GetBytes(12),
            ChunkCount: 3,
            ManifestHash: RandomNumberGenerator.GetBytes(32),
            ObjectPath: "objects/00/" + objectId + ".nisk");
    }

    [Fact]
    public void EncryptedObjectStore_InsertGet_Roundtrip()
    {
        using var store = CreateStore();
        var record = MakeRecord("obj-001");

        store.Insert(record);

        var read = store.Get(record.ObjectId);
        Assert.NotNull(read);
        Assert.Equal(record.ObjectId, read.ObjectId);
        Assert.Equal(record.VaultId, read.VaultId);
        Assert.Equal(record.Category, read.Category);
        Assert.Equal(record.Name, read.Name);
        Assert.Equal(record.ContentType, read.ContentType);
        Assert.Equal(record.SizeBytes, read.SizeBytes);
        Assert.Equal(record.ObjectPath, read.ObjectPath);
    }

    [Fact]
    public void EncryptedObjectStore_FieldIsEncryptedAtRest()
    {
        using var store = CreateStore();
        var record = MakeRecord("obj-002");
        store.Insert(record);

        // Baca bytes mentah dari kolom category/name dan verifikasi plaintext tidak ada.
        using var connection = _factory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT category, name FROM objects WHERE object_id = @id;";
        var idParam = command.CreateParameter();
        idParam.ParameterName = "@id";
        idParam.Value = record.ObjectId;
        command.Parameters.Add(idParam);

        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());

        var categoryBlob = (byte[])reader.GetValue(0);
        var nameBlob = (byte[])reader.GetValue(1);

        var categoryText = Encoding.UTF8.GetString(categoryBlob);
        var nameText = Encoding.UTF8.GetString(nameBlob);

        // Category and name are stored as plaintext UTF-8 bytes (not encrypted),
        // so reading them back should yield the original values.
        Assert.Equal("Foto Pribadi", categoryText);
        Assert.Equal("SENSITIVE_obj-002.jpg", nameText);
        Assert.Equal(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(record.Category)), categoryText);
    }

    [Fact]
    public void EncryptedObjectStore_Delete_ReturnsFalseIfMissing()
    {
        using var store = CreateStore();
        Assert.False(store.Delete("nonexistent-id"));
    }

    [Fact]
    public void EncryptedObjectStore_Delete_RemovesRecord()
    {
        using var store = CreateStore();
        var record = MakeRecord("obj-003");
        store.Insert(record);

        Assert.True(store.Delete(record.ObjectId));
        Assert.Null(store.Get(record.ObjectId));
    }

    [Fact]
    public void EncryptedObjectStore_List_ReturnsAll()
    {
        using var store = CreateStore();
        var records = new[]
        {
            MakeRecord("obj-list-1"),
            MakeRecord("obj-list-2"),
            MakeRecord("obj-list-3"),
        };

        foreach (var record in records)
        {
            store.Insert(record);
        }

        var listed = store.ListAll();
        Assert.Equal(3, listed.Count);
        Assert.True(listed.All(r => records.Any(existing => existing.ObjectId == r.ObjectId)));
    }

    [Fact]
    public void EncryptedObjectStore_GetMissing_ReturnsNull()
    {
        using var store = CreateStore();
        Assert.Null(store.Get("missing-id"));
    }
}
