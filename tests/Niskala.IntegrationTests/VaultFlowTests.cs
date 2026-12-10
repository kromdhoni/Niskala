using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Niskala.Application.DTOs;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;
using Niskala.Security.Encryption;
using Niskala.Security.KeyManagement;
using Niskala.Storage;

namespace Niskala.IntegrationTests;

public sealed class VaultFlowTests
{
    private const string Password = "canary-password-12345";

    [Fact]
    public void CreateCommit_Unlock_Lock_FullFlow()
    {
        using var harness = new VaultHarness();

        var pending = harness.Service.CreatePending(Password);
        var headerPath = harness.HeaderPath(pending);

        Assert.False(File.Exists(headerPath));
        harness.Service.CommitCreate(
            pending,
            VaultHarness.TypedGroups(pending.RecoveryKeyBase32),
            acknowledged: true);

        Assert.True(File.Exists(headerPath));
        Assert.True(harness.Service.Session.IsUnlocked);
        Assert.Equal(pending.Header.VaultId, harness.Service.Session.VaultId);
        Assert.Contains("vault.created", harness.ReadAudit());

        // Ownership of the VMK moved to the session; disposing the pending handle must not zero it.
        pending.Dispose();
        Assert.Equal(32, harness.Service.Session.UseVmk(vmk => vmk.ToArray()).Length);

        harness.Service.Lock();

        Assert.False(harness.Service.Session.IsUnlocked);
        Assert.Contains("vault.locked", harness.ReadAudit());

        var result = harness.Service.Unlock(headerPath, Password);

        Assert.True(result.Success);
        Assert.Null(result.ErrorCode);
        Assert.Null(result.RetryAfter);
        Assert.True(harness.Service.Session.IsUnlocked);
        Assert.Contains("auth.success", harness.ReadAudit());
    }

    [Fact]
    public void CommitWithoutAck_Throws_NoFile()
    {
        using var harness = new VaultHarness();
        var pending = harness.Service.CreatePending(Password);

        var error = Assert.Throws<InvalidOperationException>(() => harness.Service.CommitCreate(
            pending,
            VaultHarness.TypedGroups(pending.RecoveryKeyBase32),
            acknowledged: false));

        Assert.NotEmpty(error.Message);
        Assert.Empty(harness.FindHeaderFiles());
        harness.Service.CancelCreate(pending);
    }

    [Fact]
    public void CommitWrongTypedGroups_Throws_NoFile()
    {
        using var harness = new VaultHarness();
        var pending = harness.Service.CreatePending(Password);
        var groups = VaultHarness.TypedGroups(pending.RecoveryKeyBase32).Split(' ');
        groups[0] = (groups[0][0] == 'Z' ? "Y" : "Z") + groups[0].Substring(1);
        var wrong = string.Join(' ', groups);

        Assert.Throws<InvalidOperationException>(() => harness.Service.CommitCreate(
            pending,
            wrong,
            acknowledged: true));

        Assert.Empty(harness.FindHeaderFiles());
        harness.Service.CancelCreate(pending);
    }

    [Fact]
    public void CancelCreate_LeavesNoFile()
    {
        using var harness = new VaultHarness();
        var pending = harness.Service.CreatePending(Password);

        harness.Service.CancelCreate(pending);

        Assert.Empty(harness.FindHeaderFiles());
        Assert.Throws<ObjectDisposedException>(() => harness.Service.CommitCreate(
            pending,
            VaultHarness.TypedGroups(pending.RecoveryKeyBase32),
            acknowledged: true));
    }

    [Fact]
    public void CreateWriteIsAtomic_NoTempLeft()
    {
        using var harness = new VaultHarness();
        var (pending, headerPath) = harness.CreateVault();

        var directory = Path.GetDirectoryName(headerPath)!;
        var files = Directory.GetFiles(directory);

        Assert.Single(files);
        Assert.Equal("vault.header", Path.GetFileName(files[0]));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        Assert.NotNull(pending.Header);
    }

