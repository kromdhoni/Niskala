using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Niskala.Security.ChunkedStorage;

/// <summary>
/// Enkripsi dan dekripsi objek media secara bertahap (chunked), format yang
/// divalidasi di spike Task 2:
/// - Header 66 byte (magic, versi, chunkSize, vaultId, objectId, noncePrefix,
///   totalChunks, plaintextLength) — plaintext, menjadi AAD untuk setiap chunk.
/// - Setiap chunk: ciphertext ‖ tag(16), AES-256-GCM.
/// - Nonce chunk = noncePrefix(4) ‖ counter(8 BE), counter mulai 0.
/// - AAD chunk = header(66) ‖ chunkIndex(8).
/// - Manifest: dienkripsi GCM dengan nonce counter = totalChunks, AAD =
///   header ‖ (8 × 0xFF), berisi count ‖ per-chunk (cipherLen(8) ‖ SHA-256(32)).
/// </summary>
public static class ObjectCryptoService
{
    public const int HeaderSize = 66;
    public const int ChunkSize = 4 * 1024 * 1024;
    public const int DekSize = 32;
    public const int NonceSize = 12;
    public const int NoncePrefixSize = 4;
    public const int TagSize = 16;
    public const ushort FormatVersion = 1;

    public const string Magic = "NISKOBJ1";

    private static readonly byte[] MagicBytes = Encoding.UTF8.GetBytes(Magic);

    /// <summary>Hasil enkripsi satu objek.</summary>
    public sealed class EncryptedObject
    {
        public required Guid ObjectId { get; init; }
        public required byte[] Dek { get; init; }
        public required long EncryptedLength { get; init; }
    }

