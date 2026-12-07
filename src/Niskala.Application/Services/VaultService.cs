using System.Security.Cryptography;
using System.Text;
using Niskala.Application.DTOs;
using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;
using Niskala.Domain.Enums;
using Niskala.Security.Authentication;
using Niskala.Security.KeyManagement;

namespace Niskala.Application.Services;

/// <summary>
/// Application use cases for creating, unlocking, recovering, and locking a single vault.
/// Holds the header file exclusively for the whole unlocked session.
/// </summary>
public sealed class VaultService : IDisposable
{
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
    /// Generates the vault keys in memory without touching disk.
    /// </summary>
    /// <exception cref="ArgumentException">The password does not satisfy <see cref="PasswordPolicy"/>.</exception>
    public PendingVault CreatePending(string password)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(password);

        if (!PasswordPolicy.IsAcceptable(password))
        {
            throw new ArgumentException(
                $"Password must be at least {PasswordPolicy.MinimumLength} characters.",
                nameof(password));
        }

        var created = _keys.Create(password);
        return new PendingVault(created.Header, created.RecoveryKeyBase32, created.Vmk);
    }

    /// <summary>
    /// Writes the header atomically and opens the session, after the user has acknowledged the
    /// recovery key by retyping the three requested groups.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The acknowledgement is missing, the typed groups do not match, the header is held by another
    /// process, or a session is already open. No header file is left behind on failure.
    /// </exception>
    public void CommitCreate(PendingVault pending, string typedRecoveryConfirmation, bool acknowledged)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(pending);

        if (!pending.HasKey)
        {
            throw new ObjectDisposedException(nameof(PendingVault));
        }

        if (!acknowledged)
        {
            throw new InvalidOperationException("Vault creation requires explicit acknowledgement.");
        }

        if (!MatchesRecoveryConfirmation(pending.RecoveryKeyBase32, typedRecoveryConfirmation))
        {
            throw new InvalidOperationException("The typed recovery key groups do not match.");
        }

        if (_session.IsUnlocked)
        {
            throw new InvalidOperationException("A vault session is already open.");
        }

        var header = pending.Header;
        var headerPath = ComputeHeaderPath(header.VaultId);

        _store.WriteAtomic(headerPath, header);

        IDisposable exclusiveHandle;
        try
        {
            exclusiveHandle = _store.AcquireExclusive(headerPath);
        }
        catch (IOException error)
        {
            // We just created this header; removing it keeps creation atomic from the caller's view.
            TryDeleteFile(headerPath);
            throw new InvalidOperationException(
                "The vault header is open in another process.",
                error);
        }

        var vmk = pending.TakeVmk();
        try
        {
            _session.Attach(vmk, header.VaultId, exclusiveHandle);
        }
        catch
        {
            vmk.Dispose();
            exclusiveHandle.Dispose();
            throw;
        }

        _audit.Append(
            AuditEventType.VaultCreated,
            $"vault={header.VaultId:D}; version={header.HeaderVersion}");
    }

    /// <summary>
    /// Discards a pending vault and zeroes its VMK. Writes nothing.
    /// </summary>
    public void CancelCreate(PendingVault pending)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(pending);

        pending.Dispose();
    }

    /// <summary>
    /// Unlocks an existing vault with its password.
    /// </summary>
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

    /// <summary>
    /// Unlocks an existing vault with its recovery key.
    /// </summary>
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
    /// Locks the open session, zeroing the VMK and releasing the header handle. Idempotent.
    /// </summary>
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
        catch (FormatException)
        {
            return UnlockResult.Failed(UnlockResult.InvalidFormat);
        }
        catch (IOException)
        {
            return UnlockResult.Failed(
                File.Exists(headerPath)
                    ? UnlockResult.VaultInUse
                    : UnlockResult.InvalidFormat);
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
                $"vault={header.VaultId:D}; method={method}; failures={_delay.ConsecutiveFailures}");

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

    private string ComputeHeaderPath(Guid vaultId)
    {
        return Path.Combine(_vaultRoot, "vaults", vaultId.ToString("D"), "vault.header");
    }

    private static bool MatchesRecoveryConfirmation(string recoveryKeyBase32, string? typed)
    {
        if (string.IsNullOrEmpty(typed))
        {
            return false;
        }

        var key = NormalizeRecoveryText(recoveryKeyBase32);
        var input = NormalizeRecoveryText(typed);

        var requiredLength = (RequestedRecoveryGroups[^1] * RecoveryGroupSize) + RecoveryGroupSize;
        if (key.Length < requiredLength)
        {
            return false;
        }

        var expected = new StringBuilder(RequestedRecoveryGroups.Length * RecoveryGroupSize);
        foreach (var group in RequestedRecoveryGroups)
        {
            expected.Append(key, group * RecoveryGroupSize, RecoveryGroupSize);
        }

        var expectedBytes = Encoding.ASCII.GetBytes(expected.ToString());
        var inputBytes = Encoding.ASCII.GetBytes(input);

        return expectedBytes.Length == inputBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, inputBytes);
    }

    private static string NormalizeRecoveryText(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
