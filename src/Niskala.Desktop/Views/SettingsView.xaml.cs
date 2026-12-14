using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Pengaturan: konfigurasi aplikasi dan preferensi privasi.
/// Hosted as UserControl inside ShellWindow; requests navigation for the
/// cross-links (Ganti Password, Security Center).
/// </summary>
public partial class SettingsView : UserControl
{
    private readonly ViewModels.SettingsViewModel _viewModel;

    public event Action<string>? NavigateRequested;

    public SettingsView(ViewModels.SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
    }

    private void Show(Panel target)
    {
        PanelGeneral.Visibility = Visibility.Collapsed;
        PanelSecurity.Visibility = Visibility.Collapsed;
        PanelData.Visibility = Visibility.Collapsed;
        PanelStorage.Visibility = Visibility.Collapsed;
        PanelAbout.Visibility = Visibility.Collapsed;
        target.Visibility = Visibility.Visible;
    }

    private void OnTabGeneralClick(object sender, RoutedEventArgs e) => Show(PanelGeneral);

    private void OnTabSecurityClick(object sender, RoutedEventArgs e) => Show(PanelSecurity);

    private void OnTabDataClick(object sender, RoutedEventArgs e) => Show(PanelData);

    private void OnTabStorageClick(object sender, RoutedEventArgs e) => Show(PanelStorage);

    private void OnTabAboutClick(object sender, RoutedEventArgs e) => Show(PanelAbout);

    private void OnImportClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Import");

    private void OnExportClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Export");

    private void OnBackupClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Backup");

    private void OnTrashClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Trash");

    private void OnChangePasswordClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("ChangePassword");

    private void OnSecurityCenterClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Security");

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _viewModel.DataLocation,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            MessageBox.Show(
                "Tidak dapat membuka folder data. Periksa izin akses folder tersebut, lalu coba lagi.",
                "NISKALA",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
