using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.ObjectStorage;
using System.IO;
using System.Threading.Tasks;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel untuk halaman Impor: dukungan drag-and-drop folder dan file
/// untuk disembunyikan di dalam vault.
/// </summary>
public sealed partial class ImportViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly Func<ISecureBuffer, ObjectStorageService> _storageFactory;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isBusy;

    public ImportViewModel(VaultService service, Func<ISecureBuffer, ObjectStorageService> storageFactory)
    {
        _service = service;
        _storageFactory = storageFactory;
    }

    [RelayCommand]
    public async Task ImportFolderAsync(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            StatusMessage = "Folder tidak valid.";
            return;
        }

        IsBusy = true;
        try
        {
            // Pastikan vault sudah terbuka
            if (!_service.Session.IsUnlocked)
            {
                StatusMessage = "Vault belum terbuka.";
                return;
            }

            var files = Directory.GetFiles(folderPath, "*.*", SearchOption.AllDirectories);
            int imported = 0;

            foreach (var file in files)
            {
                try
                {
                    await ImportFileAsync(file);
                    imported++;
                }
                catch
                {
                    // Skip file yang gagal
                }
            }

            StatusMessage = $"Berhasil mengimpor {imported} dari {files.Length} file.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportFileAsync(string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        using var fileStream = fileInfo.OpenRead();

        // Buka storage lewat factory (memerlukan VMK)
        using var storage = _service.Session.UseVmk(vmk => _storageFactory(SecureBuffer.From(vmk.ToArray())));

        // Simpan object dengan nama file asli
        var vaultId = _service.Session.VaultId;
        if (!vaultId.HasValue)
        {
            StatusMessage = "Vault belum diketahui.";
            return;
        }

        var objectRecord = storage.StoreObject(
            fileStream,
            "Imported",
            fileInfo.Name,
            GetContentType(fileInfo.Extension),
            fileInfo.Length,
            vaultId.Value);
    }

    private static string GetContentType(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".mp4" => "video/mp4",
            ".avi" => "video/avi",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".pdf" => "application/pdf",
            ".doc" or ".docx" => "application/msword",
            ".xls" or ".xlsx" => "application/vnd.ms-excel",
            ".zip" => "application/zip",
            ".rar" => "application/vnd.rar",
            ".txt" => "text/plain",
            _ => "application/octet-stream",
        };
    }
}
