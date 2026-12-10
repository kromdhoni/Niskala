using System.IO;
using System.Security.Cryptography;
using Niskala.Security.ChunkedStorage;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;
using Niskala.Storage.Backup;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;

namespace Niskala.SecurityTests;

/// <summary>
/// Additional security tests: wrong recovery key rejection, chunk tamper
/// integrity, and corrupt backup detection. These complement the existing
/// HeaderTamperTests, KnownAnswerTests, SecretsLeakTests, TwoProcessTests, and
/// ZeroizationTests.
/// </summary>
public sealed class AdditionalSecurityTests : IDisposable
{
    private const string Password = "correct horse battery staple";
    private const string WrongPassword = "totally-wrong-password-42";

    private readonly string _root;

    public AdditionalSecurityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-sec-add-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// A wrong recovery key must not unlock the vault, even though the
    /// recovery key format is valid Base32.
    /// </summary>
    [Fact]
    public void RecoveryKey_WrongKey_UnlockFails()
    {
        var directory = Path.Combine(_root, "recovery-wrong");
        Directory.CreateDirectory(directory);

        var manager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
        var created = manager.Create(
            Password,
            new VaultCreationOptions(KdfMemoryKiB: 4096, KdfIterations: 1, KdfParallelism: 1));
        using var vmk = created.Vmk;

        var store = new FileVaultHeaderStore();
        var path = Path.Combine(directory, "vault.header");
        store.WriteAtomic(path, created.Header);

        // Wrong recovery key with valid format (52 Base32 chars).
        var wrongKey = new string('A', 52);
        Assert.Throws<CryptographicException>(() =>
            manager.UnlockWithRecoveryKey(store.Read(path), wrongKey));
    }

    /// <summary>
    /// Tampering with an encrypted object chunk's ciphertext must cause
    /// integrity verification to fail — the manifest stores SHA-256 of each
    /// chunk's ciphertext, so any bit flip invalidates it.
    /// </summary>
    [Fact]
    public void ChunkTamper_IntegrityFails()
    {
        var directory = Path.Combine(_root, "chunk-tamper");
        Directory.CreateDirectory(directory);
        var objectsRoot = Path.Combine(directory, "objects");
        Directory.CreateDirectory(objectsRoot);

        var dbPath = Path.Combine(directory, "vault.db");
        using var dbContext = new VaultDbContext(new SqliteDbConnectionFactory(dbPath));

        var keyManager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
        var created = keyManager.Create(Password);
        using var vmk = created.Vmk;

        var metadataStore = new EncryptedObjectStore(new SqliteDbConnectionFactory(dbPath), new AesGcmCryptoService(), vmk);
        var storage = new ObjectStorageService(
            objectsRoot,
            metadataStore,
            keyManager,
            vmk,
            new SqliteDbConnectionFactory(dbPath),
            new AesGcmCryptoService());

        try
        {
            var plaintext = RandomNumberGenerator.GetBytes(4096);
            using var ms = new MemoryStream(plaintext);
            var record = storage.StoreObject(
                ms,
                "Security",
                "tamper-test.bin",
                "application/octet-stream",
                plaintext.Length,
                created.Header.VaultId);

            // Tamper with a byte inside the encrypted chunk region (past the
            // 66-byte header). Any bit flip changes the chunk's SHA-256.
            var fileBytes = File.ReadAllBytes(record.ObjectPath);
            fileBytes[ObjectCryptoService.HeaderSize + 100] ^= 0xFF;
            File.WriteAllBytes(record.ObjectPath, fileBytes);

            Assert.False(storage.VerifyObjectIntegrity(record.ObjectId));
        }
        finally
        {
            storage.Dispose();
        }
    }

    /// <summary>
    /// A backup file encrypted with the wrong password must fail to decrypt
    /// (AES-GCM authentication tag mismatch) and must not produce a usable
    /// restored vault.
    /// </summary>
    [Fact]
    public void Backup_WrongPassword_DecryptFails()
    {
        var directory = Path.Combine(_root, "backup-wrong-pw");
        Directory.CreateDirectory(directory);

        var vaultRoot = Path.Combine(directory, "vault");
        Directory.CreateDirectory(vaultRoot);

        var keyManager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
        var created = keyManager.Create(Password);
        var headerPath = Path.Combine(vaultRoot, "vault.header");
        File.WriteAllBytes(headerPath, VaultHeaderCodec.Serialize(created.Header));
        using var vmk = created.Vmk;

        // Create an encrypted object so the backup has content.
        var objectsRoot = Path.Combine(vaultRoot, "objects");
        Directory.CreateDirectory(objectsRoot);
        var dbPath = Path.Combine(directory, "vault.db");
        using var dbContext = new VaultDbContext(new SqliteDbConnectionFactory(dbPath));
        var metadataStore = new EncryptedObjectStore(new SqliteDbConnectionFactory(dbPath), new AesGcmCryptoService(), vmk);
        var storage = new ObjectStorageService(
            objectsRoot,
            metadataStore,
            keyManager,
            vmk,
            new SqliteDbConnectionFactory(dbPath),
            new AesGcmCryptoService());

        try
        {
            var plaintext = RandomNumberGenerator.GetBytes(256);
            using var ms = new MemoryStream(plaintext);
            storage.StoreObject(
                ms,
                "Security",
                "backup-content.bin",
                "application/octet-stream",
                plaintext.Length,
                created.Header.VaultId);

            var backupPath = Path.Combine(directory, "backup.niskbackup");
            var crypto = new AesGcmCryptoService();
            using (var backupService = new BackupService(vaultRoot, crypto))
            {
                backupService.CreateBackup(backupPath, Password);
            }

            // Restoring with the wrong password must fail (GCM tag mismatch).
            var restoreRoot = Path.Combine(directory, "restore-vault");
            using (var backupService = new BackupService(vaultRoot, crypto))
            {
                var ex = Record.Exception(() =>
                    backupService.RestoreBackup(backupPath, WrongPassword, restoreRoot));
                Assert.NotNull(ex);
                Assert.IsAssignableFrom<CryptographicException>(ex);
            }
        }
        finally
        {
            storage.Dispose();
        }
    }
}
