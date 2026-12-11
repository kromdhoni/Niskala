using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Desktop.Logging;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel layar Gallery: daftar media item dalam grid, dengan filter
/// kategori dan pemilihan item untuk pembuka media (Task 3.3).
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    private readonly ObjectStorageService? _storage;
    private readonly List<ObjectRecord> _allRecords = new();
    private readonly Dictionary<string, byte[]?> _thumbnailCache = new();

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
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        IsLoading = true;
        try
        {
            _allRecords.Clear();
            Items.Clear();
            _thumbnailCache.Clear();

            foreach (var record in _storage.ListObjects())
            {
                _allRecords.Add(record);
            }

            ApplyFilter();
            StatusMessage = $"{Items.Count} item dimuat.";
        }
        catch (Exception)
        {
            StatusMessage = "Gagal memuat media. Pastikan vault masih terbuka, lalu coba lagi.";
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
            byte[]? thumbnail = null;
            if (mediaType == "Foto" && _storage is not null
                && !_thumbnailCache.TryGetValue(record.ObjectId, out thumbnail))
            {
                try
                {
                    using var stream = _storage.OpenObject(record.ObjectId);
                    thumbnail = CreateThumbnailBytes(stream, record.SizeBytes);
                }
                catch (Exception error)
                {
                    SafeLog.LogFailure("Membuat thumbnail gallery", error);
                }

                _thumbnailCache[record.ObjectId] = thumbnail;
            }

            Items.Add(new MediaItemViewModel(
                record.ObjectId,
                record.Name,
                mediaType,
                record.SizeBytes,
                thumbnail));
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

    public IReadOnlyList<string> GetCategories() => _storage?.GetObjectCategories() ?? Array.Empty<string>();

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
        if (_storage is null)
        {
            return false;
        }

        var ok = _storage.UpdateObjectCategory(objectId, categoryName);
        if (ok)
        {
            LoadItems();
        }
        return ok;
    }

    private const long MaxThumbnailSourceBytes = 32L * 1024 * 1024;
    private const int MaxThumbnailWidth = 320;

    /// <summary>
    /// Buat thumbnail PNG kecil dari stream gambar terdekripsi. Sumber
    /// dibatasi agar dekripsi tidak membengkak di memori; kegagalan decode
    /// menghasilkan null sehingga kartu tetap tampil dengan placeholder.
    /// </summary>
    internal static byte[]? CreateThumbnailBytes(Stream source, long declaredSizeBytes)
    {
        if (declaredSizeBytes > MaxThumbnailSourceBytes)
        {
            return null;
        }

        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > MaxThumbnailSourceBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            if (buffer.Length == 0)
            {
                return null;
            }

            buffer.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = MaxThumbnailWidth;
            image.StreamSource = buffer;
            image.EndInit();
            image.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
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
