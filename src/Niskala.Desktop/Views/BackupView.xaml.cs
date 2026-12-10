using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Backup &amp; Restore: cadangkan dan pulihkan vault terenkripsi.
/// Hosted as UserControl inside ShellWindow.
/// </summary>
public partial class BackupView : UserControl
{
    private readonly ViewModels.BackupViewModel _viewModel;

    public BackupView(ViewModels.BackupViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        // Sync password box to ViewModel property
        PasswordBox.PasswordChanged += (_, _) => _viewModel.BackupPassword = PasswordBox.Password;
    }
}
