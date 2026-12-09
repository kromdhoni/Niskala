using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel layar Dashboard: statistik vault dan status integritas (PRD §6.2).
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly ObjectStorageService _storage;

    public DashboardViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    [ObservableProperty]
    private int _totalPhotos;

    [ObservableProperty]
    private int _totalVideos;

    [ObservableProperty]
    private int _totalCategories;

    [ObservableProperty]
    private long _totalSizeBytes;

    [ObservableProperty]
    private string? _lastImport;

    [ObservableProperty]
    private string? _integrityStatus;

    [ObservableProperty]
    private string? _statusMessage;

    [RelayCommand]
    private void Refresh()
    {
        try
        {
            var records = _storage.ListObjects();

            TotalPhotos = records.Count(r => IsPhoto(r.ContentType));
            TotalVideos = records.Count(r => IsVideo(r.ContentType));
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);
            LastImport = records.Any()
                ? records.Max(r => r.CreatedAt).ToString("dd MMM yyyy HH:mm")
                : "Belum ada impor";

            // Verifikasi integritas semua objek (Task 3.1 VerifyObjectIntegrity)
            var corrupt = 0;
            foreach (var record in records)
            {
                if (!_storage.VerifyObjectIntegrity(record.ObjectId))
                {
                    corrupt++;
                }
            }

            IntegrityStatus = corrupt == 0
                ? "Semua objek utuh"
                : $"{corrupt} objek rusak";

            StatusMessage = $"Dimuat: {records.Count} objek.";
        }
        catch (System.Exception error)
        {
            StatusMessage = "Gagal memuat: " + error.Message;
        }
    }

    public string SizeDisplay => TotalSizeBytes switch
    {
        < 1024 => $"{TotalSizeBytes} B",
        < 1024 * 1024 => $"{TotalSizeBytes / 1024} KB",
        _ => $"{TotalSizeBytes / (1024 * 1024)} MB",
    };

    private static bool IsPhoto(string? contentType)
    {
        return contentType?.StartsWith("image/") == true;
    }

    private static bool IsVideo(string? contentType)
    {
        return contentType?.StartsWith("video/") == true;
    }
}
