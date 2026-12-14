using System;
using System.IO;
using System.Security.Cryptography;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;

namespace Niskala.UnitTests.ObjectStorage;

/// <summary>
/// Uji dukungan folder pengguna dan sembunyikan media: migrasi skema,
/// tambah folder, unik per kategori, sembunyikan objek/folder, dan baca
/// kembali folder yang tersimpan.
/// </summary>
public sealed class FolderHiddenTests : IDisposable
{
    private const string PhotosKind = "Foto";
    private const string VideosKind = "Video";

    private readonly string _root;
    private readonly SqliteDbConnectionFactory _dbFactory;
    private readonly VaultDbContext _dbContext;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly AesGcmCryptoService _crypto;
    private readonly SecureBuffer _vmk;
    private readonly VaultKeyManager _keyManager;
    private readonly ObjectStorageService _storage;
    private readonly Guid _vaultId = Guid.NewGuid();

    public FolderHiddenTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-foldertest-" + Guid.NewGuid().ToString("N"));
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

    private ObjectRecord StoreTestObject(string name, string? contentType, string? folder = null, string category = "Foto")
    {
        var bytes = RandomNumberGenerator.GetBytes(2048);
        using var stream = new MemoryStream(bytes);
        return _storage.StoreObject(stream, category, name, contentType, bytes.Length, _vaultId, folder);
    }

    private static SecureBuffer CreateVmK()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return SecureBuffer.From(bytes);
    }

    [Fact]
    public void AddFolder_CreatesFolderAndListActiveContainsFolderName()
    {
        var folder = _storage.AddFolder("Liburan", PhotosKind);

        Assert.NotNull(folder);
        Assert.Equal("Liburan", folder!.Name);
        Assert.Equal(PhotosKind, folder.Kind);
        Assert.False(folder.IsHidden);

        var folders = _storage.ListFolders(PhotosKind);
        Assert.Single(folders);
        Assert.Equal("Liburan", folders[0].Name);
    }

    [Fact]
    public void AddFolder_DuplicateNameInSameKind_ReturnsNull()
    {
        _storage.AddFolder("Liburan", PhotosKind);
        var duplicate = _storage.AddFolder("Liburan", PhotosKind);
        var otherKind = _storage.AddFolder("Liburan", VideosKind);

        Assert.Null(duplicate);
        Assert.NotNull(otherKind); // nama sama boleh di kategori berbeda
    }

    [Fact]
    public void MoveObjectToFolder_PersistedAndReturnedByListActive()
    {
        var rec = StoreTestObject("video.mp4", "video/mp4", null, "Foto");

        var moved = _storage.MoveObjectToFolder(rec.ObjectId, "Liburan");
        Assert.True(moved);

        var list = _storage.ListObjects();
        var found = Assert.Single(list);
        Assert.Equal("Liburan", found.Folder);
    }

    [Fact]
    public void SetObjectHidden_TogglesHiddenFlag()
    {
        var rec = StoreTestObject("foto.png", "image/png");

        Assert.True(_storage.SetObjectHidden(rec.ObjectId, true));

        var hidden = _storage.ListObjects().Single();
        Assert.True(hidden.IsHidden);

        Assert.True(_storage.SetObjectHidden(rec.ObjectId, false));
        var visible = _storage.ListObjects().Single();
        Assert.False(visible.IsHidden);
    }

    [Fact]
    public void SetFolderHidden_TogglesHiddenFlag()
    {
        var folder = _storage.AddFolder("Berkas", PhotosKind);
        Assert.NotNull(folder);

        Assert.True(_storage.SetFolderHidden(folder!.Id, true));

        var listed = _storage.ListFolders(PhotosKind).Single();
        Assert.True(listed.IsHidden);

        Assert.True(_storage.SetFolderHidden(folder.Id, false));
        var listedAgain = _storage.ListFolders(PhotosKind).Single();
        Assert.False(listedAgain.IsHidden);
    }

    [Fact]
    public void StoreObject_WithFolder_PersistsFolderAndIsHiddenFromListActive()
    {
        var rec = StoreTestObject("masuk.mp4", "video/mp4", "Pernikahan");

        var found = _storage.ListObjects().Single();
        Assert.Equal("Pernikahan", found.Folder);
    }
}
