using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Security Center: status enkripsi, integritas objek, dan manajemen kunci.
/// Hosted as UserControl inside ShellWindow.
/// </summary>
public partial class SecurityCenterView : UserControl
{
    public SecurityCenterView(SecurityCenterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
