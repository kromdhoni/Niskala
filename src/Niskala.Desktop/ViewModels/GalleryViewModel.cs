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

    [RelayCommand]
    private void SelectItem(MediaItemViewModel? item)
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

    private void ApplyFilter()
    {
        Items.Clear();

        var filtered = string.IsNullOrWhiteSpace(FilterCategory)
            ? _allRecords
            : _allRecords.Where(r => r.Category == FilterCategory).ToList();

        foreach (var record in filtered)
        {
            var mediaType = GuessMediaType(record.ContentType);
            Items.Add(new MediaItemViewModel(
                record.ObjectId,
                record.Name,
                mediaType,
                record.SizeBytes));
        }

        StatusMessage = $"{Items.Count} item{(string.IsNullOrWhiteSpace(FilterCategory) ? "" : $" dalam kategori '{FilterCategory}'")}.";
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

    public IEnumerable<string> GetCategories()
    {
        return _allRecords
            .Select(r => r.Category)
            .Distinct()
            .OrderBy(c => c);
    }
}
