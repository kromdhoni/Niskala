using System.IO;
using System.Windows;
using System.Windows.Controls;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Impor media: mendukung drag-and-drop folder dan file
/// untuk disembunyikan di vault terenkripsi.
/// </summary>
public partial class ImportView : UserControl
{
    private readonly ImportViewModel _viewModel;

    public ImportView(ImportViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files.Length > 0)
            {
                // Jika folder, import folder; jika file, import file tunggal
                var path = files[0];
                if (Directory.Exists(path))
                {
                    await _viewModel.ImportFolderAsync(path);
                }
                else if (File.Exists(path))
                {
                    // Tunggal file - buat folder sementara atau impor tunggal
                    await _viewModel.ImportFolderAsync(Path.GetDirectoryName(path)!);
                }
            }
        }
    }
}
