using System.Diagnostics;
using System.Security.Cryptography;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;
using Xunit.Abstractions;

namespace Niskala.PerformanceTests;

/// <summary>
/// Performance benchmarks required by PRD §14:
/// - Argon2id derivation (~0.86s at 64 MiB / 3 iter / 2 parallel) — see
///   <see cref="Argon2BenchmarkTests"/>.
/// - AES-GCM encrypt/decrypt throughput.
/// - Object storage import speed for various media sizes.
/// </summary>
public sealed class PerformanceBenchmarks
{
    private readonly ITestOutputHelper _output;

    public PerformanceBenchmarks(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// AES-256-GCM should encrypt and decrypt 10 MB of data well under
    /// 1 second per direction on a modern CPU.
    /// </summary>
    [Fact]
    public void AesGcmThroughput_10Mb_Under1sEachDirection()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var aad = RandomNumberGenerator.GetBytes(16);
        var plaintext = RandomNumberGenerator.GetBytes(10 * 1024 * 1024); // 10 MB

        var service = new AesGcmCryptoService();

        // Warm-up
        var warm = service.Encrypt(key, plaintext.AsSpan(0, 1024), aad, out var _);

        // Encrypt (service generates its own nonce internally)
        var sw = Stopwatch.StartNew();
        var encrypted = service.Encrypt(key, plaintext, aad, out var nonce);
        sw.Stop();
        _output.WriteLine($"AES-GCM encrypt 10 MB: {sw.Elapsed.TotalSeconds:F3}s");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1),
            $"AES-GCM encrypt 10 MB took {sw.Elapsed.TotalSeconds:F3}s, above 1s target.");

        // Decrypt (use the nonce from Encrypt)
        sw = Stopwatch.StartNew();
        var decrypted = service.Decrypt(key, nonce, encrypted, aad);
        sw.Stop();
        _output.WriteLine($"AES-GCM decrypt 10 MB: {sw.Elapsed.TotalSeconds:F3}s");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1),
            $"AES-GCM decrypt 10 MB took {sw.Elapsed.TotalSeconds:F3}s, above 1s target.");

        Assert.Equal(plaintext, decrypted);
    }

    /// <summary>
    /// Importing a 5 MB media object (encrypt + store + write metadata) should
    /// complete well under 1 second, since the bulk cost is AES-GCM encryption
    /// plus a SQLite insert.
    /// </summary>
    [Fact]
    public void ObjectStorage_Import5Mb_Under1s()
    {
        var directory = Path.Combine(Path.GetTempPath(), "niskala-perf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var objectsRoot = Path.Combine(directory, "objects");
            Directory.CreateDirectory(objectsRoot);
            var dbPath = Path.Combine(directory, "vault.db");
            using var dbContext = new VaultDbContext(new SqliteDbConnectionFactory(dbPath));

            var keyManager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
            var created = keyManager.Create("perf-test-password-12345");
            using var vmk = created.Vmk;

            var metadataStore = new EncryptedObjectStore(
                new SqliteDbConnectionFactory(dbPath), new AesGcmCryptoService(), vmk);
            var storage = new ObjectStorageService(
                objectsRoot,
                metadataStore,
                keyManager,
                vmk,
                new SqliteDbConnectionFactory(dbPath),
                new AesGcmCryptoService());

            try
            {
                var plaintext = RandomNumberGenerator.GetBytes(5 * 1024 * 1024); // 5 MB
                using var ms = new MemoryStream(plaintext);

                var sw = Stopwatch.StartNew();
                var record = storage.StoreObject(
                    ms,
                    "Perf",
                    "perf-test.bin",
                    "application/octet-stream",
                    plaintext.Length,
                    created.Header.VaultId);
                sw.Stop();

                _output.WriteLine($"ObjectStorage import 5 MB: {sw.Elapsed.TotalSeconds:F3}s");
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1),
                    $"ObjectStorage import 5 MB took {sw.Elapsed.TotalSeconds:F3}s, above 1s target.");
                Assert.Equal(plaintext.Length, record.SizeBytes);
            }
            finally
            {
                storage.Dispose();
                metadataStore.Dispose();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
