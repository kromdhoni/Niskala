using System;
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
    private readonly ObjectStorageService _storage;

    public SecurityCenterViewModel(ObjectStorageService storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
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
    private string _statusMessage;

    [ObservableProperty]
    private bool _isScanning;

    [RelayCommand]
    private void ScanIntegrity()
    {
        IsScanning = true;
        try
        {
            var records = _storage.ListObjects();
            TotalObjects = records.Count;
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);

            int healthy = 0, corrupt = 0;
            foreach (var record in records)
            {
                if (_storage.VerifyObjectIntegrity(record.ObjectId))
                {
                    healthy++;
                }
                else
                {
                    corrupt++;
                }
            }

            HealthyObjects = healthy;
            CorruptObjects = corrupt;
            IntegrityStatus = corrupt == 0
                ? $"Semua {healthy} objek utuh"
                : $"{corrupt} dari {healthy + corrupt} objek RUSAK";
            StatusMessage = $"Integritas terverifikasi: {healthy} utuh, {corrupt} rusak.";
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal memindai integritas: " + error.Message;
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void RefreshStats()
    {
        try
        {
            var records = _storage.ListObjects();
            TotalObjects = records.Count;
            TotalCategories = records.Select(r => r.Category).Distinct().Count();
            TotalSizeBytes = records.Sum(r => r.SizeBytes);
            StatusMessage = $"Statistik dimuat: {records.Count} objek.";
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal memuat statistik: " + error.Message;
        }
    }

    public string SizeDisplay => TotalSizeBytes switch
    {
        < 1024 => $"{TotalSizeBytes} B",
        < 1024 * 1024 => $"{TotalSizeBytes / 1024} KB",
        _ => $"{TotalSizeBytes / (1024 * 1024)} MB",
    };
}
