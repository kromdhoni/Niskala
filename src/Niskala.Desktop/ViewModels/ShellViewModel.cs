using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Media.Streaming;
using Niskala.Security.ChunkedStorage;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Backup;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Main application shell while the vault is unlocked. Hosts the idle-lock
/// decision (driven by a window timer), the manual lock command, and the
/// placeholder navigation for later phases.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly VaultService _service;
    private readonly IdleLockController _idle;
    private readonly IClock _clock;
    private readonly Func<ISecureBuffer, ObjectStorageService> _storageFactory;

    private bool _idleFired;
    private ObjectStorageService? _storage;
    private readonly MediaStreamingService _streaming;
    private VlcMediaPlayer? _videoPlayer;

    public event EventHandler? Locked;

    public ShellViewModel(
        VaultService service,
        IdleLockController idle,
        IClock clock,
        Func<ISecureBuffer, ObjectStorageService> storageFactory,
        BackupViewModel backupViewModel,
        ChangePasswordViewModel changePasswordViewModel,
        ImportViewModel importViewModel,
        SettingsViewModel settingsViewModel)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _storageFactory = storageFactory ?? throw new ArgumentNullException(nameof(storageFactory));

        // Sesi sudah terbuka saat Shell dibuat: buat ObjectStorageService,
        // media streaming service, dan ViewModels turunan.
        var storage = _service.Session.UseVmk(vmk => _storageFactory(SecureBuffer.From(vmk.ToArray())));
        _storage = storage;
        _streaming = new MediaStreamingService(storage);
        Dashboard = new DashboardViewModel(storage);
        Gallery = new GalleryViewModel(storage);
        ImageViewer = new ImageViewerViewModel(_streaming);
        VideoPlayer = new VideoPlayerViewModel(objectId =>
        {
            var stream = (DecryptedObjectStream)_storage!.OpenObject(objectId);
            try
            {
                var player = new VlcMediaPlayer(stream);
                _videoPlayer = player;
                return player;
            }
            catch
            {
                // Runtime belum siap: jangan tinggalkan stream objek terbuka.
                stream.Dispose();
                throw;
            }
        });
        SecurityCenter = new SecurityCenterViewModel(storage);
        Backup = backupViewModel;
        ChangePasswordViewModel = changePasswordViewModel;
        Trash = new TrashViewModel(storage);
        Import = importViewModel;
        Export = new ExportViewModel(storage);
        Settings = settingsViewModel;
    }

    public string StatusText => Properties.Strings.ShellStatusUnlocked;

    public string VaultId => _service.Session.VaultId?.ToString("D") ?? string.Empty;

    public TimeSpan IdleTimeout => _idle.Timeout;

    public IdleLockController Idle => _idle;

    public ObjectStorageService? Storage => _storage;

    public MediaStreamingService Streaming => _streaming;

    public DashboardViewModel Dashboard { get; }

    public GalleryViewModel Gallery { get; }

    public ImageViewerViewModel ImageViewer { get; }

    public VideoPlayerViewModel VideoPlayer { get; }

    public SecurityCenterViewModel SecurityCenter { get; }

    public BackupViewModel Backup { get; }

    public ChangePasswordViewModel ChangePasswordViewModel { get; }

    public TrashViewModel Trash { get; }

    public ImportViewModel Import { get; }

    public ExportViewModel Export { get; }

    public SettingsViewModel Settings { get; }

    [RelayCommand]
    private void Lock() => DoLock();

    [RelayCommand]
    private void PanicLock() => DoPanicLock();

    private void DoPanicLock()
    {
        // Hentikan pemutaran video jika berlangsung.
        _videoPlayer?.Stop();
        _videoPlayer?.Lock();

        // Tutup jendela viewer gambar jika terbuka (dipanggil dari ShellWindow melalui event).
        PanicLockRequested?.Invoke(this, EventArgs.Empty);

        // Kunci aplikasi.
        DoLock();
    }

    public event EventHandler? PanicLockRequested;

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
        // Hentikan video segera (termasuk saat auto-lock) sebelum vault dikunci.
        _videoPlayer?.Stop();
        _service.Lock();
        Locked?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        VideoPlayer.Dispose();
        _videoPlayer?.Dispose();
    }
}
