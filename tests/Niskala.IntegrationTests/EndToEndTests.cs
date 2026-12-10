using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Niskala.Application.Services;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Backup;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Niskala.Domain.Contracts;
using Niskala.Storage;
using Xunit;

namespace Niskala.IntegrationTests;

/// <summary>
/// End-to-end integration tests covering complete user flows:
/// create vault → unlock → import media → play → lock → unlock again.
/// </summary>
public sealed class EndToEndTests : IDisposable
{
    private const string TestPassword = "CorrectHorseBatteryStaple2026!";
    private const string TestPasswordNew = "NewCorrectHorseBattery2026!";

    private readonly string _root;
    private readonly string _vaultRoot;
    private readonly SqliteDbConnectionFactory _dbFactory;
    private readonly VaultDbContext _dbContext;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly SecureBuffer _vmk;
    private readonly VaultKeyManager _keyManager;
    private readonly ObjectStorageService _storage;
    private readonly VaultService _vaultService;

    public EndToEndTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        _vaultRoot = Path.Combine(_root, "vaults", "test-vault");
        Directory.CreateDirectory(_vaultRoot);

        var dbPath = Path.Combine(_root, "database", "vault.db");
        _dbFactory = new SqliteDbConnectionFactory(dbPath);
        _dbContext = new VaultDbContext(_dbFactory);
        _metadataStore = new EncryptedObjectStore(_dbFactory, new AesGcmCryptoService(), CreateVmK());
        _vmk = CreateVmK();
        _keyManager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());

        var objectsRoot = Path.Combine(_vaultRoot, "objects");
        Directory.CreateDirectory(objectsRoot);
        _storage = new ObjectStorageService(objectsRoot, _metadataStore, _keyManager, _vmk, _dbFactory, new AesGcmCryptoService());
        _vaultService = new VaultService(
            new FileVaultHeaderStore(),
            _keyManager,
            new AuditLog(Path.Combine(_root, "audit.log")),
            new SystemClock(),
            _vaultRoot);
    }

    public void Dispose()
    {
        _storage.Dispose();
        _vmk.Dispose();
        _vaultService.Dispose();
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
    public void EndToEnd_CreateVault_Unlock_ImportMedia_Play_Lock_UnlockAgain()
    {
        // 1. Create vault header
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        // 2. Unlock vault
        var unlockResult = _vaultService.Unlock(headerPath, TestPassword);
        Assert.True(unlockResult.Success, unlockResult.ErrorCode);
        Assert.True(_vaultService.Session.IsUnlocked);

        // 3. Import media (store encrypted object)
        var plaintext = RandomNumberGenerator.GetBytes(5 * 1024 * 1024); // 5 MB
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms,
            "Test Media",
            "test-video.mp4",
            "video/mp4",
            plaintext.Length,
            creationResult.Header.VaultId);

        Assert.NotNull(record);
        Assert.Equal("test-video.mp4", record.Name);
        Assert.Equal(plaintext.Length, record.SizeBytes);

        // 4. Play media (open decrypted stream and verify content)
        using var stream = _storage.OpenObject(record.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        while (totalRead < readBack.Length)
        {
            var n = stream.Read(readBack, totalRead, readBack.Length - totalRead);
            if (n == 0)
                break;
            totalRead += n;
        }
        Assert.Equal(plaintext, readBack);

        // 5. Verify integrity
        Assert.True(_storage.VerifyObjectIntegrity(record.ObjectId));

        // 6. Lock vault
        _vaultService.Lock();
        Assert.False(_vaultService.Session.IsUnlocked);

        // 7. Unlock again with same password
        var unlockResult2 = _vaultService.Unlock(headerPath, TestPassword);
        Assert.True(unlockResult2.Success);
        Assert.True(_vaultService.Session.IsUnlocked);

        // 8. Verify media still accessible after re-unlock
        using var stream2 = _storage.OpenObject(record.ObjectId);
        var readBack2 = new byte[plaintext.Length];
        totalRead = 0;
        while (totalRead < readBack2.Length)
        {
            var n = stream2.Read(readBack2, totalRead, readBack2.Length - totalRead);
            if (n == 0)
                break;
            totalRead += n;
        }
        Assert.Equal(plaintext, readBack2);
    }

    [Fact]
    public void EndToEnd_ChangePassword_ReWrapVmk()
    {
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        // Unlock with old password
        var unlockResult = _vaultService.Unlock(headerPath, TestPassword);
        Assert.True(unlockResult.Success);

        // Lock before changing password (ChangePassword reads header directly,
        // and Unlock holds FileShare.None on the header file)
        _vaultService.Lock();

        // Change password
        var changeResult = _vaultService.ChangePassword(TestPassword, TestPasswordNew);
        Assert.True(changeResult.Success, changeResult.ErrorCode);

        // Lock before testing old password (should fail)
        _vaultService.Lock();
        var unlockWrong = _vaultService.Unlock(headerPath, TestPassword);
        Assert.False(unlockWrong.Success);

        // Wrong-password attempt sets a progressive delay (~1 s). Wait for it
        // to expire before trying the new password.
        Thread.Sleep(unlockWrong.RetryAfter!.Value.Add(TimeSpan.FromMilliseconds(100)));

        // Lock again before testing new password
        _vaultService.Lock();
        var unlockNew = _vaultService.Unlock(headerPath, TestPasswordNew);
        Assert.True(unlockNew.Success);
        Assert.True(_vaultService.Session.IsUnlocked);
    }

    [Fact]
    public void EndToEnd_ImportLargeFile_Streaming()
    {
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        _vaultService.Unlock(headerPath, TestPassword);

        // Import 10 MB file
        var plaintext = RandomNumberGenerator.GetBytes(10 * 1024 * 1024);
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms,
            "Large File",
            "large-file.bin",
            "application/octet-stream",
            plaintext.Length,
            creationResult.Header.VaultId);

        Assert.Equal(plaintext.Length, record.SizeBytes);

        // Read back in chunks (simulate streaming playback)
        using var stream = _storage.OpenObject(record.ObjectId);
        var buffer = new byte[1024 * 1024]; // 1 MB chunks
        var totalRead = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            totalRead += read;
        }
        Assert.Equal(plaintext.Length, totalRead);
    }

    [Fact]
    public void EndToEnd_TamperedFile_IntegrityFails()
    {
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        _vaultService.Unlock(headerPath, TestPassword);

        var plaintext = RandomNumberGenerator.GetBytes(1024);
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms,
            "Tamper Test",
            "tamper.bin",
            "application/octet-stream",
            plaintext.Length,
            creationResult.Header.VaultId);

        // Tamper with the file
        var fileBytes = File.ReadAllBytes(record.ObjectPath);
        fileBytes[fileBytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(record.ObjectPath, fileBytes);

        // Integrity check should fail
        Assert.False(_storage.VerifyObjectIntegrity(record.ObjectId));
    }

    [Fact]
    public void EndToEnd_BackupAndRestore()
    {
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        _vaultService.Unlock(headerPath, TestPassword);

        var plaintext = RandomNumberGenerator.GetBytes(1024);
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms,
            "Backup Test",
            "backup-test.bin",
            "application/octet-stream",
            plaintext.Length,
            creationResult.Header.VaultId);

        _vaultService.Lock();

        // Create backup
        var backupPath = Path.Combine(_root, "backup.niskbackup");
        var crypto = new AesGcmCryptoService();
        using var backupService = new BackupService(_vaultRoot, crypto);
        backupService.CreateBackup(backupPath, TestPassword);

        // Restore to different location
        var restoreRoot = Path.Combine(_root, "restore-vault");
        backupService.RestoreBackup(backupPath, TestPassword, restoreRoot);

        // Verify restored vault can be unlocked
        var restoredHeaderPath = Path.Combine(restoreRoot, "vault.header");
        Assert.True(File.Exists(restoredHeaderPath));
        var unlockResult = _vaultService.Unlock(restoredHeaderPath, TestPassword);
        Assert.True(unlockResult.Success);
    }

    [Fact]
    public void EndToEnd_CrashRecovery_AtomicImportCleansOrphans()
    {
        var creationResult = _keyManager.Create(TestPassword);
        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(creationResult.Header));

        _vaultService.Unlock(headerPath, TestPassword);

        // Import a valid object
        var plaintext = RandomNumberGenerator.GetBytes(1024);
        using var ms = new MemoryStream(plaintext);
        var record = _storage.StoreObject(
            ms,
            "Crash Test",
            "crash.bin",
            "application/octet-stream",
            plaintext.Length,
            creationResult.Header.VaultId);

        // Simulate a crashed import: orphaned .tmp file and orphaned .nisk file
        // on disk with NO corresponding database record.
        var tmpPath = record.ObjectPath + ".tmp";
        File.WriteAllBytes(tmpPath, new byte[] { 1, 2, 3 });

        var orphanPath = Path.Combine(
            Path.GetDirectoryName(record.ObjectPath)!,
            Guid.NewGuid().ToString("N") + ".nisk");
        File.WriteAllBytes(orphanPath, new byte[] { 9, 9, 9 });

        // Run crash recovery
        _storage.RecoverOrphans();

        // Orphaned .tmp file should be gone
        Assert.False(File.Exists(tmpPath));

        // Orphaned .nisk file should be gone
        Assert.False(File.Exists(orphanPath));

        // Valid object should still be accessible
        Assert.True(_storage.VerifyObjectIntegrity(record.ObjectId));
        using var stream = _storage.OpenObject(record.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        int n;
        while ((n = stream.Read(readBack, totalRead, readBack.Length - totalRead)) > 0)
        {
            totalRead += n;
        }
        Assert.Equal(plaintext.Length, totalRead);
    }
}
