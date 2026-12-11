using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.ObjectStorage;
using Niskala.Desktop.Logging;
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
            var failures = new List<string>();

            foreach (var file in files)
            {
                try
                {
                    await ImportFileAsync(file);
                    imported++;
                }
                catch (Exception error)
                {
                    // Jangan telan kegagahan tanpa jejak: log untuk diagnosis.
                    SafeLog.LogImportFailure(error);
                    failures.Add(DescribeFailure(file, error));
                }
            }

            StatusMessage = BuildImportStatus(imported, files.Length, failures);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Impor daftar file terpilih (dipakai tombol Pilih Foto / Pilih Video
    /// dan drag-and-drop file).
    /// </summary>
    public async Task ImportFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
        {
            StatusMessage = "Tidak ada file yang dipilih.";
            return;
        }

        IsBusy = true;
        try
        {
            if (!_service.Session.IsUnlocked)
            {
                StatusMessage = "Vault belum terbuka.";
                return;
            }

            int imported = 0;
            var failures = new List<string>();

            foreach (var path in paths)
            {
                if (!File.Exists(path))
                {
                    failures.Add($"{Path.GetFileName(path)} — file tidak ditemukan");
                    continue;
                }

                try
                {
                    await ImportFileAsync(path);
                    imported++;
                }
                catch (Exception error)
                {
                    // Jangan telan kegagahan tanpa jejak: log untuk diagnosis.
                    SafeLog.LogImportFailure(error);
                    failures.Add(DescribeFailure(path, error));
                }
            }

            StatusMessage = BuildImportStatus(imported, paths.Count, failures);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string DescribeFailure(string path, Exception error)
    {
        var cause = error switch
        {
            FileNotFoundException => "file tidak ditemukan",
            DirectoryNotFoundException => "file tidak ditemukan",
            UnauthorizedAccessException => "tidak ada izin untuk membuka file",
            PathTooLongException => "path file terlalu panjang",
            IOException => "file tidak dapat dibaca",
            _ => "terjadi kesalahan saat membaca file",
        };
        return $"{Path.GetFileName(path)} — {cause}";
    }

    /// <summary>
    /// Status impor harus menyebut file yang gagal beserta penyebab dan
    /// pemulihannya — floor mewajibkan error dinamai, bukan sekadar angka.
    /// </summary>
    private static string BuildImportStatus(int imported, int total, IReadOnlyList<string> failures)
    {
        if (failures.Count == 0)
        {
            return $"Berhasil mengimpor {imported} dari {total} file.";
        }

        var detail = string.Join("; ", failures.Take(3));
        if (failures.Count > 3)
        {
            detail += $"; +{failures.Count - 3} file lainnya";
        }

        return $"Berhasil mengimpor {imported} dari {total} file. "
             + $"Gagal: {detail}. Periksa file dan izin akses folder, lalu impor ulang file tersebut.";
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

        var contentType = GetContentType(fileInfo.Extension);
        var objectRecord = storage.StoreObject(
            fileStream,
            GetCategory(contentType),
            fileInfo.Name,
            contentType,
            fileInfo.Length,
            vaultId.Value);
    }

    /// <summary>Kategori ikut jenis media agar statistik dashboard bermakna.</summary>
    private static string GetCategory(string contentType)
    {
        if (contentType.StartsWith("image/", StringComparison.Ordinal))
        {
            return "Foto";
        }

        if (contentType.StartsWith("video/", StringComparison.Ordinal))
        {
            return "Video";
        }

        return "Dokumen";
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
