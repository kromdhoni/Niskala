using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Pengaturan: konfigurasi aplikasi dan preferensi privasi.
/// Hosted as UserControl inside ShellWindow.
/// </summary>
public partial class SettingsView : UserControl
{
    private readonly ViewModels.SettingsViewModel _viewModel;

    public SettingsView(ViewModels.SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
    }
}
