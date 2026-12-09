using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Main application shell while the vault is unlocked. Hosts the idle-lock
/// decision (driven by a window timer), the manual lock command, and the
/// placeholder navigation for later phases.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly IdleLockController _idle;
    private readonly IClock _clock;
    private readonly Func<ISecureBuffer, ObjectStorageService> _storageFactory;

    private bool _idleFired;
    private ObjectStorageService? _storage;

    public event EventHandler? Locked;

    public ShellViewModel(
        VaultService service,
        IdleLockController idle,
        IClock clock,
        Func<ISecureBuffer, ObjectStorageService> storageFactory)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _storageFactory = storageFactory ?? throw new ArgumentNullException(nameof(storageFactory));

        // Sesi sudah terbuka saat Shell dibuat: buat ObjectStorageService dan ViewModels turunan.
        _storage = _service.Session.UseVmk(vmk => _storageFactory(SecureBuffer.From(vmk.ToArray())));
        Dashboard = new DashboardViewModel(_storage);
        Gallery = new GalleryViewModel(_storage);
    }

    public string StatusText => Properties.Strings.ShellStatusUnlocked;

    public string VaultId => _service.Session.VaultId?.ToString("D") ?? string.Empty;

    public TimeSpan IdleTimeout => _idle.Timeout;

    public IdleLockController Idle => _idle;

    public ObjectStorageService? Storage => _storage;

    public DashboardViewModel Dashboard { get; }

    public GalleryViewModel Gallery { get; }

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
