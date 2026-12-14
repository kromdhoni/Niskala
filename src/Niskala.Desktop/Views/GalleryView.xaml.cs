using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Media Saya: dua kategori utama (Foto, Video), rel folder dengan
/// tambah/sembunyikan folder, dan grid media dengan aksi per kartu.
/// Hosted as UserControl inside ShellWindow.
/// </summary>
public partial class GalleryView : UserControl
{
    private readonly GalleryViewModel _viewModel;

    public GalleryView(GalleryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.LoadItems();
    }

    private void OnPhotoKindClick(object sender, RoutedEventArgs e)
        => _viewModel.SelectKind(GalleryViewModel.KindPhotos);

    private void OnVideoKindClick(object sender, RoutedEventArgs e)
        => _viewModel.SelectKind(GalleryViewModel.KindVideos);

    private void OnReloadClick(object sender, RoutedEventArgs e) => _viewModel.LoadItems();

    private void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        _viewModel.StartAddFolderCommand.Execute(null);

        // Kolom nama folder baru muncul setelah properti berubah: fokus
        // diberikan setelah layout selesai diperbarui.
        Dispatcher.BeginInvoke(new Action(() => NewFolderBox.Focus()), DispatcherPriority.Loaded);
    }

    private void OnNewFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.SaveFolderCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.CancelAddFolderCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is MediaItemViewModel item)
        {
            _viewModel.SelectItem(item);
        }
    }

    /// <summary>
    /// Tombol aksi berada di dalam kartu item: hentikan bubbling agar klik
    /// tombol tidak sekaligus membuka viewer.
    /// </summary>
    private void OnItemActionClick(object sender, MouseButtonEventArgs e) => e.Handled = true;
}
