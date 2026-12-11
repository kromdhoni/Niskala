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
    private readonly ObjectStorageService? _storage;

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
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        IsLoading = true;
        try
        {
            _trashedItems.Clear();
            foreach (var record in _storage.ListTrashedObjects())
            {
                _trashedItems.Add(record);
            }

            StatusMessage = _trashedItems.Count == 0
                ? "Tong sampah kosong — objek yang dihapus akan muncul di sini."
                : $"{_trashedItems.Count} item di tong sampah.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void RestoreObject(ObjectRecord? record)
    {
        if (record is null || _storage is null)
        {
            return;
        }

        if (_storage.RestoreObject(record.ObjectId))
        {
            _trashedItems.Remove(record);
            StatusMessage = "Dipulihkan ke galeri: " + record.Name;
        }
        else
        {
            StatusMessage = "Gagal memulihkan: " + record.Name;
        }
    }

    [RelayCommand]
    private void PurgeObject(ObjectRecord? record)
    {
        if (record is null || _storage is null)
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
