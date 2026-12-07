using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Main application shell while the vault is unlocked. Hosts the idle-lock
/// decision (driven by a window timer), the manual lock command, and the
/// placeholder navigation for later phases.
/// </summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly IdleLockController _idle;
    private readonly IClock _clock;

    private bool _idleFired;

    public event EventHandler? Locked;

    public ShellViewModel(VaultService service, IdleLockController idle, IClock clock)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public string StatusText => Properties.Strings.ShellStatusUnlocked;

    public string VaultId => _service.Session.VaultId?.ToString("D") ?? string.Empty;

    public TimeSpan IdleTimeout => _idle.Timeout;

    public IdleLockController Idle => _idle;

    [RelayCommand]
    private void Lock() => DoLock();

    /// <summary>
    /// Records user activity so the idle timer restarts.
    /// </summary>
    public void TouchActivity(DateTime utcNow)
    {
        _idle.Touch(utcNow);
        _idleFired = false;
    }

    /// <summary>
    /// Called by the window timer (once per second). Locks at most once per idle
    /// period; execution happens within one timer tick of the deadline (well under
    /// the 15-second requirement).
    /// </summary>
    public void EvaluateIdle(DateTime utcNow)
    {
        if (_idleFired)
        {
            return;
        }

        if (_idle.ShouldLock(utcNow))
        {
            _idleFired = true;
            DoLock();
        }
    }

    private void DoLock()
    {
        _service.Lock();
        Locked?.Invoke(this, EventArgs.Empty);
    }
}
