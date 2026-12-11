using System.Windows;
using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Gallery: grid media item dengan filter kategori.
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

        CategoryFilter.ItemsSource = _viewModel.GetCategories();
        _viewModel.LoadItems();
    }

    private void OnCategoryFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.FilterCategory = CategoryFilter.SelectedItem as string;
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        _viewModel.LoadItems();
    }

    private void OnItemClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is MediaItemViewModel item)
        {
            _viewModel.SelectItem(item);
        }
    }

    /// <summary>
    /// Tombol Trash berada di dalam kartu item: hentikan bubbling agar
    /// klik trash tidak sekaligus membuka viewer.
    /// </summary>
    private void OnItemActionClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
