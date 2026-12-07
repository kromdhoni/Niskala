using System.Security.Cryptography;
using Niskala.Domain.Entities;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;

namespace Niskala.UnitTests;

public sealed class VaultKeyManagerTests
{
    private const string Password = "correct horse battery staple";
    private static readonly VaultCreationOptions FastOptions =
        new(KdfMemoryKiB: 4096, KdfIterations: 1, KdfParallelism: 1);

    [Fact]
    public void Create_UnlockWithPassword_ReturnsSameVmk()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var createdVmk = created.Vmk;
        using var unlocked = manager.UnlockWithPassword(created.Header, Password);

        Assert.Equal(32, createdVmk.Span.Length);
        Assert.Equal(createdVmk.Copy(), unlocked.Copy());
    }

    [Fact]
    public void WrongPassword_Throws()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var createdVmk = created.Vmk;

        Assert.Throws<CryptographicException>(
            () => manager.UnlockWithPassword(created.Header, "not the password"));
    }

    [Fact]
    public void RecoveryKey_Roundtrip()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var createdVmk = created.Vmk;
        using var viaPassword = manager.UnlockWithPassword(created.Header, Password);
        using var viaRecovery = manager.UnlockWithRecoveryKey(created.Header, created.RecoveryKeyBase32);

        Assert.Equal(52, created.RecoveryKeyBase32.Length);
        Assert.Equal(createdVmk.Copy(), viaPassword.Copy());
        Assert.Equal(createdVmk.Copy(), viaRecovery.Copy());
        Assert.Equal(viaPassword.Copy(), viaRecovery.Copy());
    }

    [Fact]
    public void RecoveryKey_Wrong_Throws()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var createdVmk = created.Vmk;
        var wrongRecoveryKey = RecoveryKeyCodec.Encode(RecoveryKeyCodec.Generate());

        Assert.Throws<CryptographicException>(
            () => manager.UnlockWithRecoveryKey(created.Header, wrongRecoveryKey));
    }

    [Fact]
    public void KdfBounds_RejectOutOfRange()
    {
        var header = TestVaultHeaders.Create() with { KdfMemoryKiB = 2_097_152 };
        var bytes = VaultHeaderCodec.Serialize(header);

        Assert.Throws<FormatException>(() => VaultHeaderCodec.Deserialize(bytes));
    }

    [Theory]
    [InlineData(1023u, 1u, 1u)]
    [InlineData(1_048_577u, 1u, 1u)]
    [InlineData(4096u, 0u, 1u)]
    [InlineData(4096u, 11u, 1u)]
    [InlineData(4096u, 1u, 0u)]
    [InlineData(4096u, 1u, 9u)]
    public void KdfParameters_OutOfRange_Throw(uint memoryKiB, uint iterations, uint parallelism)
    {
        var header = TestVaultHeaders.Create() with
        {
            KdfMemoryKiB = memoryKiB,
            KdfIterations = iterations,
            KdfParallelism = parallelism,
        };

        Assert.Throws<FormatException>(() => VaultKeyManagerTestsHelpers.Validate(header));
    }

    [Fact]
    public void KdfParameters_AtBounds_AreAccepted()
    {
        var header = TestVaultHeaders.Create(
            kdfMemoryKiB: 1024,
            kdfIterations: 10,
            kdfParallelism: 8);

        VaultKeyManagerTestsHelpers.Validate(header);
    }

    [Fact]
    public void WrapDek_UnwrapDek_Roundtrip()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var vmk = created.Vmk;
        var objectId = Guid.NewGuid();
        var dek = RandomNumberGenerator.GetBytes(32);

        var wrapped = manager.WrapDek(vmk, objectId, dek, out var nonce);
        var unwrapped = manager.UnwrapDek(vmk, objectId, nonce, wrapped);

        Assert.Equal(12, nonce.Length);
        Assert.Equal(48, wrapped.Length);
        Assert.Equal(dek, unwrapped);
    }

    [Fact]
    public void UnwrapDek_Tampered_Throws()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var vmk = created.Vmk;
        var objectId = Guid.NewGuid();
        var dek = RandomNumberGenerator.GetBytes(32);
        var wrapped = manager.WrapDek(vmk, objectId, dek, out var nonce);
        wrapped[0] ^= 0xFF;

        Assert.Throws<CryptographicException>(
            () => manager.UnwrapDek(vmk, objectId, nonce, wrapped));
    }

    [Fact]
    public void UnwrapDek_WrongObjectId_Throws()
    {
        var manager = CreateManager();
        var created = manager.Create(Password, FastOptions);
        using var vmk = created.Vmk;
        var dek = RandomNumberGenerator.GetBytes(32);
        var wrapped = manager.WrapDek(vmk, Guid.NewGuid(), dek, out var nonce);

        Assert.Throws<CryptographicException>(
            () => manager.UnwrapDek(vmk, Guid.NewGuid(), nonce, wrapped));
    }

    private static VaultKeyManager CreateManager()
    {
        return new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
    }

    private static class VaultKeyManagerTestsHelpers
    {
        public static void Validate(VaultHeader header)
        {
            // The codec exposes the same validation used before unlock.
            VaultHeaderCodec.Validate(header);
        }
    }
}
