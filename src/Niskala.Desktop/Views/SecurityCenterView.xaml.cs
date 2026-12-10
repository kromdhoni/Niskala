using System.Windows;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Security Center: status enkripsi, integritas objek, dan manajemen kunci.
/// </summary>
public partial class SecurityCenterView : Window
{
    public SecurityCenterView(SecurityCenterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