    [Fact]
    public void WrongPassword_IncrementsDelay()
    {
        using var harness = new VaultHarness();
        var (_, headerPath) = harness.CreateVault();
        harness.Service.Lock();

        var first = harness.Service.Unlock(headerPath, "wrong-password-000");
        Assert.False(first.Success);
        Assert.Equal("invalid_credentials", first.ErrorCode);
        Assert.Equal(TimeSpan.FromSeconds(1), first.RetryAfter);

        harness.Clock.Advance(first.RetryAfter!.Value);
        var second = harness.Service.Unlock(headerPath, "wrong-password-111");
        Assert.False(second.Success);
        Assert.Equal(TimeSpan.FromSeconds(2), second.RetryAfter);

        harness.Clock.Advance(second.RetryAfter!.Value);
        var third = harness.Service.Unlock(headerPath, "wrong-password-222");
        Assert.Equal(TimeSpan.FromSeconds(4), third.RetryAfter);

        harness.Clock.Advance(third.RetryAfter!.Value);
        var success = harness.Service.Unlock(headerPath, Password);
        Assert.True(success.Success);
        Assert.Null(success.RetryAfter);
    }

    [Fact]
    public void DelayActive_BlocksAttempt()
    {
        using var harness = new VaultHarness();
        var (_, headerPath) = harness.CreateVault();
        harness.Service.Lock();

        var callsBefore = harness.Kdf.CallCount;
        var failure = harness.Service.Unlock(headerPath, "wrong-password-000");

        Assert.False(failure.Success);
        Assert.Equal(callsBefore + 1, harness.Kdf.CallCount);
        Assert.True(failure.RetryAfter > TimeSpan.Zero);

        var callsAfterFailure = harness.Kdf.CallCount;
        var blocked = harness.Service.Unlock(headerPath, Password);

        Assert.False(blocked.Success);
        Assert.Equal("retry_after", blocked.ErrorCode);
        Assert.True(blocked.RetryAfter > TimeSpan.Zero);
        Assert.Equal(callsAfterFailure, harness.Kdf.CallCount);

        harness.Clock.Advance(blocked.RetryAfter!.Value);
        var unlocked = harness.Service.Unlock(headerPath, Password);

        Assert.True(unlocked.Success);
        Assert.Equal(callsAfterFailure + 1, harness.Kdf.CallCount);
    }

    [Fact]
    public void Recovery_Success_UnlocksSession()
    {
        using var harness = new VaultHarness();
        var pending = harness.Service.CreatePending(Password);
        var headerPath = harness.HeaderPath(pending);
        var recoveryKey = pending.RecoveryKeyBase32;
        harness.Service.CommitCreate(pending, VaultHarness.TypedGroups(recoveryKey), acknowledged: true);
        harness.Service.Lock();

        var formatted = string.Join(' ', Split(recoveryKey, 4));
        var result = harness.Service.Recover(headerPath, formatted);

        Assert.True(result.Success);
        Assert.Null(result.ErrorCode);
        Assert.True(harness.Service.Session.IsUnlocked);
        Assert.Contains("recovery.success", harness.ReadAudit());

        harness.Service.Lock();
        harness.Service.Dispose();
        using var verification = harness.CreateService();
        var unlocked = verification.Unlock(headerPath, Password);
        Assert.True(unlocked.Success);
    }

