using CommunityToolkit.Mvvm.ComponentModel;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Tampilan satu item media di grid gallery. Thumbnail di-load lazy
/// (Task 3.3); sampai itu terisi, ThumbnailBytes null dan tampilan
/// menunjukkan placeholder.
/// </summary>
public sealed partial class MediaItemViewModel : ObservableObject
{
    public MediaItemViewModel(
        string objectId,
        string name,
        string mediaType,
        long sizeBytes,
        byte[]? thumbnailBytes = null,
        string folder = "",
        bool isHidden = false)
    {
        ObjectId = objectId;
        Name = name;
        MediaType = mediaType;
        SizeBytes = sizeBytes;
        ThumbnailBytes = thumbnailBytes;
        Folder = folder ?? string.Empty;
        _isHidden = isHidden;
    }

    public string ObjectId { get; }

    public string Name { get; }

    /// <summary>Kategori utama media: "Foto" atau "Video".</summary>
    public string MediaType { get; }

    public long SizeBytes { get; }

    /// <summary>Nama folder pengguna; kosong berarti belum dikelompokkan.</summary>
    public string Folder { get; }

    public bool HasFolder => Folder.Length > 0;

    public string FolderDisplay => HasFolder ? Folder : "Tanpa folder";

    /// <summary>Disembunyikan dari tampilan Media tanpa dihapus.</summary>
    [ObservableProperty]
    private bool _isHidden;

    [ObservableProperty]
    private byte[]? _thumbnailBytes;

    public string SizeDisplay => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024} KB",
        _ => $"{SizeBytes / (1024 * 1024)} MB",
    };
}
