using Niskala.Domain.Contracts;

namespace Niskala.Application.Services;

/// <summary>
/// Single owner of the live VMK buffer and of the exclusive header handle for one unlock cycle.
/// </summary>
public sealed class VaultSession : IVaultSession
{
    private readonly object _gate = new();

    private ISecureBuffer? _vmk;
    private IDisposable? _exclusiveHandle;
    private Guid? _vaultId;
    private bool _disposed;

    public bool IsUnlocked
    {
        get
        {
            lock (_gate)
            {
                return !_disposed && _vmk is not null;
            }
        }
    }

    public Guid? VaultId
    {
        get
        {
            lock (_gate)
            {
                return _vaultId;
            }
        }
    }

    public event EventHandler? Locked;

    public T UseVmk<T>(VmkUseAction<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(VaultSession));
            }

            var buffer = _vmk ?? throw new ObjectDisposedException(
                nameof(VaultSession),
                "The vault session is locked.");

            return action(buffer.Span);
        }
    }

    public void Lock()
    {
        bool raiseLocked;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            raiseLocked = _vmk is not null;
            DisposeKeyMaterial();
        }

        if (raiseLocked)
        {
            Locked?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Takes ownership of <paramref name="vmk"/> and of the exclusive header handle for a new unlock cycle.
    /// </summary>
    internal void Attach(ISecureBuffer vmk, Guid vaultId, IDisposable exclusiveHandle)
    {
        ArgumentNullException.ThrowIfNull(vmk);
        ArgumentNullException.ThrowIfNull(exclusiveHandle);

        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(VaultSession));
            }

            if (_vmk is not null)
            {
                throw new InvalidOperationException("A vault session is already open.");
            }

            _vmk = vmk;
            _exclusiveHandle = exclusiveHandle;
            _vaultId = vaultId;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeKeyMaterial();

            // Dispose releases resources silently: the application is shutting down.
        }
    }

    private void DisposeKeyMaterial()
    {
        var buffer = _vmk;
        _vmk = null;

        var handle = _exclusiveHandle;
        _exclusiveHandle = null;

        buffer?.Dispose();
        handle?.Dispose();
    }
}
