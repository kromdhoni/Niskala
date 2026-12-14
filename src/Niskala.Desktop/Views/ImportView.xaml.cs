using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Niskala.Desktop.ViewModels;

namespace Niskala.Desktop.Views;

/// <summary>
/// Layar Impor media: mendukung drag-and-drop folder dan file serta
/// pemilih berkas untuk menyembunyikan media di vault terenkripsi.
/// </summary>
public partial class ImportView : UserControl
{
    private readonly ImportViewModel _viewModel;

    public event Action<string>? NavigateRequested;

    public ImportView(ImportViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
        => NavigateRequested?.Invoke("Settings");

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
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (paths.Length == 0)
        {
            return;
        }

        // Satu folder jatuh → impor seluruh folder; selain itu hanya file yang
        // dilepas (jangan mengimpor file lain di sekitarnya).
        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            await _viewModel.ImportFolderAsync(paths[0]);
            return;
        }

        var files = paths.Where(File.Exists).ToArray();
        if (files.Length > 0)
        {
            await _viewModel.ImportFilesAsync(files);
        }
    }

    private async void OnPickPhotosClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih foto untuk diimpor",
            Multiselect = true,
            Filter = "Gambar|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp|Semua file|*.*",
        };

        if (dialog.ShowDialog() == true)
        {
            await _viewModel.ImportFilesAsync(dialog.FileNames);
        }
    }

    private async void OnPickVideosClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih video untuk diimpor",
            Multiselect = true,
            Filter = "Video|*.mp4;*.avi;*.mov;*.mkv;*.webm;*.wmv|Semua file|*.*",
        };

        if (dialog.ShowDialog() == true)
        {
            await _viewModel.ImportFilesAsync(dialog.FileNames);
        }
    }
}
