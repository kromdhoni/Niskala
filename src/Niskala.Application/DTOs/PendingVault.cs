using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;

namespace Niskala.Application.DTOs;

/// <summary>
/// A vault generated in memory but not yet written to disk. Owns the pending VMK until
/// <see cref="VaultService.CommitCreate"/> transfers it to the session or <see cref="Dispose"/> zeroes it.
/// </summary>
public sealed class PendingVault : IDisposable
{
    private ISecureBuffer? _vmk;

    internal PendingVault(VaultHeader header, string recoveryKeyBase32, ISecureBuffer vmk)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(recoveryKeyBase32);
        ArgumentNullException.ThrowIfNull(vmk);

        Header = header;
        RecoveryKeyBase32 = recoveryKeyBase32;
        _vmk = vmk;
    }

    public VaultHeader Header { get; }

    public string RecoveryKeyBase32 { get; }

    /// <summary>
    /// <see langword="true"/> while this pending vault still owns the VMK buffer.
    /// </summary>
    internal bool HasKey => Volatile.Read(ref _vmk) is not null;

    /// <summary>
    /// Hands the VMK buffer to the caller, transferring ownership. Only one caller can succeed.
    /// </summary>
    internal ISecureBuffer TakeVmk()
    {
        return Interlocked.Exchange(ref _vmk, null)
            ?? throw new ObjectDisposedException(nameof(PendingVault));
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _vmk, null)?.Dispose();
    }
}
