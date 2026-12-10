using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Dashboard page hosted inside ShellWindow's ContentControl. Must be a
/// UserControl — a Window cannot be a child of another Visual.
/// </summary>
public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }
}
