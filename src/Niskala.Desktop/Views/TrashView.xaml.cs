using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Secure Trash: objek yang dihapus sementara dengan opsi pulihkan atau
/// hapus permanen. Dibuka dari Pengaturan › Data &amp; Media.
/// </summary>
public partial class TrashView : UserControl
{
    public event Action<string>? NavigateRequested;

    public TrashView(ViewModels.TrashViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Settings");
}
