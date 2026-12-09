using System.Collections.Generic;
using System.Windows;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Gallery: grid media item dengan filter kategori.
/// </summary>
public partial class GalleryView : Window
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

    private void OnCategoryFilterChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        _viewModel.FilterCategory = CategoryFilter.SelectedItem as string;
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        _viewModel.LoadItems();
    }
}
