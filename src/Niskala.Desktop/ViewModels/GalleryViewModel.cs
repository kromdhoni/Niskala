using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel layar Gallery: daftar media item dalam grid, dengan filter
/// kategori dan pemilihan item untuk pembuka media (Task 3.3).
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    private readonly ObjectStorageService _storage;
    private readonly List<ObjectRecord> _allRecords = new();

    public event EventHandler<ObjectRecord?>? ItemSelected;

    public GalleryViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    [ObservableProperty]
    private ObservableCollection<MediaItemViewModel> _items = new();

    [ObservableProperty]
    private string? _filterCategory;

    [ObservableProperty]
    private string? _searchText;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isLoading;

    public void LoadItems()
    {
        IsLoading = true;
        try
        {
            _allRecords.Clear();
            Items.Clear();

            foreach (var record in _storage.ListObjects())
            {
                _allRecords.Add(record);
            }

            ApplyFilter();
            StatusMessage = $"{Items.Count} item dimuat.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void SelectItem(MediaItemViewModel? item)
    {
        if (item is null)
        {
            ItemSelected?.Invoke(this, null);
            return;
        }

        var record = _allRecords.FirstOrDefault(r => r.ObjectId == item.ObjectId);
        ItemSelected?.Invoke(this, record);
    }

    partial void OnFilterCategoryChanged(string? value)
    {
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string? value)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Items.Clear();

        var search = (SearchText ?? string.Empty).Trim();
        var category = FilterCategory;

        var filtered = _allRecords.Where(r =>
        {
            var matchCategory = string.IsNullOrWhiteSpace(category)
                || string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase);
            var matchName = string.IsNullOrWhiteSpace(search)
                || (r.Name ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase);
            return matchCategory && matchName;
        }).ToList();

        foreach (var record in filtered)
        {
            var mediaType = GuessMediaType(record.ContentType);
            Items.Add(new MediaItemViewModel(
                record.ObjectId,
                record.Name,
                mediaType,
                record.SizeBytes));
        }

        var filterDesc = new List<string>();
        if (!string.IsNullOrWhiteSpace(category))
        {
            filterDesc.Add($"kategori '{category}'");
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            filterDesc.Add($"pencarian '{search}'");
        }

        StatusMessage = $"{Items.Count} item" + (filterDesc.Count > 0
            ? $" ({string.Join(" dan ", filterDesc)})"
            : ".");
    }

    public IReadOnlyList<string> GetCategories() => _storage.GetObjectCategories();

    /// <summary>Pindahkan item ke Secure Trash (soft delete).</summary>
    [RelayCommand]
    private void MoveToTrash(MediaItemViewModel? item)
    {
        if (item is null || _storage is null)
        {
            return;
        }

        if (_storage.SoftDeleteObject(item.ObjectId))
        {
            LoadItems();
            StatusMessage = "Dipindahkan ke Trash: " + item.Name;
        }
        else
        {
            StatusMessage = "Gagal memindahkan ke Trash.";
        }
    }

    public bool UpdateObjectCategory(string objectId, string categoryName)
    {
        var ok = _storage.UpdateObjectCategory(objectId, categoryName);
        if (ok)
        {
            LoadItems();
        }
        return ok;
    }

    private static string GuessMediaType(string? contentType)
    {
        return contentType switch
        {
            var ct when ct?.StartsWith("image/") == true => "Foto",
            var ct when ct?.StartsWith("video/") == true => "Video",
            var ct when ct?.StartsWith("audio/") == true => "Audio",
            _ => "Berkas",
        };
    }

}
