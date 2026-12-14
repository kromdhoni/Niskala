using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Cadangkan &amp; Pulihkan: mencadangkan dan memulihkan seluruh data
/// terenkripsi NISKALA. Dibuka dari Pengaturan › Data &amp; Media.
/// </summary>
public partial class BackupView : UserControl
{
    private readonly ViewModels.BackupViewModel _viewModel;

    public event Action<string>? NavigateRequested;

    public BackupView(ViewModels.BackupViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        // Sync password box to ViewModel property
        PasswordBox.PasswordChanged += (_, _) => _viewModel.BackupPassword = PasswordBox.Password;
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Settings");
}
