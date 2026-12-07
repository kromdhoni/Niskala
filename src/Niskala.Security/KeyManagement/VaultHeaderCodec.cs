using System.Buffers.Binary;
using System.Security.Cryptography;
using Niskala.Domain.Entities;

namespace Niskala.Security.KeyManagement;

/// <summary>
/// Binary v1 vault header codec (little-endian, fixed 260-byte layout).
/// </summary>
public static class VaultHeaderCodec
{
    public const int HeaderSize = 260;
    public const int PrefixSize = 108;
    public const int SaltSize = 32;
    public const int WrapSize = 60;
    public const int WrappedKeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const uint CurrentVersion = 1;
    public const uint CurrentKdfId = 1;

    private const int VersionOffset = 8;
    private const int VaultIdOffset = 12;
    private const int KdfIdOffset = 28;
    private const int KdfMemoryOffset = 32;
    private const int KdfIterationsOffset = 36;
    private const int KdfParallelismOffset = 40;
    private const int PasswordSaltOffset = 44;
    private const int RecoverySaltOffset = 76;
    private const int WrappedPasswordOffset = 108;
    private const int WrappedRecoveryOffset = 168;
    private const int ChecksumOffset = 228;

    private const uint MinMemoryKiB = 1024;
    private const uint MaxMemoryKiB = 1024 * 1024;
    private const uint MinIterations = 1;
    private const uint MaxIterations = 10;
    private const uint MinParallelism = 1;
    private const uint MaxParallelism = 8;

    private static readonly byte[] Magic = "NISKVLT1"u8.ToArray();

    /// <summary>
    /// Serializes <paramref name="header"/> into the 260-byte v1 representation, computing the trailing SHA-256.
    /// </summary>
    public static byte[] Serialize(VaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);

        var bytes = new byte[HeaderSize];
        WritePrefix(bytes, header);
        WriteWrap(bytes.AsSpan(WrappedPasswordOffset, WrapSize), header.WrappedVmkPassword);
        WriteWrap(bytes.AsSpan(WrappedRecoveryOffset, WrapSize), header.WrappedVmkRecovery);

