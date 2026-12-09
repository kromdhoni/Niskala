using System.Windows;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar penampil gambar terenkripsi (dibuka dari buffer memori, tidak ada
/// file plaintext di disk).
/// </summary>
public partial class ImageViewerView : Window
{
    public ImageViewerView()
    {
        InitializeComponent();
    }
}
