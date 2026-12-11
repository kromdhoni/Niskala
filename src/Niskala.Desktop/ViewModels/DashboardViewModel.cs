using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel layar Dashboard: statistik vault, status integritas, aktivitas
/// terbaru yang nyata (dari catatan objek), dan pintasan aksi (PRD §6.2).
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private const int CollapsedActivityCount = 4;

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

    [ObservableProperty]
    private bool _isActivitiesExpanded;

    [ObservableProperty]
    private string? _integrityAlert;

    public ObservableCollection<ActivityItemViewModel> AllActivities { get; } = new();

    public ObservableCollection<ActivityItemViewModel> VisibleActivities { get; } = new();

    public bool HasActivities => AllActivities.Count > 0;

    public string ActivitiesToggleLabel => IsActivitiesExpanded ? "Lebih Sedikit" : "Lihat Semua";

    partial void OnIsActivitiesExpandedChanged(bool value)
    {
        BuildVisibleActivities();
        OnPropertyChanged(nameof(ActivitiesToggleLabel));
    }

    [RelayCommand]
    private void Refresh()
    {
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        try
        {
            var records = _storage.ListObjects();

            TotalPhotos = records.Count(r => IsPhoto(r.ContentType));
            TotalVideos = records.Count(r => IsVideo(r.ContentType));
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);
            OnPropertyChanged(nameof(SizeDisplay));
            LastImport = records.Any()
                ? ToLocal(records.Max(r => r.CreatedAt)).ToString("dd MMM yyyy HH:mm")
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
            IntegrityAlert = corrupt == 0
                ? null
                : $"{corrupt} objek rusak — periksa di Keamanan";

            StatusMessage = $"Dimuat: {records.Count} objek.";

            BuildActivities(records);
        }
        catch (System.Exception error)
        {
            StatusMessage = "Gagal memuat data. Pastikan vault masih terbuka, lalu coba lagi.";
        }
    }

    /// <summary>
    /// Aktivitas diturunkan dari catatan objek yang nyata: dikelompokkan per
    /// hari dan jenis media, diurutkan dari yang terbaru.
    /// </summary>
    private void BuildActivities(IEnumerable<ObjectRecord> records)
    {
        AllActivities.Clear();

        var groups = records
            .GroupBy(r => new { Day = ToLocal(r.CreatedAt).Date, Kind = KindOf(r.ContentType) })
            .ToList();

        foreach (var group in groups.OrderByDescending(g => g.Max(r => r.CreatedAt)))
        {
            var latestUtc = group.Max(r => r.CreatedAt);
            var latestRecord = group.First(r => r.CreatedAt == latestUtc);
            var title = group.Count() == 1
                ? $"Mengimpor {latestRecord.Name}"
                : $"Mengimpor {group.Count()} {group.Key.Kind} baru";

            AllActivities.Add(new ActivityItemViewModel(
                group.Key.Kind,
                title,
                FormatTime(latestUtc),
                FormatBytes(group.Sum(r => r.SizeBytes))));
        }

        BuildVisibleActivities();
        OnPropertyChanged(nameof(HasActivities));
    }

    private void BuildVisibleActivities()
    {
        VisibleActivities.Clear();

        var source = IsActivitiesExpanded
            ? AllActivities.AsEnumerable()
            : AllActivities.Take(CollapsedActivityCount);

        foreach (var item in source)
        {
            VisibleActivities.Add(item);
        }
    }

    public string SizeDisplay => FormatBytes(TotalSizeBytes);

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024 * 1024)} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.#} GB",
    };

    private static DateTime ToLocal(DateTime utc) => utc.Kind switch
    {
        DateTimeKind.Utc => utc.ToLocalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime(),
        _ => utc,
    };

    private static string FormatTime(DateTime utc)
    {
        var local = ToLocal(utc);
        var now = DateTime.Now;

        if (local.Date == now.Date)
        {
            return $"Hari ini, {local:HH:mm}";
        }

        if (local.Date == now.Date.AddDays(-1))
        {
            return $"Kemarin, {local:HH:mm}";
        }

        return $"{local:dd MMM}, {local:HH:mm}";
    }

    private static string KindOf(string? contentType)
    {
        if (IsPhoto(contentType))
        {
            return "foto";
        }

        return IsVideo(contentType) ? "video" : "dokumen";
    }

    private static bool IsPhoto(string? contentType)
    {
        return contentType?.StartsWith("image/") == true;
    }

    private static bool IsVideo(string? contentType)
    {
        return contentType?.StartsWith("video/") == true;
    }
}