        var checksum = SHA256.HashData(bytes.AsSpan(0, ChecksumOffset));
        checksum.AsSpan().CopyTo(bytes.AsSpan(ChecksumOffset, SaltSize));
        return bytes;
    }

    /// <summary>
    /// Parses and validates a 260-byte v1 header.
    /// </summary>
    /// <exception cref="FormatException">The bytes are not a valid v1 header.</exception>
    public static VaultHeader Deserialize(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != HeaderSize)
        {
            throw new FormatException($"Vault header must be exactly {HeaderSize} bytes.");
        }

        if (!bytes[..Magic.Length].SequenceEqual(Magic))
        {
            throw new FormatException("Vault header magic is invalid.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(VersionOffset, 4));
        if (version != CurrentVersion)
        {
            throw new FormatException("Vault header version is not supported.");
        }

        var kdfId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(KdfIdOffset, 4));
        if (kdfId != CurrentKdfId)
        {
            throw new FormatException("Vault header KDF identifier is not supported.");
        }

        var header = new VaultHeader(
            new Guid(bytes.Slice(VaultIdOffset, 16)),
            version,
            kdfId,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(KdfMemoryOffset, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(KdfIterationsOffset, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(KdfParallelismOffset, 4)),
            bytes.Slice(PasswordSaltOffset, SaltSize).ToArray(),
            bytes.Slice(RecoverySaltOffset, SaltSize).ToArray(),
            bytes.Slice(WrappedPasswordOffset, WrapSize).ToArray(),
            bytes.Slice(WrappedRecoveryOffset, WrapSize).ToArray(),
            bytes.Slice(ChecksumOffset, SaltSize).ToArray());

        Validate(header);
        return header;
    }

    /// <summary>
    /// Returns byte 0 through the end of <c>recoverySalt</c> (108 bytes), the AAD prefix for both key wraps.
    /// </summary>
    public static byte[] HeaderPrefix(VaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);

        var prefix = new byte[PrefixSize];
        WritePrefix(prefix, header);
        return prefix;
    }

    /// <summary>
    /// Validates every structural field, the KDF bounds, and the header checksum.
    /// </summary>
    /// <exception cref="FormatException">A field or the checksum is invalid.</exception>
    public static void Validate(VaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);

        if (header.HeaderVersion != CurrentVersion)
        {
            throw new FormatException("Vault header version is not supported.");
        }

        if (header.KdfId != CurrentKdfId)
        {
            throw new FormatException("Vault header KDF identifier is not supported.");
        }

        if (header.KdfMemoryKiB is < MinMemoryKiB or > MaxMemoryKiB)
        {
            throw new FormatException(
                $"Vault header KDF memory must be between {MinMemoryKiB} and {MaxMemoryKiB} KiB.");
        }

        if (header.KdfIterations is < MinIterations or > MaxIterations)
        {
            throw new FormatException(
                $"Vault header KDF iterations must be between {MinIterations} and {MaxIterations}.");
        }

        if (header.KdfParallelism is < MinParallelism or > MaxParallelism)
        {
            throw new FormatException(
                $"Vault header KDF parallelism must be between {MinParallelism} and {MaxParallelism}.");
        }

        ValidateSalt(header.PasswordSalt, "password salt");
        ValidateSalt(header.RecoverySalt, "recovery salt");
        ValidateWrap(header.WrappedVmkPassword, "password wrap");
        ValidateWrap(header.WrappedVmkRecovery, "recovery wrap");

        if (header.HeaderSha256 is null ||
            header.HeaderSha256.Length != SaltSize ||
            !CryptographicOperations.FixedTimeEquals(ComputeChecksum(header), header.HeaderSha256))
        {
            throw new FormatException("Vault header checksum does not match.");
        }
    }

    private static void WritePrefix(Span<byte> destination, VaultHeader header)
    {
        Magic.AsSpan().CopyTo(destination);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(VersionOffset, 4), header.HeaderVersion);
        header.VaultId.ToByteArray().AsSpan().CopyTo(destination.Slice(VaultIdOffset, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(KdfIdOffset, 4), header.KdfId);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(KdfMemoryOffset, 4), header.KdfMemoryKiB);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(KdfIterationsOffset, 4), header.KdfIterations);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(KdfParallelismOffset, 4), header.KdfParallelism);
        ValidateSalt(header.PasswordSalt, "password salt")
            .AsSpan()
            .CopyTo(destination.Slice(PasswordSaltOffset, SaltSize));
        ValidateSalt(header.RecoverySalt, "recovery salt")
            .AsSpan()
            .CopyTo(destination.Slice(RecoverySaltOffset, SaltSize));
    }

    private static byte[] ComputeChecksum(VaultHeader header)
    {
        var bytes = new byte[ChecksumOffset];
        WritePrefix(bytes, header);
        WriteWrap(bytes.AsSpan(WrappedPasswordOffset, WrapSize), header.WrappedVmkPassword);
        WriteWrap(bytes.AsSpan(WrappedRecoveryOffset, WrapSize), header.WrappedVmkRecovery);
        return SHA256.HashData(bytes);
    }

    private static byte[] ValidateSalt(byte[] salt, string name)
    {
        if (salt is null || salt.Length != SaltSize)
        {
            throw new FormatException($"Vault header {name} must be {SaltSize} bytes.");
        }

        return salt;
    }

    private static void ValidateWrap(byte[] wrap, string name)
    {
        if (wrap is null || wrap.Length != WrapSize)
        {
            throw new FormatException($"Vault header {name} must be {WrapSize} bytes.");
        }

        // A wrap is nonce(12) || ciphertext(32) || tag(16); the 32-byte key length is implicit.
        var ciphertextLength = wrap.Length - NonceSize - TagSize;
        if (ciphertextLength != WrappedKeySize)
        {
            throw new FormatException($"Vault header {name} must wrap a {WrappedKeySize}-byte key.");
        }
    }

    private static void WriteWrap(Span<byte> destination, byte[] wrap)
    {
        if (wrap is null || wrap.Length != WrapSize)
        {
            throw new FormatException($"Wrapped key must be {WrapSize} bytes.");
        }

        wrap.AsSpan().CopyTo(destination);
    }
}
