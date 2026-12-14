using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Desktop.Logging;
using Niskala.Domain.Contracts;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel halaman Impor: menyalin foto/video dari komputer ke dalam vault
/// terenkripsi. Impor berjalan di thread latar sehingga jendela tetap
/// responsif, dengan progres per berkas dan ringkasan saat selesai.
/// </summary>
public sealed partial class ImportViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly Func<ISecureBuffer, ObjectStorageService> _storageFactory;
    private bool _cancelRequested;

    /// <summary>Dipicu setelah satu batch impor selesai (galeri & dashboard perlu dimuat ulang).</summary>
    public event EventHandler? ImportCompleted;

    public ImportViewModel(VaultService service, Func<ISecureBuffer, ObjectStorageService> storageFactory)
    {
        _service = service;
        _storageFactory = storageFactory;
    }

    [ObservableProperty]
    private string _statusMessage = "Belum ada berkas diimpor. Pilih foto, video, atau seret folder ke area impor.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isFinished;

    [ObservableProperty]
    private int _totalFiles;

    [ObservableProperty]
    private int _processedFiles;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string? _summaryTitle;

    public bool CanStart => !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        CancelCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsFinishedChanged(bool value) => OnPropertyChanged(nameof(CanStart));

    [RelayCommand]
    public async Task ImportFolderAsync(string folderPath)
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            StatusMessage = "Folder tidak valid atau tidak ditemukan.";
            return;
        }

        List<string> files;
        try
        {
            files = Directory.GetFiles(folderPath, "*.*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception error)
        {
            SafeLog.LogImportFailure(error);
            StatusMessage = "Folder tidak dapat dibaca. Periksa izin akses folder, lalu coba lagi.";
            return;
        }

        if (files.Count == 0)
        {
            TotalFiles = 0;
            ProcessedFiles = 0;
            ProgressPercent = 0;
            IsFinished = true;
            SummaryTitle = "Tidak ada berkas yang diimpor";
            ProgressText = string.Empty;
            StatusMessage = "Folder ini tidak berisi berkas. Pilih folder lain.";
            return;
        }

        await RunImportAsync(files);
    }

    /// <summary>
    /// Impor daftar berkas terpilih (dipakai tombol Pilih Foto / Pilih Video
    /// dan drag-and-drop berkas).
    /// </summary>
    public async Task ImportFilesAsync(IReadOnlyList<string> paths)
    {
        if (IsBusy)
        {
            return;
        }

        if (paths is null || paths.Count == 0)
        {
            StatusMessage = "Tidak ada berkas yang dipilih.";
            return;
        }

        await RunImportAsync(paths.ToList());
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cancelRequested = true;

    private bool CanCancel() => IsBusy;

    private async Task RunImportAsync(IReadOnlyList<string> files)
    {
        if (!_service.Session.IsUnlocked)
        {
            StatusMessage = "Vault belum terbuka. Buka vault terlebih dahulu, lalu impor ulang.";
            return;
        }

        var vaultId = _service.Session.VaultId;
        if (!vaultId.HasValue)
        {
            StatusMessage = "Vault belum diketahui. Kunci dan buka kembali vault, lalu coba lagi.";
            return;
        }

        _cancelRequested = false;
        IsBusy = true;
        IsFinished = false;
        SummaryTitle = null;
        TotalFiles = files.Count;
        ProcessedFiles = 0;
        ProgressPercent = 0;
        ProgressText = $"Menyiapkan {files.Count} berkas…";
        StatusMessage = "Impor berjalan di latar belakang — Anda tetap bisa memakai aplikasi.";

        try
        {
            var progress = new Progress<ImportProgress>(OnProgress);
            var result = await Task.Run(() => RunImportCore(files, vaultId.Value, progress));

            ProcessedFiles = result.Processed;
            ProgressPercent = result.Processed == 0
                ? 0
                : (double)result.Processed / files.Count * 100;
            ProgressText = result.Cancelled
                ? $"Dihentikan setelah {result.Processed} dari {files.Count} berkas."
                : $"{result.Processed} dari {files.Count} berkas diproses.";

            SummaryTitle = result.Cancelled
                ? "Impor dihentikan"
                : result.Failures.Count == 0
                    ? "Impor selesai"
                    : "Impor selesai dengan catatan";

            StatusMessage = result.Cancelled
                ? $"Impor dihentikan. {result.Imported} berkas sudah masuk ke vault, sisanya tidak diimpor."
                : BuildImportStatus(result.Imported, files.Count, result.Failures);

            IsFinished = true;
            ImportCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error)
        {
            SafeLog.LogImportFailure(error);
            SummaryTitle = "Impor gagal";
            StatusMessage = "Impor gagal di tengah jalan. Periksa ruang penyimpanan dan izin folder, lalu coba lagi.";
            IsFinished = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnProgress(ImportProgress progress)
    {
        ProcessedFiles = progress.Processed;
        TotalFiles = progress.Total;
        ProgressPercent = progress.Total == 0 ? 0 : (double)progress.Processed / progress.Total * 100;
        ProgressText = $"Mengimpor {progress.Processed} dari {progress.Total}: {progress.CurrentName}";
    }

    private ImportResult RunImportCore(
        IReadOnlyList<string> files,
        Guid vaultId,
        IProgress<ImportProgress> progress)
    {
        // Satu storage untuk seluruh batch: kunci vault diambil sekali, lalu
        // pekerjaan berat berjalan di thread latar tanpa menahan kunci sesi.
        using var storage = _service.Session.UseVmk(vmk => _storageFactory(SecureBuffer.From(vmk.ToArray())))
            ?? throw new InvalidOperationException("Penyimpanan vault tidak tersedia.");

        var imported = 0;
        var processed = 0;
        var failures = new List<string>();

        foreach (var path in files)
        {
            if (_cancelRequested)
            {
                return new ImportResult(imported, processed, failures, Cancelled: true);
            }

            if (!File.Exists(path))
            {
                failures.Add($"{Path.GetFileName(path)} — berkas tidak ditemukan");
                processed++;
                progress.Report(new ImportProgress(processed, files.Count, Path.GetFileName(path)));
                continue;
            }

            try
            {
                ImportFile(storage, path, vaultId);
                imported++;
            }
            catch (Exception error)
            {
                // Jangan telan kegagalan tanpa jejak: log untuk diagnosis.
                SafeLog.LogImportFailure(error);
                failures.Add(DescribeFailure(path, error));
            }

            processed++;
            progress.Report(new ImportProgress(processed, files.Count, Path.GetFileName(path)));
        }

        return new ImportResult(imported, processed, failures, Cancelled: false);
    }

    private static void ImportFile(ObjectStorageService storage, string filePath, Guid vaultId)
    {
        var fileInfo = new FileInfo(filePath);
        using var fileStream = fileInfo.OpenRead();

        var contentType = GetContentType(fileInfo.Extension);
        storage.StoreObject(
            fileStream,
            GetCategory(contentType),
            fileInfo.Name,
            contentType,
            fileInfo.Length,
            vaultId);
    }

    private static string DescribeFailure(string path, Exception error)
    {
        var cause = error switch
        {
            FileNotFoundException => "berkas tidak ditemukan",
            DirectoryNotFoundException => "berkas tidak ditemukan",
            UnauthorizedAccessException => "tidak ada izin untuk membuka berkas",
            PathTooLongException => "path berkas terlalu panjang",
            IOException io when (io.HResult & 0xFFFF) == 112 => "ruang penyimpanan penuh",
            IOException => "berkas tidak dapat dibaca",
            _ => "terjadi kesalahan saat membaca berkas",
        };
        return $"{Path.GetFileName(path)} — {cause}";
    }

    /// <summary>
    /// Status impor harus menyebut berkas yang gagal beserta penyebab dan
    /// pemulihannya — floor mewajibkan error dinamai, bukan sekadar angka.
    /// </summary>
    private static string BuildImportStatus(int imported, int total, IReadOnlyList<string> failures)
    {
        if (failures.Count == 0)
        {
            return $"Berhasil mengimpor {imported} dari {total} berkas. Semua tersimpan terenkripsi di vault.";
        }

        var detail = string.Join("; ", failures.Take(3));
        if (failures.Count > 3)
        {
            detail += $"; +{failures.Count - 3} berkas lainnya";
        }

        return $"Berhasil mengimpor {imported} dari {total} berkas. "
             + $"Gagal: {detail}. Periksa berkas dan izin akses folder, lalu impor ulang berkas tersebut.";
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
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            ".heic" => "image/heic",
            ".mp4" => "video/mp4",
            ".avi" => "video/avi",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".webm" => "video/webm",
            ".wmv" => "video/x-ms-wmv",
            ".pdf" => "application/pdf",
            ".doc" or ".docx" => "application/msword",
            ".xls" or ".xlsx" => "application/vnd.ms-excel",
            ".zip" => "application/zip",
            ".rar" => "application/vnd.rar",
            ".txt" => "text/plain",
            _ => "application/octet-stream",
        };
    }

    private sealed record ImportProgress(int Processed, int Total, string CurrentName);

    private sealed record ImportResult(
        int Imported,
        int Processed,
        IReadOnlyList<string> Failures,
        bool Cancelled);
}
