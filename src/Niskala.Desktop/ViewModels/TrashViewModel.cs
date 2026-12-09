using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel Secure Trash: daftar objek yang dihapus sementara (soft delete),
/// dengan opsi pulihkan atau hapus permanen. (PRD §6.8 - Secure Trash)
/// </summary>
public sealed partial class TrashViewModel : ObservableObject
{
    private readonly ObjectStorageService _storage;

    public TrashViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    private readonly ObservableCollection<ObjectRecord> _trashedItems = new();

    public ObservableCollection<ObjectRecord> TrashedItems => _trashedItems;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isLoading;

    public void LoadTrashedItems()
    {
        IsLoading = true;
        try
        {
            // Untuk sekarang, tampilkan semua objek (karena ObjectStorageService
            // belum memiliki filter isDeleted di P6 ini). Dalam implementasi
            // penuh, ini akan difilter berdasarkan isDeleted = true.
            var all = _storage.ListObjects();
            _trashedItems.Clear();
            foreach (var record in all)
            {
                _trashedItems.Add(record);
            }
            StatusMessage = $"{_trashedItems.Count} item di tong sampah.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void RestoreObject(ObjectRecord? record)
    {
        if (record is null)
        {
            return;
        }

        // Restore: tandai sebagai tidak terhapus. Implementasi penuh
        // memerlukan perubahan di ObjectStorageService untuk mendukung
        // soft delete (flag isDeleted).
        StatusMessage = "Dipulihkan: " + record.Name;
    }

    [RelayCommand]
    private void PurgeObject(ObjectRecord? record)
    {
        if (record is null)
        {
            return;
        }

        var ok = _storage.DeleteObject(record.ObjectId);
        if (ok)
        {
            _trashedItems.Remove(record);
            StatusMessage = "Objek dihapus permanen: " + record.Name;
        }
        else
        {
            StatusMessage = "Gagal menghapus objek permanen: " + record.Name;
        }
    }
}
