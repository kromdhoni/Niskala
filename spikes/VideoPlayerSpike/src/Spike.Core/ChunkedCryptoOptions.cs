using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Spike.Tests")]

namespace Spike.Core;

/// <summary>
/// Constants of the locked NISKALA SPIKE container format.
/// </summary>
public static class ChunkedCryptoOptions
{
    public const string Magic = "NISPSPIK";
    public const ushort Version = 1;
    public const int ChunkSize = 4 * 1024 * 1024;
    public const int DekSize = 32;
    public const int TagSize = 16;
    public const int NonceSize = 12;
    public const int NoncePrefixSize = 4;
    public const int HeaderSize = 66;
    public const int ManifestBodyPrefixSize = 4;
    public const int ManifestHashSize = 32;
    public const int ManifestEntrySize = 8 + ManifestHashSize;
    public const int DefaultReadAheadBytes = 8 * 1024 * 1024;

    internal static ReadOnlySpan<byte> MagicBytes => "NISPSPIK"u8;
}

/// <summary>
/// Parsed plaintext header of a container. The raw bytes are kept verbatim because
/// they are the associated data of every chunk and of the manifest.
/// </summary>
internal sealed class ContainerHeader
{
    public ContainerHeader(
        byte[] rawBytes,
        Guid vaultId,
        Guid objectId,
        uint noncePrefix,
        ulong totalChunks,
        ulong plaintextLength)
    {
        RawBytes = rawBytes;
        VaultId = vaultId;
        ObjectId = objectId;
        NoncePrefix = noncePrefix;
        TotalChunks = totalChunks;
        PlaintextLength = plaintextLength;
    }

    public byte[] RawBytes { get; }

    public Guid VaultId { get; }

    public Guid ObjectId { get; }

    public uint NoncePrefix { get; }

    public ulong TotalChunks { get; }

    public ulong PlaintextLength { get; }
}

internal static class ContainerHeaderCodec
{
    public static byte[] Write(
        ObjectIdentity identity,
        uint noncePrefix,
        ulong totalChunks,
        ulong plaintextLength)
    {
        var raw = new byte[ChunkedCryptoOptions.HeaderSize];
        ChunkedCryptoOptions.MagicBytes.CopyTo(raw);

        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(8, 2), ChunkedCryptoOptions.Version);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(10, 4), ChunkedCryptoOptions.ChunkSize);
        identity.VaultId.TryWriteBytes(raw.AsSpan(14, 16));
        identity.ObjectId.TryWriteBytes(raw.AsSpan(30, 16));
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(46, 4), noncePrefix);
        BinaryPrimitives.WriteUInt64BigEndian(raw.AsSpan(50, 8), totalChunks);
        BinaryPrimitives.WriteUInt64BigEndian(raw.AsSpan(58, 8), plaintextLength);

        return raw;
    }

    public static ContainerHeader ReadFrom(Stream source)
    {
        if (source.Length < ChunkedCryptoOptions.HeaderSize)
        {
            throw new IOException("Encrypted container is truncated before the header.");
        }

        source.Position = 0;
        var raw = new byte[ChunkedCryptoOptions.HeaderSize];
        try
        {
            source.ReadExactly(raw);
        }
        catch (EndOfStreamException ex)
        {
            throw new IOException("Encrypted container header is truncated.", ex);
        }

        return Parse(raw);
    }

    public static ContainerHeader Parse(byte[] raw)
    {
        if (raw.Length != ChunkedCryptoOptions.HeaderSize)
        {
            throw new IOException("Encrypted container header has an invalid length.");
        }

        if (!raw.AsSpan(0, 8).SequenceEqual(ChunkedCryptoOptions.MagicBytes))
        {
            throw new IOException("Encrypted container magic is invalid.");
        }

        var version = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(8, 2));
        if (version != ChunkedCryptoOptions.Version)
        {
            throw new IOException($"Unsupported container version {version}.");
        }

        var chunkSize = BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(10, 4));
        if (chunkSize != ChunkedCryptoOptions.ChunkSize)
        {
            throw new IOException("Encrypted container chunk size is not supported.");
        }

        return new ContainerHeader(
            raw,
            new Guid(raw.AsSpan(14, 16)),
            new Guid(raw.AsSpan(30, 16)),
            BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(46, 4)),
            BinaryPrimitives.ReadUInt64BigEndian(raw.AsSpan(50, 8)),
            BinaryPrimitives.ReadUInt64BigEndian(raw.AsSpan(58, 8)));
    }
}
