using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;

namespace Spike.Core;

/// <summary>
/// Identity of the vault object a container belongs to. Both GUIDs are stored
/// verbatim (via <see cref="Guid.ToByteArray"/>) in the container header.
/// </summary>
public readonly record struct ObjectIdentity(Guid VaultId, Guid ObjectId);

/// <summary>
/// Writes and opens the chunked AES-256-GCM container described in the spike plan.
/// </summary>
public static class ChunkedEncryptor
{
    private static readonly ConcurrentDictionary<string, byte> UsedDekFingerprints =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Encrypts <paramref name="plaintext"/> (from its current position to its end)
    /// into <paramref name="destination"/>. Neither stream is disposed.
    /// </summary>
    public static void Encrypt(Stream plaintext, Stream destination, byte[] dek, ObjectIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != ChunkedCryptoOptions.DekSize)
        {
            throw new ArgumentException(
                $"DEK must be {ChunkedCryptoOptions.DekSize} bytes.", nameof(dek));
        }

        if (!plaintext.CanRead)
        {
            throw new ArgumentException("Plaintext stream must be readable.", nameof(plaintext));
        }

        if (!plaintext.CanSeek)
        {
            throw new ArgumentException("Plaintext stream must be seekable.", nameof(plaintext));
        }

        if (!destination.CanWrite)
        {
            throw new ArgumentException("Destination stream must be writable.", nameof(destination));
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(dek));
        if (!UsedDekFingerprints.TryAdd(fingerprint, 0))
        {
            throw new InvalidOperationException(
                "The supplied DEK has already been used to encrypt a container in this process; " +
                "refusing to reuse a key/nonce space.");
        }

        long plaintextLength = plaintext.Length - plaintext.Position;
        if (plaintextLength < 0)
        {
            throw new ArgumentException("Plaintext stream position is invalid.", nameof(plaintext));
        }

        ulong totalChunks = plaintextLength == 0
            ? 0
            : (ulong)((plaintextLength - 1) / ChunkedCryptoOptions.ChunkSize + 1);

        const int maxChunks = (int.MaxValue - ChunkedCryptoOptions.ManifestBodyPrefixSize)
            / ChunkedCryptoOptions.ManifestEntrySize;
        if (totalChunks > (ulong)maxChunks)
        {
            throw new NotSupportedException(
                "Plaintext is too large for this container implementation.");
        }

        var chunkCount = (int)totalChunks;
        var noncePrefixBytes = RandomNumberGenerator.GetBytes(ChunkedCryptoOptions.NoncePrefixSize);
        var noncePrefix = BinaryPrimitives.ReadUInt32BigEndian(noncePrefixBytes);

        var header = ContainerHeaderCodec.Write(
            identity,
            noncePrefix,
            totalChunks,
            (ulong)plaintextLength);
        destination.Write(header, 0, header.Length);

        var plaintextBuffer = new byte[ChunkedCryptoOptions.ChunkSize];
        var ciphertextBuffer = new byte[ChunkedCryptoOptions.ChunkSize + ChunkedCryptoOptions.TagSize];
        var hashes = new byte[chunkCount * ChunkedCryptoOptions.ManifestHashSize];
        var nonce = new byte[ChunkedCryptoOptions.NonceSize];
        var chunkAad = new byte[ChunkedCryptoOptions.HeaderSize + 8];
        noncePrefixBytes.CopyTo(nonce, 0);
        header.CopyTo(chunkAad, 0);

        using (var aes = new AesGcm(dek, ChunkedCryptoOptions.TagSize))
        {
            try
            {
                for (var index = 0; index < chunkCount; index++)
                {
                    var chunkLength = (int)Math.Min(
                        ChunkedCryptoOptions.ChunkSize,
                        plaintextLength - ((long)index * ChunkedCryptoOptions.ChunkSize));

                    plaintext.ReadExactly(plaintextBuffer.AsSpan(0, chunkLength));

                    BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4, 8), (ulong)index);
                    BinaryPrimitives.WriteUInt64BigEndian(chunkAad.AsSpan(ChunkedCryptoOptions.HeaderSize, 8), (ulong)index);

                    aes.Encrypt(
                        nonce,
                        plaintextBuffer.AsSpan(0, chunkLength),
                        ciphertextBuffer.AsSpan(0, chunkLength),
                        ciphertextBuffer.AsSpan(chunkLength, ChunkedCryptoOptions.TagSize),
                        chunkAad);

                    var cipherLength = chunkLength + ChunkedCryptoOptions.TagSize;
                    SHA256.HashData(
                        ciphertextBuffer.AsSpan(0, cipherLength),
                        hashes.AsSpan(index * ChunkedCryptoOptions.ManifestHashSize, ChunkedCryptoOptions.ManifestHashSize));

                    destination.Write(ciphertextBuffer, 0, cipherLength);
                }