    [Fact]
    public void AfterLock_UseVmkThrows()
    {
        using var harness = new VaultHarness();
        harness.CreateVault();
        var session = harness.Service.Session;
        Assert.True(session.IsUnlocked);

        harness.Service.Lock();

        Assert.Throws<ObjectDisposedException>(() => session.UseVmk(vmk => vmk.Length));

        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.UseVmk(vmk => vmk.Length));
    }

    [Fact]
    public void Lock_ZeroesVmk()
    {
        using var harness = new VaultHarness();
        harness.CreateVault();
        var session = harness.Service.Session;

        var vmkField = session.GetType().GetField("_vmk", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(vmkField);
        var buffer = Assert.IsAssignableFrom<ISecureBuffer>(vmkField!.GetValue(session));
        var payloadField = buffer.GetType().GetField("_buffer", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(payloadField);
        var payload = Assert.IsType<byte[]>(payloadField!.GetValue(buffer));
        Assert.Contains(payload, value => value != 0);

        harness.Service.Lock();

        Assert.All(payload, value => Assert.Equal(0, value));
        Assert.True(vmkField.GetValue(session) is null);
        Assert.Throws<ObjectDisposedException>(() => session.UseVmk(vmk => vmk.Length));
    }

    [Fact]
    public void LockTwice_RaisesLockedOnce()
    {
        using var harness = new VaultHarness();
        harness.CreateVault();
        var count = 0;
        harness.Service.Session.Locked += (_, _) => count++;

        harness.Service.Lock();
        harness.Service.Lock();

        Assert.Equal(1, count);
    }

    [Fact]
    public void Audit_ContainsNoSecrets()
    {
        using var harness = new VaultHarness();
        var pending = harness.Service.CreatePending(Password);
        var headerPath = harness.HeaderPath(pending);
        var recoveryKey = pending.RecoveryKeyBase32;
        var typed = VaultHarness.TypedGroups(recoveryKey);
        harness.Service.CommitCreate(pending, typed, acknowledged: true);
        harness.Service.Lock();
        harness.Service.Unlock(headerPath, "wrong-password-000");
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        harness.Service.Unlock(headerPath, Password);
        harness.Service.Lock();
        harness.Service.Recover(headerPath, recoveryKey);

        var audit = harness.ReadAudit();
        var spacedKey = string.Join(' ', Split(recoveryKey, 4));

        Assert.DoesNotContain(Password, audit);
        Assert.DoesNotContain("canary-password", audit);
        Assert.DoesNotContain(recoveryKey, audit);
        Assert.DoesNotContain(recoveryKey.ToLowerInvariant(), audit);
        Assert.DoesNotContain(spacedKey, audit);
        Assert.DoesNotContain(typed, audit);
        Assert.DoesNotContain(harness.Temp.Root, audit);
        Assert.True(harness.Audit.VerifyChain());
    }

    [Fact]
    public void SecondProcessExclusive_Throws()
    {
        using var harness = new VaultHarness();
        var (_, headerPath) = harness.CreateVault();

        Assert.Throws<IOException>(() => harness.Store.AcquireExclusive(headerPath));

        using var second = harness.CreateService();
        var result = second.Unlock(headerPath, Password);

        Assert.False(result.Success);
        Assert.Equal("vault_in_use", result.ErrorCode);
        Assert.Null(result.RetryAfter);

        harness.Service.Lock();
        using var released = harness.Store.AcquireExclusive(headerPath);
        Assert.NotNull(released);
    }

    [Fact]
    public void Unlock_AcquireExclusiveFails_ReturnsVaultInUse()
    {
        using var harness = new VaultHarness();
        var (_, headerPath) = harness.CreateVault();
        harness.Service.Lock();

        using var service = harness.CreateServiceWithStore(new AcquireFailingStore(harness.Store));
        var result = service.Unlock(headerPath, Password);

        Assert.False(result.Success);
        Assert.Equal("vault_in_use", result.ErrorCode);
        Assert.Null(result.RetryAfter);
        Assert.False(service.Session.IsUnlocked);
    }

    [Fact]
    public void Commit_AcquireExclusiveFails_ThrowsButKeepsUsableVault()
    {
        using var temp = new P4TempDirectory();
        var clock = new FakeClock(VaultHarness.StartUtc);
        var kdf = new CountingKeyDerivation();
        var inner = new FileVaultHeaderStore();
        var store = new AcquireFailingStore(inner);
        var audit = new AuditLog(temp.AuditPath, clock);
        using var service = new VaultService(
            store,
            new VaultKeyManager(kdf, new AesGcmCryptoService()),
            audit,
            clock,
            temp.Root);

        var pending = service.CreatePending(Password);
        var error = Assert.Throws<InvalidOperationException>(() => service.CommitCreate(
            pending,
            VaultHarness.TypedGroups(pending.RecoveryKeyBase32),
            acknowledged: true));

        Assert.IsType<IOException>(error.InnerException);

        // The header is complete and holds the only wrapped VMK: a transient lock must not
        // destroy the vault the user just acknowledged.
        var headerPath = Assert.Single(inner.EnumerateVaultHeaders(Path.Combine(temp.Root, "vaults")));
        service.CancelCreate(pending);

        using var reopened = new VaultService(
            inner,
            new VaultKeyManager(kdf, new AesGcmCryptoService()),
            audit,
            clock,
            temp.Root);
        var result = reopened.Unlock(headerPath, Password);

        Assert.True(result.Success, result.ErrorCode);
        Assert.True(reopened.Session.IsUnlocked);
    }

    [Fact]
    public void CreatePending_WeakPassword_Throws()
    {
        using var harness = new VaultHarness();

        Assert.Throws<ArgumentException>(() => harness.Service.CreatePending("short"));
        Assert.Empty(harness.FindHeaderFiles());
    }

    private static IEnumerable<string> Split(string value, int size)
    {
        for (var index = 0; index < value.Length; index += size)
        {
            yield return value.Substring(index, Math.Min(size, value.Length - index));
        }
    }

    private sealed class VaultHarness : IDisposable
    {
        public static readonly DateTime StartUtc = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

        private readonly VaultKeyManager _keys;

        public VaultHarness()
        {
            Temp = new P4TempDirectory();
            Clock = new FakeClock(StartUtc);
            Kdf = new CountingKeyDerivation();
            Store = new FileVaultHeaderStore();
            Audit = new AuditLog(Temp.AuditPath, Clock);
            _keys = new VaultKeyManager(Kdf, new AesGcmCryptoService());
            Service = new VaultService(Store, _keys, Audit, Clock, Temp.Root);
        }

        public P4TempDirectory Temp { get; }

        public FakeClock Clock { get; }

        public CountingKeyDerivation Kdf { get; }

        public FileVaultHeaderStore Store { get; }

        public AuditLog Audit { get; }

        public VaultService Service { get; }

        public VaultService CreateService()
        {
            return CreateServiceWithStore(Store);
        }

        public VaultService CreateServiceWithStore(IVaultHeaderStore store)
        {
            return new VaultService(
                store,
                _keys,
                new AuditLog(Temp.AuditPath, Clock),
                Clock,
                Temp.Root);
        }

        public string HeaderPath(PendingVault pending)
        {
            return Path.Combine(Temp.Root, "vaults", pending.Header.VaultId.ToString("D"), "vault.header");
        }

        public (PendingVault Pending, string HeaderPath) CreateVault()
        {
            var pending = Service.CreatePending(Password);
            var path = HeaderPath(pending);
            Service.CommitCreate(pending, TypedGroups(pending.RecoveryKeyBase32), acknowledged: true);
            return (pending, path);
        }

        public IReadOnlyList<string> FindHeaderFiles()
        {
            return Directory.GetFiles(Temp.Root, "vault.header", SearchOption.AllDirectories);
        }

        public string ReadAudit()
        {
            return File.Exists(Temp.AuditPath) ? File.ReadAllText(Temp.AuditPath) : string.Empty;
        }

        public void Dispose()
        {
            Service.Dispose();
            Temp.Dispose();
        }

        public static string TypedGroups(string recoveryKeyBase32)
        {
            var normalized = new string(recoveryKeyBase32
                .Where(char.IsLetterOrDigit)
                .Select(char.ToUpperInvariant)
                .ToArray());

            return string.Join(
                ' ',
                normalized.Substring(0, 6),
                normalized.Substring(18, 6),
                normalized.Substring(42, 6));
        }
    }

    private sealed class P4TempDirectory : IDisposable
    {
        public P4TempDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "niskala-p4-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string AuditPath => Path.Combine(Root, "audit.log");

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FakeClock : IClock
    {
        public FakeClock(DateTime utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTime UtcNow { get; set; }

        public void Advance(TimeSpan delta)
        {
            UtcNow += delta;
        }
    }

    private sealed class CountingKeyDerivation : IKeyDerivation
    {
        private int _calls;

        public int CallCount => Volatile.Read(ref _calls);

        public byte[] DeriveKey(string password, byte[] salt, uint memoryKiB, uint iterations, uint parallelism)
        {
            Interlocked.Increment(ref _calls);

            var passwordBytes = Encoding.UTF8.GetBytes(password);
            var material = new byte[passwordBytes.Length + salt.Length];
            passwordBytes.CopyTo(material, 0);
            salt.CopyTo(material, passwordBytes.Length);
            return SHA256.HashData(material);
        }
    }

    private sealed class AcquireFailingStore : IVaultHeaderStore
    {
        private readonly IVaultHeaderStore _inner;

        public AcquireFailingStore(IVaultHeaderStore inner)
        {
            _inner = inner;
        }

        public VaultHeader Read(string path) => _inner.Read(path);

        public void WriteAtomic(string path, VaultHeader header, bool overwrite = false) => _inner.WriteAtomic(path, header, overwrite);

        public IDisposable AcquireExclusive(string path) =>
            throw new IOException("The vault header is held by another process.");

        public IReadOnlyList<string> EnumerateVaultHeaders(string root) => _inner.EnumerateVaultHeaders(root);
    }
}
