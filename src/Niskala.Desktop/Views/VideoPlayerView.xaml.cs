using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Jendela pemutar video. Permukaan gambar memakai HWND (WindowsFormsHost)
/// yang diberikan ke LibVLC; data media tetap berasal dari stream terdekripsi
/// di memori, tanpa file plaintext.
/// </summary>
public partial class VideoPlayerView : Window
{
    private readonly VideoPlayerViewModel _viewModel;
    private readonly string _objectId;
    private readonly DispatcherTimer _timer;

    public VideoPlayerView(VideoPlayerViewModel viewModel, string objectId)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _objectId = objectId ?? throw new ArgumentNullException(nameof(objectId));
        DataContext = _viewModel;

        Loaded += OnLoaded;
        Closing += OnClosing;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _timer.Tick += (_, _) => _viewModel.RefreshPosition();
        _timer.Start();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await _viewModel.PlayAsync(_objectId, VideoPanel.Handle);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _timer.Stop();
        _viewModel.StopAndRelease();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            _viewModel.TogglePause();
            e.Handled = true;
        }
    }
}
