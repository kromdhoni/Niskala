using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel Security Center: status enkripsi, integritas objek, dan manajemen kunci.
/// (PRD §8 - Security Center, Integrity Scanner, Recovery Key)
/// </summary>
public sealed partial class SecurityCenterViewModel : ObservableObject
{
    private readonly ObjectStorageService? _storage;

    public SecurityCenterViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    [ObservableProperty]
    private int _totalObjects;

    [ObservableProperty]
    private int _totalCategories;

    [ObservableProperty]
    private long _totalSizeBytes;

    [ObservableProperty]
    private int _healthyObjects;

    [ObservableProperty]
    private int _corruptObjects;

    [ObservableProperty]
    private string _integrityStatus = "Belum diperiksa";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private ObservableCollection<string> _corruptObjectNames = new();

    /// <summary>True when at least one object failed integrity verification.</summary>
    public bool HasCorruptObjects => CorruptObjectNames.Count > 0;

    [RelayCommand]
    private void ScanIntegrity()
    {
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        IsScanning = true;
        try
        {
            var records = _storage.ListObjects();
            TotalObjects = records.Count;
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);

            int healthy = 0, corrupt = 0;
            var corruptNames = new List<string>();
            foreach (var record in records)
            {
                if (_storage.VerifyObjectIntegrity(record.ObjectId))
                {
                    healthy++;
                }
                else
                {
                    corrupt++;
                    corruptNames.Add(record.Name);
                }
            }

            HealthyObjects = healthy;
            CorruptObjects = corrupt;
            CorruptObjectNames = new ObservableCollection<string>(corruptNames);
            IntegrityStatus = corrupt == 0
                ? $"Semua {healthy} objek utuh"
                : $"{corrupt} dari {healthy + corrupt} objek RUSAK";
            StatusMessage = $"Integritas terverifikasi: {healthy} utuh, {corrupt} rusak.";
        }
        catch (Exception)
        {
            StatusMessage = "Gagal memindai integritas. Coba lagi; bila berlanjut, periksa objek di Keamanan.";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void RefreshStats()
    {
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        try
        {
            var records = _storage.ListObjects();
            TotalObjects = records.Count;
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);
            StatusMessage = $"Statistik dimuat: {records.Count} objek.";
        }
        catch (Exception)
        {
            StatusMessage = "Gagal memuat statistik. Muat ulang halaman ini untuk mencoba lagi.";
        }
    }

    public string SizeDisplay => TotalSizeBytes switch
    {
        < 1024 => $"{TotalSizeBytes} B",
        < 1024 * 1024 => $"{TotalSizeBytes / 1024} KB",
        _ => $"{TotalSizeBytes / (1024 * 1024)} MB",
    };
}
