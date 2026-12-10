using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Storage.Database;

namespace Niskala.Desktop.Views;

/// <summary>
/// Main unlocked shell. Drives the idle lock with a one-second timer (well within
/// the 15-second execution requirement) and resets it on any user input.
/// </summary>
public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private readonly IClock _clock;
    private readonly DispatcherTimer _timer;
    private Window? _imageViewerWindow;

    public ShellWindow(ShellViewModel viewModel, IClock clock)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _clock = clock;
        DataContext = _viewModel;

        _viewModel.Locked += (_, _) => CloseWithLock();
        _viewModel.PanicLockRequested += OnPanicLockRequested;

        _viewModel.TouchActivity(_clock.UtcNow);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => _viewModel.EvaluateIdle(_clock.UtcNow);
        _timer.Start();

        // Tampilkan dashboard sebagai halaman awal.
        ContentArea.Content = new DashboardView { DataContext = _viewModel.Dashboard };
    }

    private void OnPanicLockRequested(object? sender, EventArgs e)
    {
        // Tutup jendela viewer gambar jika terbuka.
        _imageViewerWindow?.Close();
        _imageViewerWindow = null;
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

        _viewModel.TouchActivity(_clock.UtcNow);
    }

    private void OnDashboardClick(object sender, RoutedEventArgs e)
    {
        ContentArea.Content = new DashboardView { DataContext = _viewModel.Dashboard };
    }

    private void OnGalleryClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Gallery is null)
        {
            return;
        }

        var gallery = new GalleryView(_viewModel.Gallery);
        gallery.Owner = this;
        _viewModel.Gallery.ItemSelected += OnGalleryItemSelected;
        gallery.ShowDialog();
    }

    private void OnGalleryItemSelected(object? sender, Niskala.Storage.Database.ObjectRecord? record)
    {
        if (record is null)
        {
            return;
        }

        _imageViewerWindow?.Close();
        _imageViewerWindow = new ImageViewerView { DataContext = _viewModel.ImageViewer };
        _imageViewerWindow.Owner = this;
        _imageViewerWindow.Closed += (_, _) => _imageViewerWindow = null;
        _viewModel.ImageViewer.OpenCommand.Execute(record.ObjectId);
        _imageViewerWindow.Show();
    }

    private void OnSecurityClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SecurityCenter is null)
        {
            return;
        }

        var securityCenter = new SecurityCenterView(_viewModel.SecurityCenter);
        securityCenter.Owner = this;
        securityCenter.ShowDialog();
    }

    private void OnTrashClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Trash is null)
        {
            return;
        }

        var trash = new TrashView(_viewModel.Trash);
        trash.Owner = this;
        trash.ShowDialog();
    }

    private void OnChangePasswordClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.ChangePasswordViewModel is null)
        {
            return;
        }

        var changePassword = new ChangePasswordView(_viewModel.ChangePasswordViewModel);
        changePassword.Owner = this;
        changePassword.ShowDialog();
    }

    private void OnLogoutClick(object sender, RoutedEventArgs e)
    {
        _viewModel.LockCommand.Execute(null);
        Close();
    }

    private void CloseWithLock() => DialogResult = false;
}
