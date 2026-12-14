using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Niskala.Desktop.Logging;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel halaman Ekspor: mengeluarkan salinan foto/video dari vault ke
/// folder pilihan pengguna. Berkas hasil ekspor adalah berkas biasa yang
/// tidak terenkripsi — UI menyatakan hal itu terang-terangan.
/// </summary>
public sealed partial class ExportViewModel : ObservableObject
{
    private readonly ObjectStorageService? _storage;

    public ExportViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    [ObservableProperty]
    private bool _includePhotos = true;

    [ObservableProperty]
    private bool _includeVideos = true;

    [ObservableProperty]
    private string _statusMessage =
        "Ekspor menyalin foto dan video keluar dari vault ke folder yang Anda pilih. Media tetap tersimpan di vault.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isFinished;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string? _summaryTitle;

    [ObservableProperty]
    private string? _lastTargetFolder;

    public bool CanStart => !IsBusy;

    public string ResultWarning =>
        "Hasil ekspor TIDAK terenkripsi. Simpan di folder yang aman dan hapus salinannya bila sudah tidak diperlukan.";

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanStart));

    [RelayCommand]
    public async Task ExportAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!IncludePhotos && !IncludeVideos)
        {
            StatusMessage = "Pilih Foto, Video, atau keduanya sebelum memulai ekspor.";
            return;
        }

        if (_storage is null)
        {
            StatusMessage = "Vault belum siap. Buka vault terlebih dahulu, lalu ekspor ulang.";
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Pilih folder tujuan ekspor",
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        var targetRoot = dialog.FolderName;
        var records = _storage.ListObjects()
            .Where(r => (IncludePhotos && IsPhoto(r.ContentType)) || (IncludeVideos && IsVideo(r.ContentType)))
            .ToList();

        if (records.Count == 0)
        {
            SummaryTitle = "Tidak ada media untuk diekspor";
            StatusMessage = IncludePhotos && IncludeVideos
                ? "Vault belum berisi foto atau video. Impor media terlebih dahulu."
                : "Kategori yang dipilih belum berisi media. Pilih kategori lain atau impor media terlebih dahulu.";
            IsFinished = true;
            return;
        }

        IsBusy = true;
        IsFinished = false;
        SummaryTitle = null;
        ProgressPercent = 0;
        ProgressText = $"Menyiapkan {records.Count} berkas…";
        StatusMessage = "Ekspor berjalan di latar belakang — Anda tetap bisa memakai aplikasi.";

        try
        {
            var progress = new Progress<ExportProgress>(p =>
            {
                ProgressPercent = p.Total == 0 ? 0 : (double)p.Processed / p.Total * 100;
                ProgressText = $"Mengekspor {p.Processed} dari {p.Total}: {p.CurrentName}";
            });

            var result = await Task.Run(() => RunExport(records, targetRoot, progress));

            ProgressPercent = 100;
            ProgressText = $"{result.Exported} dari {records.Count} berkas diekspor.";
            SummaryTitle = result.Failures.Count == 0 ? "Ekspor selesai" : "Ekspor selesai dengan catatan";
            LastTargetFolder = targetRoot;
            StatusMessage = BuildStatus(result.Exported, records.Count, targetRoot, result.Failures);
            IsFinished = true;
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Ekspor media", error);
            SummaryTitle = "Ekspor gagal";
            StatusMessage = "Ekspor gagal. Periksa ruang penyimpanan dan izin folder tujuan, lalu coba lagi.";
            IsFinished = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private ExportResult RunExport(
        IReadOnlyList<ObjectRecord> records,
        string targetRoot,
        IProgress<ExportProgress> progress)
    {
        Directory.CreateDirectory(targetRoot);

        var exported = 0;
        var processed = 0;
        var failures = new List<string>();

        foreach (var record in records)
        {
            try
            {
                var folder = Sanitize(record.Folder);
                var destinationDir = folder.Length == 0 ? targetRoot : Path.Combine(targetRoot, folder);
                Directory.CreateDirectory(destinationDir);

                var fileName = Sanitize(record.Name);
                if (fileName.Length == 0)
                {
                    fileName = record.ObjectId[..8];
                }

                var destinationPath = UniquePath(destinationDir, fileName);
                var tempPath = destinationPath + ".part";

                using (var source = _storage!.OpenObject(record.ObjectId))
                using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(output);
                }

                File.Move(tempPath, destinationPath, overwrite: true);
                exported++;
            }
            catch (Exception error)
            {
                SafeLog.LogFailure("Ekspor berkas", error);
                failures.Add($"{record.Name} — {DescribeFailure(error)}");
            }

            processed++;
            progress.Report(new ExportProgress(processed, records.Count, record.Name));
        }

        return new ExportResult(exported, failures);
    }

    private static string BuildStatus(
        int exported,
        int total,
        string targetRoot,
        IReadOnlyList<string> failures)
    {
        if (failures.Count == 0)
        {
            return $"Berhasil mengekspor {exported} dari {total} berkas ke {targetRoot}. Berkas hasil ekspor tidak terenkripsi.";
        }

        var detail = string.Join("; ", failures.Take(3));
        if (failures.Count > 3)
        {
            detail += $"; +{failures.Count - 3} berkas lainnya";
        }

        return $"Berhasil mengekspor {exported} dari {total} berkas ke {targetRoot}. "
             + $"Gagal: {detail}. Periksa izin folder tujuan, lalu coba lagi.";
    }

    private static string DescribeFailure(Exception error) => error switch
    {
        UnauthorizedAccessException => "tidak ada izin menulis ke folder tujuan",
        DirectoryNotFoundException => "folder tujuan tidak ditemukan",
        PathTooLongException => "path berkas terlalu panjang",
        IOException io when (io.HResult & 0xFFFF) == 112 => "ruang penyimpanan penuh",
        IOException => "berkas tidak dapat ditulis",
        _ => "terjadi kesalahan saat mengekspor",
    };

    private static string UniquePath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        for (var index = 2; index < 10000; index++)
        {
            candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem} ({Guid.NewGuid():N}){extension}");
    }

    private static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return cleaned.Trim('.');
    }

    private static bool IsPhoto(string? contentType)
        => contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsVideo(string? contentType)
        => contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;

    private sealed record ExportProgress(int Processed, int Total, string CurrentName);

    private sealed record ExportResult(int Exported, IReadOnlyList<string> Failures);
}
