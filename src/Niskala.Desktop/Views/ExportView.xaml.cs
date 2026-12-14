using System.Windows;
using System.Windows.Controls;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Ekspor: mengeluarkan salinan foto/video dari vault ke folder
/// pilihan pengguna. Dibuka dari Pengaturan › Data &amp; Media.
/// </summary>
public partial class ExportView : UserControl
{
    public event Action<string>? NavigateRequested;

    public ExportView(ViewModels.ExportViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Settings");
}
