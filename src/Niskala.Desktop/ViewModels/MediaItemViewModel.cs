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
        byte[]? thumbnailBytes = null)
    {
        ObjectId = objectId;
        Name = name;
        MediaType = mediaType;
        SizeBytes = sizeBytes;
        ThumbnailBytes = thumbnailBytes;
    }

    public string ObjectId { get; }

    public string Name { get; }

    public string MediaType { get; }

    public long SizeBytes { get; }

    [ObservableProperty]
    private byte[]? _thumbnailBytes;

    public string SizeDisplay => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024} KB",
        _ => $"{SizeBytes / (1024 * 1024)} MB",
    };
}
