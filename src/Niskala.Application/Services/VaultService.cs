using System.Security.Cryptography;
using Niskala.Application.DTOs;
using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;
using Niskala.Domain.Enums;
using Niskala.Security.Authentication;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;

namespace Niskala.Application.Services;

/// <summary>
/// Application use cases for creating, unlocking, recovering, and locking a single vault.
/// Two-stage create flow: <see cref="CreatePending"/> builds key material in memory without
/// touching disk; <see cref="CommitCreate"/> writes the header atomically and attaches the
/// session; <see cref="CancelCreate"/> zeroes any pending key material.
/// Holds the header file exclusively for the whole unlocked session.
/// </summary>
public sealed class VaultService : IDisposable
{
    private const int MinimumPasswordLength = 12;
    private const int RecoveryGroupSize = 6;
    private static readonly int[] RequestedRecoveryGroups = { 0, 3, 7 };

    private readonly IVaultHeaderStore _store;
    private readonly VaultKeyManager _keys;
    private readonly IAuditLog _audit;
    private readonly IClock _clock;
    private readonly string _vaultRoot;
    private readonly ProgressiveDelayPolicy _delay;
    private readonly VaultSession _session;
    private bool _disposed;

    public VaultService(
        IVaultHeaderStore store,
        VaultKeyManager keys,
        IAuditLog audit,
        IClock clock,
        string vaultRoot)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);

        if (string.IsNullOrWhiteSpace(vaultRoot))
        {
            throw new ArgumentException("Vault root must not be empty.", nameof(vaultRoot));
        }

        _store = store;
        _keys = keys;
        _audit = audit;
        _clock = clock;
        _vaultRoot = Path.GetFullPath(vaultRoot);
        _delay = new ProgressiveDelayPolicy(clock);
        _session = new VaultSession();
    }

    public IVaultSession Session => _session;

    /// <summary>
    /// Stage 1 of vault creation: generates VMK, salts, KEKs, wraps the VMK under both
    /// credentials, and builds the header in memory. No file is written to disk.
    /// The returned <see cref="PendingVault"/> owns the VMK until
    /// <see cref="CommitCreate"/> transfers it to the session or <see cref="CancelCreate"/>
    /// zeroes it.
    /// </summary>
    public PendingVault CreatePending(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (password.Length < MinimumPasswordLength)
        {
            throw new ArgumentException(
                $"Password must be at least {MinimumPasswordLength} characters.", nameof(password));
        }

        var settings = new VaultCreationOptions();
        var vaultId = Guid.NewGuid();
        var passwordSalt = RandomNumberGenerator.GetBytes(32);
        var recoverySalt = RandomNumberGenerator.GetBytes(32);
        var vmk = RandomNumberGenerator.GetBytes(32);
        var recoveryKey = RecoveryKeyCodec.Generate();

        byte[]? passwordKek = null;
        byte[]? recoveryKek = null;

        try
        {
            passwordKek = _keys.DeriveKey(
                password,
                passwordSalt,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism);

            var recoveryKeyBase32 = RecoveryKeyCodec.Encode(recoveryKey);
            recoveryKek = _keys.DeriveKey(
                recoveryKeyBase32,
                recoverySalt,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism);

            var draft = new VaultHeader(
                vaultId,
                VaultHeaderCodec.CurrentVersion,
                VaultHeaderCodec.CurrentKdfId,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism,
                passwordSalt,
                recoverySalt,
                Array.Empty<byte>(),
                Array.Empty<byte>(),
                Array.Empty<byte>());

            var prefix = VaultHeaderCodec.HeaderPrefix(draft);

            var wrappedPassword = _keys.WrapVmk(passwordKek, vmk, prefix, "vmk:password");
            var wrappedRecovery = _keys.WrapVmk(recoveryKek, vmk, prefix, "vmk:recovery");

            var header = new VaultHeader(
                vaultId,
                VaultHeaderCodec.CurrentVersion,
                VaultHeaderCodec.CurrentKdfId,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism,
                passwordSalt,
                recoverySalt,
                wrappedPassword,
                wrappedRecovery,
                Array.Empty<byte>());

            var secureVmk = SecureBuffer.From(vmk);
            return new PendingVault(header, recoveryKeyBase32, secureVmk);
        }
        finally
        {
            if (passwordKek is not null)
            {
                CryptographicOperations.ZeroMemory(passwordKek);
            }

            if (recoveryKek is not null)
            {
                CryptographicOperations.ZeroMemory(recoveryKek);
            }
        }
    }

    /// <summary>
    /// Stage 2 of vault creation: verifies the user typed the recovery key correctly,
    /// writes the header atomically, and transfers the VMK and exclusive header handle
    /// to the session. After this call, <see cref="PendingVault.Dispose"/> no longer
    /// zeroes the VMK (ownership has moved to the session).
    /// </summary>
    /// <exception cref="InvalidOperationException">Not acknowledged, wrong typed key,
    /// or the header file is held by another process.</exception>
    /// <exception cref="ObjectDisposedException">The pending vault was already cancelled.</exception>
    public void CommitCreate(PendingVault pending, string typedRecoveryKey, bool acknowledged)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentNullException.ThrowIfNull(typedRecoveryKey);

        if (!acknowledged)
        {
            throw new InvalidOperationException("Recovery key acknowledgement is required.");
        }

        if (!pending.HasKey)
        {
            throw new ObjectDisposedException(nameof(PendingVault));
        }

        var normalizedTyped = new string(
            typedRecoveryKey.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

        // The user types only the requested groups (indices 0, 3, 7, each 6 chars).
        var expected = string.Concat(
            pending.RecoveryKeyBase32.AsSpan(0, 6),
            pending.RecoveryKeyBase32.AsSpan(18, 6),
            pending.RecoveryKeyBase32.AsSpan(42, 6));

        if (!normalizedTyped.Equals(expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Typed recovery key does not match the displayed key.");
        }

        var headerPath = Path.Combine(
            _vaultRoot, "vaults", pending.Header.VaultId.ToString("D"), "vault.header");

        // Write the header first (creates the file and its directory), then acquire
        // exclusive access to the now-existing file.
        _store.WriteAtomic(headerPath, pending.Header);

        IDisposable exclusiveHandle;
        try
        {
            exclusiveHandle = _store.AcquireExclusive(headerPath);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                "The vault header is held by another process.", ex);
        }

        ISecureBuffer? vmk = null;
        var attached = false;

        try
        {
            vmk = pending.TakeVmk();

            _session.Attach(vmk, pending.Header.VaultId, exclusiveHandle);
            attached = true;
            vmk = null;

            _delay.RecordSuccess();
            _audit.Append(
                AuditEventType.VaultCreated,
                $"vault={pending.Header.VaultId:D}");
        }
        catch
        {
            if (!attached)
            {
                exclusiveHandle.Dispose();
            }
            throw;
        }
        finally
        {
            vmk?.Dispose();
        }
    }

    /// <summary>
    /// Cancels a pending vault creation, zeroing the VMK buffer. After this call,
    /// <see cref="CommitCreate"/> throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void CancelCreate(PendingVault pending)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(pending);
        pending.Dispose();
    }

    public UnlockResult Unlock(string headerPath, string password)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(headerPath);
        ArgumentNullException.ThrowIfNull(password);

        return Authenticate(
            headerPath,
            header => _keys.UnlockWithPassword(header, password),
            AuditEventType.AuthSuccess,
            "password");
    }

    public UnlockResult Recover(string headerPath, string recoveryKeyBase32)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(headerPath);
        ArgumentNullException.ThrowIfNull(recoveryKeyBase32);

        return Authenticate(
            headerPath,
            header => _keys.UnlockWithRecoveryKey(header, recoveryKeyBase32),
            AuditEventType.RecoveryUsed,
            "recovery");
    }

    /// <summary>
    /// Replaces the vault password without re-encrypting media. The VMK is re-wrapped
    /// with a KEK derived from the new password using the header's existing KDF parameters.
    /// </summary>
    public UnlockResult ChangePassword(string oldPassword, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(oldPassword);
        ArgumentNullException.ThrowIfNull(newPassword);

        var remaining = _delay.RemainingDelay(_clock.UtcNow);
        if (remaining > TimeSpan.Zero)
        {
            return UnlockResult.Failed(UnlockResult.RetryAfterCode, remaining);
        }

        var headerPath = Path.Combine(_vaultRoot, "vault.header");
        VaultHeader header;
        try
        {
            header = _store.Read(headerPath);
        }
        catch (Exception)
        {
            return UnlockResult.Failed(UnlockResult.InvalidFormat);
        }

        ISecureBuffer? vmk = null;
        try
        {
            vmk = _keys.UnlockWithPassword(header, oldPassword);
        }
        catch (CryptographicException)
        {
            _delay.RecordFailure();
            var retryAfter = _delay.RemainingDelay(_clock.UtcNow);
            _audit.Append(
                AuditEventType.AuthFailure,
                $"vault={header.VaultId:D}; method=change_password");
            return UnlockResult.Failed(UnlockResult.InvalidCredentials, retryAfter);
        }

        try
        {
            var newKek = _keys.DeriveKey(
                newPassword,
                header.PasswordSalt,
                header.KdfMemoryKiB,
                header.KdfIterations,
                header.KdfParallelism);

            var prefix = VaultHeaderCodec.HeaderPrefix(header);
            var newWrappedVmk = _keys.WrapVmk(
                newKek,
                vmk.Span,
                prefix,
                "vmk:password");

            var newHeader = header with
            {
                WrappedVmkPassword = newWrappedVmk
            };

            _store.WriteAtomic(headerPath, newHeader, overwrite: true);

            _delay.RecordSuccess();
            _audit.Append(
                AuditEventType.AuthSuccess,
                $"vault={header.VaultId:D}; method=change_password");

            return UnlockResult.Unlocked();
        }
        catch
        {
            _delay.RecordFailure();
            var retryAfter = _delay.RemainingDelay(_clock.UtcNow);
            return UnlockResult.Failed(UnlockResult.InvalidCredentials, retryAfter);
        }
        finally
        {
            vmk?.Dispose();
        }
    }

    private UnlockResult Authenticate(
        string headerPath,
        Func<VaultHeader, ISecureBuffer> unlock,
        AuditEventType successEvent,
        string method)
    {
        if (_session.IsUnlocked)
        {
            return UnlockResult.Failed(UnlockResult.VaultInUse);
        }

        var remaining = _delay.RemainingDelay(_clock.UtcNow);
        if (remaining > TimeSpan.Zero)
        {
            return UnlockResult.Failed(UnlockResult.RetryAfterCode, remaining);
        }

        VaultHeader header;
        try
        {
            header = _store.Read(headerPath);
        }
        catch (IOException)
        {
            return UnlockResult.Failed(
                File.Exists(headerPath)
                    ? UnlockResult.VaultInUse
                    : UnlockResult.InvalidFormat);
        }
        catch (Exception)
        {
            return UnlockResult.Failed(UnlockResult.InvalidFormat);
        }

        IDisposable exclusiveHandle;
        try
        {
            exclusiveHandle = _store.AcquireExclusive(headerPath);
        }
        catch (IOException)
        {
            return UnlockResult.Failed(UnlockResult.VaultInUse);
        }

        ISecureBuffer? vmk = null;
        var attached = false;

        try
        {
            vmk = unlock(header);

            _session.Attach(vmk, header.VaultId, exclusiveHandle);
            attached = true;
            vmk = null;

            _delay.RecordSuccess();
            _audit.Append(
                successEvent,
                $"vault={header.VaultId:D}; method={method}");

            return UnlockResult.Unlocked();
        }
        catch (CryptographicException)
        {
            _delay.RecordFailure();
            var retryAfter = _delay.RemainingDelay(_clock.UtcNow);
            _audit.Append(
                AuditEventType.AuthFailure,
                $"vault={header.VaultId:D}; method={method}");
            return UnlockResult.Failed(UnlockResult.InvalidCredentials, retryAfter);
        }
        catch (FormatException)
        {
            return UnlockResult.Failed(UnlockResult.InvalidFormat);
        }
        finally
        {
            vmk?.Dispose();

            if (!attached)
            {
                exclusiveHandle.Dispose();
            }
        }
    }

    public void Lock()
    {
        ThrowIfDisposed();

        if (!_session.IsUnlocked)
        {
            return;
        }

        var vaultId = _session.VaultId;
        _session.Lock();

        _audit.Append(AuditEventType.VaultLocked, $"vault={vaultId:D}");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Dispose();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
