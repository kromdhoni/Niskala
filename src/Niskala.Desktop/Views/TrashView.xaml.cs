using System.Windows;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Trash (Secure Trash): objek yang dihapus sementara dengan opsi
/// pulihkan atau hapus permanen. (PRD §6.8)
/// </summary>
public partial class TrashView : Window
{
    public TrashView(ViewModels.TrashViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
