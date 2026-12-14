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
/// ViewModel layar Media Saya: dua kategori utama (Foto dan Video), folder
/// pengguna di dalam tiap kategori, sembunyikan file/folder tanpa menghapus,
/// filter pencarian, dan pembukaan item di viewer.
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    public const string KindPhotos = "Foto";
    public const string KindVideos = "Video";

    private readonly ObjectStorageService? _storage;
    private readonly List<ObjectRecord> _allRecords = new();
    private readonly List<FolderRecord> _allFolders = new();
    private readonly Dictionary<string, byte[]?> _thumbnailCache = new();

    public event EventHandler<ObjectRecord?>? ItemSelected;

    public GalleryViewModel(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    [ObservableProperty]
    private ObservableCollection<MediaItemViewModel> _items = new();

    [ObservableProperty]
    private ObservableCollection<FolderItemViewModel> _folderEntries = new();

    [ObservableProperty]
    private FolderItemViewModel? _selectedFolderEntry;

    [ObservableProperty]
    private ObservableCollection<FolderItemViewModel> _moveTargets = new();

    [ObservableProperty]
    private FolderItemViewModel? _moveTarget;

    [ObservableProperty]
    private string _selectedKind = KindPhotos;

    [ObservableProperty]
    private bool _showHidden;

    [ObservableProperty]
    private string? _searchText;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private int _photoCount;

    [ObservableProperty]
    private int _videoCount;

    [ObservableProperty]
    private bool _isAddingFolder;

    [ObservableProperty]
    private string _newFolderName = string.Empty;

    [ObservableProperty]
    private string? _emptyTitle;

    [ObservableProperty]
    private string? _emptyHint;

    [ObservableProperty]
    private string? _pendingMoveName;

    private string? _pendingMoveObjectId;

    /// <summary>True saat pengguna sedang memilih folder tujuan untuk satu item.</summary>
    public bool IsMoving => PendingMoveName is not null;

    public bool IsPhotoKind => SelectedKind == KindPhotos;

    public bool IsVideoKind => SelectedKind == KindVideos;

    public string KindLabel => SelectedKind;

    public string AllFolderLabel => $"Semua {SelectedKind}";

    public bool HasItems => Items.Count > 0;

    public bool IsFolderEmpty => Items.Count == 0;

    public string SelectedFolderLabel => SelectedFolderEntry?.Name ?? AllFolderLabel;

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
            var keepFolderId = SelectedFolderEntry?.Id ?? FolderItemViewModel.AllId;

            _allRecords.Clear();
            _allRecords.AddRange(_storage.ListObjects());

            _allFolders.Clear();
            _allFolders.AddRange(_storage.ListFolders());

            _thumbnailCache.Clear();

            Rebuild(keepFolderId);
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Memuat media", error);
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

    /// <summary>Pilih kategori utama: Foto atau Video.</summary>
    public void SelectKind(string? kind)
    {
        var normalized = string.Equals(kind, KindVideos, StringComparison.OrdinalIgnoreCase)
            ? KindVideos
            : KindPhotos;

        if (SelectedKind == normalized)
        {
            return;
        }

        SelectedKind = normalized;
        OnPropertyChanged(nameof(IsPhotoKind));
        OnPropertyChanged(nameof(IsVideoKind));
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(AllFolderLabel));

        Rebuild(FolderItemViewModel.AllId);
    }

    partial void OnSelectedFolderEntryChanged(FolderItemViewModel? value) => ApplyFilter();

    partial void OnShowHiddenChanged(bool value) => Rebuild(SelectedFolderEntry?.Id ?? FolderItemViewModel.AllId);

    partial void OnSearchTextChanged(string? value) => ApplyFilter();

    partial void OnPendingMoveNameChanged(string? value)
    {
        OnPropertyChanged(nameof(IsMoving));
    }

    #region Folder

    [RelayCommand]
    private void StartAddFolder()
    {
        NewFolderName = string.Empty;
        IsAddingFolder = true;
    }

    [RelayCommand]
    private void CancelAddFolder()
    {
        IsAddingFolder = false;
        NewFolderName = string.Empty;
    }

    [RelayCommand]
    private void SaveFolder()
    {
        var name = (NewFolderName ?? string.Empty).Trim();
        if (_storage is null)
        {
            StatusMessage = "Vault belum siap.";
            return;
        }

        if (name.Length == 0)
        {
            StatusMessage = "Nama folder belum diisi. Tulis nama folder lalu simpan.";
            return;
        }

        var folder = _storage.AddFolder(name, SelectedKind);
        if (folder is null)
        {
            StatusMessage = $"Folder \"{name}\" sudah ada di kategori {SelectedKind}. Pilih nama lain.";
            return;
        }

        IsAddingFolder = false;
        NewFolderName = string.Empty;
        StatusMessage = $"Folder \"{name}\" dibuat di {SelectedKind}.";
        LoadItems();
        SelectFolder(folder.Id);
    }

    /// <summary>Sembunyikan atau tampilkan kembali folder (berkas tidak dihapus).</summary>
    [RelayCommand]
    private void ToggleFolderHidden(FolderItemViewModel? folder)
    {
        if (folder is null || folder.IsSystemEntry || _storage is null)
        {
            return;
        }

        var target = !folder.IsHidden;
        if (_storage.SetFolderHidden(folder.Id, target))
        {
            folder.IsHidden = target;
            StatusMessage = target
                ? $"Folder \"{folder.Name}\" disembunyikan. Aktifkan \"Tampilkan tersembunyi\" untuk melihatnya lagi."
                : $"Folder \"{folder.Name}\" ditampilkan kembali.";
            Rebuild(folder.Id);
        }
        else
        {
            StatusMessage = $"Gagal mengubah folder \"{folder.Name}\". Coba lagi.";
        }
    }

    private void SelectFolder(string? folderId)
    {
        if (folderId is null)
        {
            return;
        }

        var match = FolderEntries.FirstOrDefault(f => f.Id == folderId);
        if (match is not null)
        {
            SelectedFolderEntry = match;
        }
    }

    #endregion

    #region Sembunyikan file

    /// <summary>Sembunyikan item dari tampilan Media, atau tampilkan kembali.</summary>
    [RelayCommand]
    private void ToggleItemHidden(MediaItemViewModel? item)
    {
        if (item is null || _storage is null)
        {
            return;
        }

        var target = !item.IsHidden;
        if (_storage.SetObjectHidden(item.ObjectId, target))
        {
            item.IsHidden = target;
            var record = _allRecords.FirstOrDefault(r => r.ObjectId == item.ObjectId);
            if (record is not null)
            {
                var index = _allRecords.IndexOf(record);
                _allRecords[index] = record with { IsHidden = target };
            }

            StatusMessage = target
                ? $"\"{item.Name}\" disembunyikan. Aktifkan \"Tampilkan tersembunyi\" untuk melihatnya lagi."
                : $"\"{item.Name}\" ditampilkan kembali.";
            Rebuild(SelectedFolderEntry?.Id ?? FolderItemViewModel.AllId);
        }
        else
        {
            StatusMessage = $"Gagal menyembunyikan \"{item.Name}\". Coba lagi.";
        }
    }

    #endregion

    #region Pindah ke folder

    [RelayCommand]
    private void BeginMove(MediaItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _pendingMoveObjectId = item.ObjectId;

        var targets = new List<FolderItemViewModel>
        {
            FolderItemViewModel.Remaining(item.MediaType, 0),
        };
        targets.AddRange(_allFolders
            .Where(f => string.Equals(f.Kind, item.MediaType, StringComparison.OrdinalIgnoreCase))
            .Select(f => new FolderItemViewModel(f.Id, f.Name, f.Kind, 0, f.IsHidden)));

        MoveTargets = new ObservableCollection<FolderItemViewModel>(targets);
        MoveTarget = targets[0];
        PendingMoveName = item.Name;
    }

    [RelayCommand]
    private void CommitMove()
    {
        if (_pendingMoveObjectId is null || MoveTarget is null || _storage is null)
        {
            return;
        }

        var folder = MoveTarget.IsSystemEntry ? string.Empty : MoveTarget.Name;
        if (_storage.MoveObjectToFolder(_pendingMoveObjectId, folder))
        {
            var name = PendingMoveName;
            var targetLabel = folder.Length == 0 ? "Tanpa folder" : folder;
            CancelMove();
            StatusMessage = $"\"{name}\" dipindahkan ke {targetLabel}.";
            LoadItems();
        }
        else
        {
            StatusMessage = "Gagal memindahkan item ke folder. Coba lagi.";
        }
    }

    [RelayCommand]
    private void CancelMove()
    {
        _pendingMoveObjectId = null;
        PendingMoveName = null;
        MoveTarget = null;
        MoveTargets = new ObservableCollection<FolderItemViewModel>();
    }

    #endregion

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

    #region Penyaringan

    private void Rebuild(string? keepFolderId)
    {
        PhotoCount = CountVisible(KindPhotos);
        VideoCount = CountVisible(KindVideos);

        BuildFolderEntries(keepFolderId);
        ApplyFilter();
    }

    private int CountVisible(string kind)
    {
        var hiddenFolders = HiddenFolderNames(kind);
        return _allRecords.Count(r =>
            string.Equals(KindOf(r.ContentType), kind, StringComparison.OrdinalIgnoreCase)
            && IsVisible(r, hiddenFolders));
    }

    private void BuildFolderEntries(string? keepFolderId)
    {
        var entries = new List<FolderItemViewModel>();
        var hiddenFolders = HiddenFolderNames(SelectedKind);

        var kindRecords = _allRecords
            .Where(r => string.Equals(KindOf(r.ContentType), SelectedKind, StringComparison.OrdinalIgnoreCase)
                        && IsVisible(r, hiddenFolders))
            .ToList();

        entries.Add(FolderItemViewModel.All(SelectedKind, kindRecords.Count));

        var kindFolderNames = new HashSet<string>(
            _allFolders
                .Where(f => string.Equals(f.Kind, SelectedKind, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Name),
            StringComparer.OrdinalIgnoreCase);

        var ungrouped = kindRecords.Count(r => r.Folder.Length == 0 || !kindFolderNames.Contains(r.Folder));
        entries.Add(FolderItemViewModel.Remaining(SelectedKind, ungrouped));

        foreach (var folder in _allFolders.Where(f =>
                     string.Equals(f.Kind, SelectedKind, StringComparison.OrdinalIgnoreCase)))
        {
            // Folder tersembunyi disembunyikan juga dari rel, kecuali sedang dipilih.
            if (folder.IsHidden && !ShowHidden && !string.Equals(folder.Id, keepFolderId, StringComparison.Ordinal))
            {
                continue;
            }

            var count = kindRecords.Count(r => string.Equals(r.Folder, folder.Name, StringComparison.OrdinalIgnoreCase));
            entries.Add(new FolderItemViewModel(folder.Id, folder.Name, folder.Kind, count, folder.IsHidden));
        }

        FolderEntries = new ObservableCollection<FolderItemViewModel>(entries);
        SelectedFolderEntry = entries.FirstOrDefault(e => string.Equals(e.Id, keepFolderId, StringComparison.Ordinal))
                              ?? entries[0];

        OnPropertyChanged(nameof(AllFolderLabel));
        OnPropertyChanged(nameof(SelectedFolderLabel));
    }

    private void ApplyFilter()
    {
        Items.Clear();

        var hiddenFolders = HiddenFolderNames(SelectedKind);
        var search = (SearchText ?? string.Empty).Trim();
        var folder = SelectedFolderEntry;

        IEnumerable<ObjectRecord> filtered = _allRecords.Where(r =>
            string.Equals(KindOf(r.ContentType), SelectedKind, StringComparison.OrdinalIgnoreCase)
            && IsVisible(r, hiddenFolders));

        if (folder is not null && folder.Id == FolderItemViewModel.NoneId)
        {
            var knownFolders = new HashSet<string>(
                _allFolders
                    .Where(f => string.Equals(f.Kind, SelectedKind, StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.Name),
                StringComparer.OrdinalIgnoreCase);

            filtered = filtered.Where(r => r.Folder.Length == 0 || !knownFolders.Contains(r.Folder));
        }
        else if (folder is not null && !folder.IsSystemEntry)
        {
            filtered = filtered.Where(r => string.Equals(r.Folder, folder.Name, StringComparison.OrdinalIgnoreCase));
        }

        if (search.Length > 0)
        {
            filtered = filtered.Where(r => (r.Name ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var record in filtered.ToList())
        {
            Items.Add(new MediaItemViewModel(
                record.ObjectId,
                record.Name,
                KindOf(record.ContentType),
                record.SizeBytes,
                GetThumbnail(record),
                record.Folder,
                record.IsHidden));
        }

        UpdateStatus(search, folder);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsFolderEmpty));
        OnPropertyChanged(nameof(SelectedFolderLabel));
    }

    private void UpdateStatus(string search, FolderItemViewModel? folder)
    {
        var parts = new List<string> { $"{Items.Count} {SelectedKind.ToLowerInvariant()}" };

        if (folder is not null && !folder.IsSystemEntry)
        {
            parts.Add($"folder \"{folder.Name}\"");
        }
        else if (folder is not null && folder.Id == FolderItemViewModel.NoneId)
        {
            parts.Add("tanpa folder");
        }

        if (search.Length > 0)
        {
            parts.Add($"pencarian \"{search}\"");
        }

        if (ShowHidden)
        {
            parts.Add("termasuk yang disembunyikan");
        }

        StatusMessage = string.Join(" · ", parts) + ".";

        EmptyTitle = folder switch
        {
            { Id: FolderItemViewModel.NoneId } => "Belum ada media tanpa folder",
            { IsSystemEntry: false } => $"Folder \"{folder.Name}\" masih kosong",
            _ => "Tidak ada media untuk ditampilkan",
        };

        EmptyHint = folder switch
        {
            { Id: FolderItemViewModel.NoneId } => "Semua media di kategori ini sudah dikelompokkan ke folder.",
            { IsSystemEntry: false } => "Pindahkan media ke folder ini lewat tombol folder pada kartu media.",
            _ => ShowHidden
                ? "Impor foto atau video, atau ubah filter pencarian."
                : "Impor foto atau video, buat folder, atau ubah filter pencarian.",
        };
    }

    private bool IsVisible(ObjectRecord record, HashSet<string> hiddenFolders)
    {
        if (ShowHidden)
        {
            return true;
        }

        return !record.IsHidden
               && (record.Folder.Length == 0 || !hiddenFolders.Contains(record.Folder));
    }

    /// <summary>
    /// Nama folder tersembunyi untuk satu kategori. Nama folder unik per
    /// kategori, sedangkan objek hanya menyimpan nama foldernya — jadi
    /// penyaringan harus memakai kategori yang sedang dibuka.
    /// </summary>
    private HashSet<string> HiddenFolderNames(string kind)
        => new(
            _allFolders
                .Where(f => f.IsHidden && string.Equals(f.Kind, kind, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Name),
            StringComparer.OrdinalIgnoreCase);

    #endregion

    private byte[]? GetThumbnail(ObjectRecord record)
    {
        if (!string.Equals(KindOf(record.ContentType), KindPhotos, StringComparison.OrdinalIgnoreCase)
            || _storage is null)
        {
            return null;
        }

        if (_thumbnailCache.TryGetValue(record.ObjectId, out var cached))
        {
            return cached;
        }

        byte[]? thumbnail = null;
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
        return thumbnail;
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

    private static string KindOf(string? contentType)
    {
        return contentType switch
        {
            var ct when ct?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true => KindPhotos,
            var ct when ct?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true => KindVideos,
            var ct when ct?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true => "Audio",
            _ => "Berkas",
        };
    }
}
