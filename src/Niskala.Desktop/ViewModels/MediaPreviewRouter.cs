namespace Niskala.Desktop.ViewModels;

/// <summary>Jenis pratinjau yang dibuka saat item Gallery diklik.</summary>
public enum MediaPreviewKind
{
    Image,
    Video,
}

/// <summary>
/// Memilih pratinjau berdasarkan <c>ContentType</c> objek. Hanya prefix
/// <c>video/</c> yang membuka pemutar video; tipe lain (termasuk data lama
/// tanpa content type) tetap memakai penampil gambar seperti sebelumnya.
/// </summary>
public static class MediaPreviewRouter
{
    public static MediaPreviewKind Select(string? contentType) =>
        contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true
            ? MediaPreviewKind.Video
            : MediaPreviewKind.Image;
}