    /// <summary>
    /// Enkripsi <paramref name="plaintext"/> ke <paramref name="destination"/>
    /// dalam bentuk objek chunked.
    /// </summary>
    public static EncryptedObject Encrypt(
        Stream plaintext,
        Stream destination,
        byte[] dek,
        Guid vaultId,
        Guid objectId)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != DekSize)
        {
            throw new ArgumentException($"DEK harus {DekSize} byte.", nameof(dek));
        }

        if (!plaintext.CanRead || !plaintext.CanSeek)
        {
            throw new ArgumentException("Stream plaintext harus dapat dibaca dan di-search.", nameof(plaintext));
        }

        if (!destination.CanWrite)
        {
            throw new ArgumentException("Stream tujuan harus dapat ditulis.", nameof(destination));
        }

        plaintext.Position = 0;
        var plaintextLength = plaintext.Length;
        var totalChunks = plaintextLength == 0 ? 0UL :
            (ulong)((plaintextLength + ChunkSize - 1) / ChunkSize);

        var noncePrefix = RandomNumberGenerator.GetBytes(NoncePrefixSize);
        var noncePrefixValue = BinaryPrimitives.ReadUInt32BigEndian(noncePrefix);

        // Header 66 byte (plaintext, AAD untuk setiap chunk).
        var header = new byte[HeaderSize];
        MagicBytes.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8, 2), FormatVersion);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(10, 4), ChunkSize);
        vaultId.TryWriteBytes(header.AsSpan(14, 16));
        objectId.TryWriteBytes(header.AsSpan(30, 16));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(46, 4), noncePrefixValue);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(50, 8), totalChunks);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(58, 8), (ulong)plaintextLength);
        destination.Write(header, 0, header.Length);

        using var crypto = new AesGcm(dek, TagSize);
        var buffer = new byte[ChunkSize];

        // Kumpulkan metadata manifest per chunk.
        var manifestEntries = new List<(ulong CipherLength, byte[] Hash)>();
        var chunkIndex = 0UL;

        while (true)
        {
            var read = plaintext.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            var nonce = new byte[NonceSize];
            noncePrefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), chunkIndex);

            var aad = new byte[HeaderSize + 8];
            header.CopyTo(aad, 0);
            BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(HeaderSize, 8), chunkIndex);

            var chunkData = new byte[read];
            Buffer.BlockCopy(buffer, 0, chunkData, 0, read);

            var ciphertext = new byte[read];
            var tag = new byte[TagSize];
            crypto.Encrypt(nonce, chunkData, ciphertext, tag, aad);
            var ciphertextWithTag = new byte[read + TagSize];
            Buffer.BlockCopy(ciphertext, 0, ciphertextWithTag, 0, read);
            Buffer.BlockCopy(tag, 0, ciphertextWithTag, read, TagSize);
            destination.Write(ciphertextWithTag, 0, ciphertextWithTag.Length);

            var hash = SHA256.HashData(ciphertextWithTag);
            manifestEntries.Add(((ulong)ciphertextWithTag.Length, hash));

            chunkIndex++;
        }

        // Manifest body: count(4) ‖ per-chunk (cipherLen(8) ‖ hash(32)).
        var manifestBodyLength = 4 + (int)totalChunks * (8 + 32);
        var manifestBody = new byte[manifestBodyLength];
        BinaryPrimitives.WriteUInt32BigEndian(manifestBody.AsSpan(0, 4), (uint)totalChunks);
        var manifestOffset = 4;
        for (var i = 0UL; i < totalChunks; i++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(
                manifestBody.AsSpan(manifestOffset, 8), manifestEntries[(int)i].CipherLength);
            manifestEntries[(int)i].Hash.CopyTo(manifestBody, manifestOffset + 8);
            manifestOffset += 8 + 32;
        }

        // Enkripsi manifest dengan nonce counter = totalChunks.
        var manifestNonce = new byte[NonceSize];
        noncePrefix.CopyTo(manifestNonce, 0);
        BinaryPrimitives.WriteUInt64BigEndian(manifestNonce.AsSpan(4), totalChunks);

        var manifestAad = new byte[HeaderSize + 8];
        header.CopyTo(manifestAad, 0);
        manifestAad.AsSpan(HeaderSize, 8).Fill(0xFF);

        var manifestCiphertext = new byte[manifestBody.Length];
        var manifestTag = new byte[TagSize];
        crypto.Encrypt(manifestNonce, manifestBody, manifestCiphertext, manifestTag, manifestAad);
        var manifestEncrypted = new byte[manifestBody.Length + TagSize];
        Buffer.BlockCopy(manifestCiphertext, 0, manifestEncrypted, 0, manifestBody.Length);
        Buffer.BlockCopy(manifestTag, 0, manifestEncrypted, manifestBody.Length, TagSize);

        // Tulis manifest: ciphertext ‖ len(4) ‖ nonce(12).
        destination.Write(manifestEncrypted, 0, manifestEncrypted.Length);
        var manifestLenBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(manifestLenBytes, (uint)manifestEncrypted.Length);
        destination.Write(manifestLenBytes, 0, manifestLenBytes.Length);
        destination.Write(manifestNonce, 0, manifestNonce.Length);

        destination.Flush();

        var encryptedLength = destination.Position;

        return new EncryptedObject
        {
            ObjectId = objectId,
            Dek = dek,
            EncryptedLength = encryptedLength,
        };
    }

    /// <summary>
    /// Buka stream terdekripsi dari objek chunked (seperti DecryptedReadStream
    /// di spike, tetapi untuk production). Memvalidasi manifest dan autentikasi
    /// setiap chunk saat dibaca.
    /// </summary>
    public static Stream OpenRead(Stream encryptedSource, byte[] dek, Guid objectId)
    {
        ArgumentNullException.ThrowIfNull(encryptedSource);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != DekSize)
        {
            throw new ArgumentException($"DEK harus {DekSize} byte.", nameof(dek));
        }

        return new DecryptedObjectStream(encryptedSource, dek, objectId);
    }

    /// <summary>
    /// Verifikasi integritas objek chunked tanpa mendekripsi isi.
    /// Setiap chunk ciphertext dicek SHA-256-nya terhadap hash di manifest.
    /// Kembalikan true jika semua valid.
    /// </summary>
    public static bool VerifyIntegrity(Stream encryptedSource, byte[] dek, Guid objectId)
    {
        ArgumentNullException.ThrowIfNull(encryptedSource);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != DekSize)
        {
            throw new ArgumentException($"DEK harus {DekSize} byte.", nameof(dek));
        }

        if (!encryptedSource.CanRead || !encryptedSource.CanSeek)
        {
            return false;
        }

        try
        {
            // Baca dan validasi header.
            encryptedSource.Position = 0;
            var header = new byte[HeaderSize];
            if (encryptedSource.Read(header, 0, HeaderSize) != HeaderSize)
            {
                return false;
            }

            if (!header.AsSpan(0, 8).SequenceEqual(Encoding.UTF8.GetBytes(Magic)))
            {
                return false;
            }

            var version = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(8, 2));
            if (version != FormatVersion)
            {
                return false;
            }

            var totalChunks = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(50, 8));
            var noncePrefix = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(46, 4));
            var headerObjectId = new Guid(header.AsSpan(30, 16));
            if (headerObjectId != objectId)
            {
                return false;
            }

            // Baca manifest.
            var fileLength = encryptedSource.Length;
            encryptedSource.Position = fileLength - NonceSize;
            var manifestNonce = new byte[NonceSize];
            encryptedSource.ReadExactly(manifestNonce, 0, NonceSize);

            var manifestCounter = BinaryPrimitives.ReadUInt64BigEndian(manifestNonce.AsSpan(4));
            if (manifestCounter != totalChunks)
            {
                return false;
            }

            encryptedSource.Position = fileLength - NonceSize - 4;
            var manifestLenBytes = new byte[4];
            encryptedSource.ReadExactly(manifestLenBytes, 0, 4);
            var manifestLen = BinaryPrimitives.ReadUInt32BigEndian(manifestLenBytes);

            encryptedSource.Position = fileLength - NonceSize - 4 - manifestLen;
            var manifestEncrypted = new byte[manifestLen];
            encryptedSource.ReadExactly(manifestEncrypted, 0, manifestEncrypted.Length);

            var aad = new byte[HeaderSize + 8];
            header.CopyTo(aad, 0);
            aad.AsSpan(HeaderSize, 8).Fill(0xFF);

            using var crypto = new AesGcm(dek, TagSize);
            var manifestCiphertext = new byte[manifestEncrypted.Length - TagSize];
            var manifestTag = new byte[TagSize];
            Buffer.BlockCopy(manifestEncrypted, 0, manifestCiphertext, 0, manifestCiphertext.Length);
            Buffer.BlockCopy(manifestEncrypted, manifestCiphertext.Length, manifestTag, 0, TagSize);
            var manifestBody = new byte[manifestCiphertext.Length];
            crypto.Decrypt(manifestNonce, manifestCiphertext, manifestTag, manifestBody, aad);

            var count = BinaryPrimitives.ReadUInt32BigEndian(manifestBody.AsSpan(0, 4));
            if ((ulong)count != totalChunks)
            {
                return false;
            }

            // Verifikasi setiap chunk.
            long fileOffset = HeaderSize;
            var manifestOffset = 4;

            for (var i = 0UL; i < count; i++)
            {
                var cipherLength = BinaryPrimitives.ReadUInt64BigEndian(manifestBody.AsSpan((int)manifestOffset, 8));
                var expectedHash = new byte[32];
                Buffer.BlockCopy(manifestBody, (int)manifestOffset + 8, expectedHash, 0, 32);
                manifestOffset += 8 + 32;

                encryptedSource.Position = fileOffset;
                var ciphertextWithTag = new byte[cipherLength];
                if (encryptedSource.Read(ciphertextWithTag, 0, (int)cipherLength) != (int)cipherLength)
                {
                    return false;
                }

                var actualHash = SHA256.HashData(ciphertextWithTag);
                if (!actualHash.AsSpan().SequenceEqual(expectedHash))
                {
                    return false;
                }

                fileOffset += (long)cipherLength;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] GetUInt32BytesBigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
