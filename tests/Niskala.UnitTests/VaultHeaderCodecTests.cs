using System.Security.Cryptography;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;

namespace Niskala.UnitTests;

public sealed class VaultHeaderCodecTests
{
    private static readonly VaultCreationOptions FastOptions =
        new(KdfMemoryKiB: 4096, KdfIterations: 1, KdfParallelism: 1);

    [Fact]
    public void Serialize_Deserialize_Roundtrip()
    {
        var header = TestVaultHeaders.Create();

        var bytes = VaultHeaderCodec.Serialize(header);
        var parsed = VaultHeaderCodec.Deserialize(bytes);

        Assert.Equal(260, bytes.Length);
        Assert.Equal(header.VaultId, parsed.VaultId);
        Assert.Equal(header.HeaderVersion, parsed.HeaderVersion);
        Assert.Equal(header.KdfId, parsed.KdfId);
        Assert.Equal(header.KdfMemoryKiB, parsed.KdfMemoryKiB);
        Assert.Equal(header.KdfIterations, parsed.KdfIterations);
        Assert.Equal(header.KdfParallelism, parsed.KdfParallelism);
        Assert.Equal(header.PasswordSalt, parsed.PasswordSalt);
        Assert.Equal(header.RecoverySalt, parsed.RecoverySalt);
        Assert.Equal(header.WrappedVmkPassword, parsed.WrappedVmkPassword);
        Assert.Equal(header.WrappedVmkRecovery, parsed.WrappedVmkRecovery);
        Assert.Equal(32, parsed.HeaderSha256.Length);
    }

    [Fact]
    public void HeaderPrefix_Is108Bytes()
    {
        var header = TestVaultHeaders.Create();

        var prefix = VaultHeaderCodec.HeaderPrefix(header);
        var serialized = VaultHeaderCodec.Serialize(header);

        Assert.Equal(108, prefix.Length);
        Assert.Equal(prefix, serialized.AsSpan(0, 108).ToArray());
    }

    [Fact]
    public void TamperedSalt_ChecksumFails()
    {
        var bytes = VaultHeaderCodec.Serialize(TestVaultHeaders.Create());
        bytes[44] ^= 0xFF;

        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(bytes));
    }

    [Fact]
    public void TamperedChecksum_Fails()
    {
        var bytes = VaultHeaderCodec.Serialize(TestVaultHeaders.Create());
        bytes[228] ^= 0xFF;

        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(bytes));
    }

    [Fact]
    public void WrongLength_Throws()
    {
        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(new byte[259]));
        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(new byte[261]));
    }

    [Fact]
    public void WrongMagic_Throws()
    {
        var bytes = VaultHeaderCodec.Serialize(TestVaultHeaders.Create());
        bytes[0] ^= 0xFF;

        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(bytes));
    }

    [Fact]
    public void TamperedWrap_AuthFails()
    {
        var manager = CreateManager();
        var created = manager.Create("correct horse battery staple", FastOptions);
        using var createdVmk = created.Vmk;

        var tamperedWrap = created.Header.WrappedVmkPassword.ToArray();
        tamperedWrap[20] ^= 0xFF;
        var tamperedHeader = created.Header with { WrappedVmkPassword = tamperedWrap };
        var parsed = VaultHeaderCodec.Deserialize(VaultHeaderCodec.Serialize(tamperedHeader));

        Assert.Throws<CryptographicException>(
            () => manager.UnlockWithPassword(parsed, "correct horse battery staple"));
    }

    [Fact]
    public void SwapWraps_FailsAuth()
    {
        var manager = CreateManager();
        var created = manager.Create("correct horse battery staple", FastOptions);
        using var createdVmk = created.Vmk;

        var swapped = created.Header with
        {
            WrappedVmkPassword = created.Header.WrappedVmkRecovery,
            WrappedVmkRecovery = created.Header.WrappedVmkPassword,
        };
        var parsed = VaultHeaderCodec.Deserialize(VaultHeaderCodec.Serialize(swapped));

        Assert.Throws<CryptographicException>(
            () => manager.UnlockWithPassword(parsed, "correct horse battery staple"));
        Assert.Throws<CryptographicException>(
            () => manager.UnlockWithRecoveryKey(parsed, created.RecoveryKeyBase32));
    }

    private static VaultKeyManager CreateManager()
    {
        return new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
    }
}
