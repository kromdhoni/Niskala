using Niskala.Storage;

namespace Niskala.UnitTests;

public sealed class VaultHeaderStoreTests
{
    [Fact]
    public void WriteAtomic_ThenRead_Roundtrip()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var directory = System.IO.Path.Combine(temp.Path, "vault");
        var path = System.IO.Path.Combine(directory, "vault.header");
        var written = TestVaultHeaders.Create();
        var expected = VaultHeaderCodecRoundtrip(written);

        store.WriteAtomic(path, written);
        var read = store.Read(path);

        Assert.True(File.Exists(path));
        Assert.Equal(expected.VaultId, read.VaultId);
        Assert.Equal(expected.HeaderVersion, read.HeaderVersion);
        Assert.Equal(expected.KdfId, read.KdfId);
        Assert.Equal(expected.KdfMemoryKiB, read.KdfMemoryKiB);
        Assert.Equal(expected.KdfIterations, read.KdfIterations);
        Assert.Equal(expected.KdfParallelism, read.KdfParallelism);
        Assert.Equal(expected.PasswordSalt, read.PasswordSalt);
        Assert.Equal(expected.RecoverySalt, read.RecoverySalt);
        Assert.Equal(expected.WrappedVmkPassword, read.WrappedVmkPassword);
        Assert.Equal(expected.WrappedVmkRecovery, read.WrappedVmkRecovery);
        Assert.Equal(expected.HeaderSha256, read.HeaderSha256);
    }

    [Fact]
    public void SecondExclusive_Throws()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var path = System.IO.Path.Combine(temp.Path, "vault.header");
        store.WriteAtomic(path, TestVaultHeaders.Create());

        using var held = store.AcquireExclusive(path);

        Assert.Throws<IOException>(() => store.AcquireExclusive(path));
    }

    [Fact]
    public void Enumerate_FindsVault()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var first = System.IO.Path.Combine(temp.Path, "alpha", "vault.header");
        var second = System.IO.Path.Combine(temp.Path, "beta", "vault.header");
        store.WriteAtomic(first, TestVaultHeaders.Create());
        store.WriteAtomic(second, TestVaultHeaders.Create());
        File.WriteAllText(System.IO.Path.Combine(temp.Path, "ignored.txt"), "not a vault");
        Directory.CreateDirectory(System.IO.Path.Combine(temp.Path, "gamma"));

        var found = store.EnumerateVaultHeaders(temp.Path);

        Assert.Equal(new[] { first, second }, found);
    }

    [Fact]
    public void Enumerate_IsCaseInsensitiveForFileName()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var upper = System.IO.Path.Combine(temp.Path, "upper", "VAULT.HEADER");
        store.WriteAtomic(upper, TestVaultHeaders.Create());

        var found = store.EnumerateVaultHeaders(temp.Path);

        Assert.Equal(new[] { upper }, found);
    }

    [Fact]
    public void Enumerate_MissingRoot_ReturnsEmpty()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var missing = System.IO.Path.Combine(temp.Path, "does-not-exist");

        Assert.Empty(store.EnumerateVaultHeaders(missing));
    }

    [Fact]
    public void WriteAtomic_NoTempFileLeft()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var directory = System.IO.Path.Combine(temp.Path, "vault");
        var path = System.IO.Path.Combine(directory, "vault.header");

        store.WriteAtomic(path, TestVaultHeaders.Create());

        var files = Directory.GetFiles(directory);
        Assert.Single(files);
        Assert.DoesNotContain(files, file => file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WriteAtomic_OntoExisting_Throws_AndLeavesNoTemp()
    {
        using var temp = new TempDirectory();
        var store = new FileVaultHeaderStore();
        var path = System.IO.Path.Combine(temp.Path, "vault.header");
        store.WriteAtomic(path, TestVaultHeaders.Create());

        Assert.Throws<IOException>(() => store.WriteAtomic(path, TestVaultHeaders.Create()));

        Assert.False(File.Exists(path + ".tmp"));
    }

    private static Niskala.Domain.Entities.VaultHeader VaultHeaderCodecRoundtrip(
        Niskala.Domain.Entities.VaultHeader header)
    {
        return Niskala.Security.KeyManagement.VaultHeaderCodec.Deserialize(
            Niskala.Security.KeyManagement.VaultHeaderCodec.Serialize(header));
    }
}
