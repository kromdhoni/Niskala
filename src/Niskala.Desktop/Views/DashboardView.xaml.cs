using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Dashboard page hosted inside ShellWindow's ContentControl. Must be a
/// UserControl — a Window cannot be a child of another Visual.
/// Requests navigation through <see cref="NavigateRequested"/> so the shell
/// keeps the sidebar state in sync.
/// </summary>
public partial class DashboardView : UserControl
{
    public event Action<string>? NavigateRequested;

    public DashboardView()
    {
        InitializeComponent();
    }

    private void Raise(string key) => NavigateRequested?.Invoke(key);

    private void OnLearnMoreClick(object sender, RoutedEventArgs e) => Raise("Security");

    private void OnVaultStatusClick(object sender, RoutedEventArgs e) => Raise("Security");

    private void OnStatPhotosClick(object sender, RoutedEventArgs e) => Raise("Gallery");

    private void OnStatVideosClick(object sender, RoutedEventArgs e) => Raise("Gallery");

    private void OnStatCategoriesClick(object sender, RoutedEventArgs e) => Raise("Gallery");

    private void OnStatSizeClick(object sender, RoutedEventArgs e) => Raise("Security");

    private void OnQuickImportPhotoClick(object sender, RoutedEventArgs e) => Raise("Import");

    private void OnQuickImportVideoClick(object sender, RoutedEventArgs e) => Raise("Import");

    private void OnQuickExportClick(object sender, RoutedEventArgs e) => Raise("Export");

    private void OnQuickChangePasswordClick(object sender, RoutedEventArgs e) => Raise("ChangePassword");

    private void OnToggleActivities(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.DashboardViewModel viewModel)
        {
            viewModel.IsActivitiesExpanded = !viewModel.IsActivitiesExpanded;
        }
    }
}
