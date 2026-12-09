using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Storage.Database;

namespace Niskala.Storage.Backup;

/// <summary>
/// Cadangan dan pulihkan vault terenkripsi.
/// Backup mencakup vault.header dan semua objek terenkripsi dalam objek/,
/// dikemas dalam satu file backup yang sendiri dienkripsi dengan kunci terpisah
/// (dari password pengguna) sehingga backup dapat disimpan di media manapun
/// (HDD, USB, dll) tanpa khawatir bocor data.
/// </summary>
public sealed class BackupService : IDisposable
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int ChunkSize = 4 * 1024 * 1024;

    private readonly string _vaultRoot;
    private readonly string _objectsRoot;
    private readonly AesGcmCryptoService _crypto;
    private bool _disposed;

    public BackupService(string vaultRoot, AesGcmCryptoService crypto)
    {
        _vaultRoot = vaultRoot ?? throw new ArgumentNullException(nameof(vaultRoot));
        _objectsRoot = Path.Combine(_vaultRoot, "objects");
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    /// <summary>
    /// Buat backup enkripsi dari vault ke <paramref name="backupPath"/>.
    /// Format: [headerLength(4)][headerBytes][objectCount(4)]
    ///   [per objek: objectIdLength(4)][objectId][objectPathLength(4)][objectPath][fileLength(8)][fileBytes]]
    ///   seluruhnya dienkripsi AES-256-GCM dengan kunci derivasi dari password.
    /// </summary>
    public void CreateBackup(string backupPath, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var backupDir = Path.GetDirectoryName(backupPath);
        if (!string.IsNullOrEmpty(backupDir))
        {
            Directory.CreateDirectory(backupDir);
        }

        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms))
        {
            // Header vault
            var headerPath = Path.Combine(_vaultRoot, "vault.header");
            var headerBytes = File.ReadAllBytes(headerPath);
            writer.Write(headerBytes.Length);
            writer.Write(headerBytes);

            // Objek
            var objectFiles = Directory.Exists(_objectsRoot)
                ? Directory.GetFiles(_objectsRoot, "*.nisk", SearchOption.AllDirectories)
                : Array.Empty<string>();
            writer.Write(objectFiles.Length);

            foreach (var filePath in objectFiles)
            {
                var objectId = Path.GetFileNameWithoutExtension(filePath);
                var relativePath = Path.GetRelativePath(_vaultRoot, filePath);
                var fileBytes = File.ReadAllBytes(filePath);

                writer.Write(objectId.Length);
                writer.Write(Encoding.UTF8.GetBytes(objectId));
                writer.Write(relativePath.Length);
                writer.Write(Encoding.UTF8.GetBytes(relativePath));
                writer.Write(fileBytes.Length);
                writer.Write(fileBytes);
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
        using var outStream = new FileStream(backupPath, FileMode.Create, FileAccess.Write, FileShare.None);
        outStream.Write(salt, 0, salt.Length);
        outStream.Write(nonce, 0, nonce.Length);
        outStream.Write(tag, 0, tag.Length);
        outStream.Write(ciphertext, 0, ciphertext.Length);
        outStream.Flush();
    }

    /// <summary>
    /// Pulihkan vault dari file backup enkripsi.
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

        using var ms = new MemoryStream(plaintext);
        using var reader = new BinaryReader(ms);

        // Header vault
        var headerLength = reader.ReadInt32();
        var headerBytes = reader.ReadBytes(headerLength);
        Directory.CreateDirectory(targetVaultRoot);
        File.WriteAllBytes(Path.Combine(targetVaultRoot, "vault.header"), headerBytes);

        // Objek
        var objectCount = reader.ReadInt32();
        for (int i = 0; i < objectCount; i++)
        {
            var objectIdLength = reader.ReadInt32();
            var objectId = Encoding.UTF8.GetString(reader.ReadBytes(objectIdLength));
            var relativePathLength = reader.ReadInt32();
            var relativePath = Encoding.UTF8.GetString(reader.ReadBytes(relativePathLength));
            var fileLength = reader.ReadInt64();
            var objectBytes = reader.ReadBytes((int)fileLength);

            var targetPath = Path.Combine(targetVaultRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllBytes(targetPath, objectBytes);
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
}
