using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Secure Trash: objek yang dihapus sementara dengan opsi pulihkan atau hapus permanen.
/// Hosted as UserControl inside ShellWindow.
/// </summary>
public partial class TrashView : UserControl
{
    public TrashView(ViewModels.TrashViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
