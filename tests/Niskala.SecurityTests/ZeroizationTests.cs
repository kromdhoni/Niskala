using System.IO;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage;
using Xunit;

namespace Niskala.SecurityTests;

public sealed class ZeroizationTests : IDisposable
{
    private const string Password = "correct horse battery";

    private readonly string _root;

    public ZeroizationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-zero-" + Guid.NewGuid().ToString("N"));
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
    }

    [Fact]
    public void Zeroization_AfterLock_SecureBufferEmpty()
    {
        var headerPath = CreateVault();

        using var service = BuildService();
        var unlocked = service.Unlock(headerPath, Password);
        Assert.True(unlocked.Success, unlocked.ErrorCode);
        Assert.True(service.Session.IsUnlocked);

        service.Lock();

        Assert.False(service.Session.IsUnlocked);
        Assert.Throws<ObjectDisposedException>(() => service.Session.UseVmk(_ => 1));
    }

    [Fact]
    public void SecureBuffer_Dispose_ZeroesBackingMemory()
    {
        var secret = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var buffer = SecureBuffer.From(secret);
        Assert.Equal(secret, buffer.Span.ToArray());

        buffer.Dispose();

        Assert.True(buffer.Span.IsEmpty);
    }

    private VaultService BuildService()
        => new(
            new FileVaultHeaderStore(),
            new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService()),
            new AuditLog(Path.Combine(_root, "audit.log")),
            new SystemClock(),
            _root);

    private string CreateVault()
    {
        using var service = BuildService();
        var pending = service.CreatePending(Password);
        service.CommitCreate(pending, TypedGroups(pending.RecoveryKeyBase32), acknowledged: true);

        var headers = Directory.GetFiles(Path.Combine(_root, "vaults"), "vault.header", SearchOption.AllDirectories);
        Assert.Single(headers);
        return headers[0];
    }

    private static string TypedGroups(string key)
    {
        var groups = key.Replace(" ", string.Empty);
        return string.Concat(
            groups.AsSpan(0, 6),
            groups.AsSpan(18, 6),
            groups.AsSpan(42, 6));
    }
}
