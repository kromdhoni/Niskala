namespace Niskala.Domain.Contracts;

/// <summary>
/// Runs <paramref name="vmk"/> while the vault is unlocked. The span is only valid for the
/// duration of the call; callers must not capture it.
/// </summary>
public delegate T VmkUseAction<T>(ReadOnlySpan<byte> vmk);

/// <summary>
/// The single live holder of the vault master key while a vault is open.
/// </summary>
public interface IVaultSession : IDisposable
{
    /// <summary>
    /// <see langword="true"/> while the session holds a live VMK buffer.
    /// </summary>
    bool IsUnlocked { get; }

    /// <summary>
    /// Identifier of the vault this session was opened for; <see langword="null"/> before the first unlock.
    /// </summary>
    Guid? VaultId { get; }

    /// <summary>
    /// Raised exactly once per unlock cycle when <see cref="Lock"/> transitions the session to locked.
    /// </summary>
    event EventHandler? Locked;

    /// <summary>
    /// Runs <paramref name="action"/> with the live VMK.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The session is locked or has been disposed.</exception>
    T UseVmk<T>(VmkUseAction<T> action);

    /// <summary>
    /// Zeroes the VMK and releases the exclusive header handle. Idempotent.
    /// </summary>
    void Lock();
}
