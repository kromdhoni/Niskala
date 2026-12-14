using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.Logging;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Media.Streaming;
using Niskala.Storage.Database;

namespace Niskala.Desktop.Views;

/// <summary>
/// Main unlocked shell. Drives the idle lock with a one-second timer (well within
/// the 15-second execution requirement) and resets it on any user input.
/// Navigation is centralized in <see cref="Navigate"/> so every entry point
/// (sidebar, search, quick actions, banners) keeps the active state in sync.
/// </summary>
public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private readonly IClock _clock;
    private readonly DispatcherTimer _timer;
    private Window? _imageViewerWindow;
    private Window? _videoWindow;

    public ShellWindow(ShellViewModel viewModel, IClock clock)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _clock = clock;
        DataContext = _viewModel;

        _viewModel.Locked += (_, _) => CloseWithLock();
        _viewModel.PanicLockRequested += OnPanicLockRequested;

        // Satu langganan untuk seumur hidup shell: GalleryViewModel dibuat sekali.
        _viewModel.Gallery.ItemSelected += OnGalleryItemSelected;

        // Setelah impor selesai, galeri yang sedang tampil dimuat ulang agar
        // media baru langsung terlihat tanpa perlu pindah halaman.
        _viewModel.Import.ImportCompleted += OnImportCompleted;

        _viewModel.TouchActivity(_clock.UtcNow);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => _viewModel.EvaluateIdle(_clock.UtcNow);
        _timer.Start();

        // Tampilkan dashboard sebagai halaman awal.
        Navigate("Dashboard");

        // Siapkan runtime LibVLC di latar belakang: klik video pertama tidak
        // lagi menunggu ekstraksi arsip (best-effort; kegagalan muncul saat putar).
        _ = WarmUpVideoAsync();
    }

    private static async Task WarmUpVideoAsync()
    {
        try
        {
            await Task.Run(LibVlcRuntime.EnsureInitialized).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Menyiapkan runtime video", error);
        }
    }

    private void OnPanicLockRequested(object? sender, EventArgs e)
    {
        // Tutup jendela viewer jika terbuka.
        _imageViewerWindow?.Close();
        _imageViewerWindow = null;
        _videoWindow?.Close();
        _videoWindow = null;
    }

    private void OnImportCompleted(object? sender, EventArgs e)
    {
        if (ContentArea.Content is GalleryView)
        {
            _viewModel.Gallery.LoadItems();
        }
    }

    private void OnUserActivity(object sender, MouseEventArgs args)
        => _viewModel.TouchActivity(_clock.UtcNow);

    private void OnUserActivityKey(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.L
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                // Panic Lock: Ctrl+Shift+L
                (_viewModel.PanicLockCommand as ICommand)?.Execute(null);
            }
            else
            {
                (_viewModel.LockCommand as ICommand)?.Execute(null);
            }
            return;
        }

        if (args.Key == Key.K
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            // Fokus pencarian global: Ctrl+K.
            SearchBox.Focus();
            SearchBox.SelectAll();
            args.Handled = true;
            return;
        }

        _viewModel.TouchActivity(_clock.UtcNow);
    }

    #region Navigation

    /// <summary>
    /// Single navigation entry point: shows the page for <paramref name="key"/>
    /// and syncs the sidebar's active state.
    /// </summary>
    private void Navigate(string key)
    {
        switch (key)
        {
            case "Dashboard":
                NavigateToDashboard();
                break;
            case "Gallery":
                if (_viewModel.Gallery is null)
                {
                    return;
                }
                ContentArea.Content = new GalleryView(_viewModel.Gallery);
                break;
            case "Import":
                if (_viewModel.Import is null)
                {
                    return;
                }
                Wire(new ImportView(_viewModel.Import));
                break;
            case "Export":
                if (_viewModel.Export is null)
                {
                    return;
                }
                Wire(new ExportView(_viewModel.Export));
                break;
            case "Backup":
                if (_viewModel.Backup is null)
                {
                    return;
                }
                Wire(new BackupView(_viewModel.Backup));
                break;
            case "Security":
                if (_viewModel.SecurityCenter is null)
                {
                    return;
                }
                ContentArea.Content = new SecurityCenterView(_viewModel.SecurityCenter);
                break;
            case "ChangePassword":
                if (_viewModel.ChangePasswordViewModel is null)
                {
                    return;
                }
                Wire(new ChangePasswordView(_viewModel.ChangePasswordViewModel));
                break;
            case "Trash":
                if (_viewModel.Trash is null)
                {
                    return;
                }
                _viewModel.Trash.LoadTrashedItems();
                Wire(new TrashView(_viewModel.Trash));
                break;
            case "Settings":
                if (_viewModel.Settings is null)
                {
                    return;
                }
                Wire(new SettingsView(_viewModel.Settings));
                break;
        }

        SetActiveNav(key);
    }

    /// <summary>
    /// Halaman yang dibuka dari Pengaturan memakai tombol kembali: setiap
    /// permintaan navigasi dari dalam halaman diteruskan ke shell.
    /// </summary>
    private void Wire(FrameworkElement view)
    {
        switch (view)
        {
            case SettingsView settings:
                settings.NavigateRequested += Navigate;
                break;
            case ImportView import:
                import.NavigateRequested += Navigate;
                break;
            case ExportView export:
                export.NavigateRequested += Navigate;
                break;
            case BackupView backup:
                backup.NavigateRequested += Navigate;
                break;
            case TrashView trash:
                trash.NavigateRequested += Navigate;
                break;
            case ChangePasswordView changePassword:
                changePassword.NavigateRequested += Navigate;
                break;
        }

        ContentArea.Content = view;
    }

    private void SetActiveNav(string key)
    {
        // Import, Ekspor, Cadangkan & Pulihkan, Tong Sampah, dan Ganti Password
        // sekarang hidup di dalam Pengaturan: rel menandai Pengaturan sebagai aktif.
        RadioButton? target = key switch
        {
            "Dashboard" => BtnDashboard,
            "Gallery" => BtnGallery,
            "Security" => BtnSecurity,
            "Settings" or "Import" or "Export" or "Backup" or "Trash" or "ChangePassword" => BtnSettings,
            _ => null,
        };

        if (target is not null && target.IsChecked != true)
        {
            target.IsChecked = true;
        }
    }

    private void OnDashboardClick(object sender, RoutedEventArgs e) => Navigate("Dashboard");

    private void OnGalleryClick(object sender, RoutedEventArgs e) => Navigate("Gallery");

    private void OnSecurityClick(object sender, RoutedEventArgs e) => Navigate("Security");

    private void OnSettingsClick(object sender, RoutedEventArgs e) => Navigate("Settings");

    private void NavigateToDashboard()
    {
        var dashboard = new DashboardView { DataContext = _viewModel.Dashboard };
        dashboard.NavigateRequested += Navigate;
        ContentArea.Content = dashboard;

        // Muat statistik + aktivitas vault setiap kali dashboard ditampilkan.
        _viewModel.Dashboard.RefreshCommand.Execute(null);
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text;

        // Pencarian global: tampilkan hasil di galeri (Media Saya).
        if (string.IsNullOrWhiteSpace(query))
        {
            return;
        }

        if (ContentArea.Content is not GalleryView)
        {
            Navigate("Gallery");
        }

        _viewModel.Gallery.SearchText = query;
    }

    #endregion

    #region Topbar actions

    private void OnThemeClick(object sender, RoutedEventArgs e)
    {
        PopBell.IsOpen = false;
        PopAvatar.IsOpen = false;
        PopTheme.IsOpen = !PopTheme.IsOpen;
    }

    private void OnBellClick(object sender, RoutedEventArgs e)
    {
        PopTheme.IsOpen = false;
        PopAvatar.IsOpen = false;
        PopBell.IsOpen = !PopBell.IsOpen;
    }

    private void OnAvatarClick(object sender, RoutedEventArgs e)
    {
        PopTheme.IsOpen = false;
        PopBell.IsOpen = false;
        PopAvatar.IsOpen = !PopAvatar.IsOpen;
    }

    private void OnLockNowClick(object sender, RoutedEventArgs e)
    {
        PopAvatar.IsOpen = false;
        (_viewModel.LockCommand as ICommand)?.Execute(null);
    }

    #endregion

    private void OnGalleryItemSelected(object? sender, Niskala.Storage.Database.ObjectRecord? record)
    {
        if (record is null)
        {
            return;
        }

        _imageViewerWindow?.Close();
        _imageViewerWindow = null;
        _videoWindow?.Close();
        _videoWindow = null;

        if (MediaPreviewRouter.Select(record.ContentType) == MediaPreviewKind.Video)
        {
            var player = new VideoPlayerView(_viewModel.VideoPlayer, record.ObjectId)
            {
                Owner = this,
            };
            player.Closed += (_, _) => _videoWindow = null;
            _videoWindow = player;
            player.Show();
            return;
        }

        var viewer = new ImageViewerView { DataContext = _viewModel.ImageViewer };
        viewer.Owner = this;
        viewer.Closed += (_, _) => _imageViewerWindow = null;
        _imageViewerWindow = viewer;
        _viewModel.ImageViewer.OpenCommand.Execute(record.ObjectId);
        viewer.Show();
    }

    private void CloseWithLock() => DialogResult = false;
}