                WriteManifest(
                    destination,
                    aes,
                    header,
                    noncePrefixBytes,
                    totalChunks,
                    chunkCount,
                    plaintextLength,
                    hashes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintextBuffer);
            }
        }
    }

    /// <summary>
    /// Opens an encrypted container file for random-access decrypted reads.
    /// The returned stream owns the underlying file handle.
    /// </summary>
    public static DecryptedReadStream OpenRead(string encryptedFilePath, byte[] dek)
    {
        ArgumentException.ThrowIfNullOrEmpty(encryptedFilePath);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != ChunkedCryptoOptions.DekSize)
        {
            throw new ArgumentException(
                $"DEK must be {ChunkedCryptoOptions.DekSize} bytes.", nameof(dek));
        }

        var file = new FileStream(encryptedFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var header = ContainerHeaderCodec.ReadFrom(file);
            file.Position = 0;
            return new DecryptedReadStream(
                file,
                dek,
                new ObjectIdentity(header.VaultId, header.ObjectId));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates a fresh object identity and a random 32-byte DEK.
    /// </summary>
    public static (ObjectIdentity identity, byte[] dek) CreateIdentity()
    {
        var dek = new byte[ChunkedCryptoOptions.DekSize];
        RandomNumberGenerator.Fill(dek);
        return (new ObjectIdentity(Guid.NewGuid(), Guid.NewGuid()), dek);
    }

    private static void WriteManifest(
        Stream destination,
        AesGcm aes,
        byte[] header,
        byte[] noncePrefixBytes,
        ulong totalChunks,
        int chunkCount,
        long plaintextLength,
        byte[] hashes)
    {
        var body = new byte[ChunkedCryptoOptions.ManifestBodyPrefixSize
            + (chunkCount * ChunkedCryptoOptions.ManifestEntrySize)];
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(0, 4), (uint)chunkCount);

        var position = ChunkedCryptoOptions.ManifestBodyPrefixSize;
        for (var index = 0; index < chunkCount; index++)
        {
            var chunkLength = (int)Math.Min(
                ChunkedCryptoOptions.ChunkSize,
                plaintextLength - ((long)index * ChunkedCryptoOptions.ChunkSize));

            BinaryPrimitives.WriteUInt64BigEndian(
                body.AsSpan(position, 8),
                (ulong)(chunkLength + ChunkedCryptoOptions.TagSize));
            Buffer.BlockCopy(
                hashes,
                index * ChunkedCryptoOptions.ManifestHashSize,
                body,
                position + 8,
                ChunkedCryptoOptions.ManifestHashSize);
            position += ChunkedCryptoOptions.ManifestEntrySize;
        }

        var nonce = new byte[ChunkedCryptoOptions.NonceSize];
        noncePrefixBytes.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4, 8), totalChunks);

        var aad = new byte[ChunkedCryptoOptions.HeaderSize + 8];
        header.CopyTo(aad, 0);
        aad.AsSpan(ChunkedCryptoOptions.HeaderSize, 8).Fill(0xFF);

        var ciphertext = new byte[body.Length + ChunkedCryptoOptions.TagSize];
        aes.Encrypt(
            nonce,
            body,
            ciphertext.AsSpan(0, body.Length),
            ciphertext.AsSpan(body.Length, ChunkedCryptoOptions.TagSize),
            aad);

        destination.Write(nonce, 0, nonce.Length);

        Span<byte> bodyLengthBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bodyLengthBytes, (uint)body.Length);
        destination.Write(bodyLengthBytes);

        destination.Write(ciphertext, 0, ciphertext.Length);

        CryptographicOperations.ZeroMemory(body);
    }
}
