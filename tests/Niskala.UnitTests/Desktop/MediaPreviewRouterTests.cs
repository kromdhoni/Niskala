using Niskala.Desktop.ViewModels;

namespace Niskala.UnitTests.Desktop;

/// <summary>
/// Uji pemilihan pratinjau dari tipe konten: video membuka pemutar video,
/// selain itu tetap penampil gambar seperti perilaku sebelumnya.
/// </summary>
public sealed class MediaPreviewRouterTests
{
    [Theory]
    [InlineData("video/mp4", MediaPreviewKind.Video)]
    [InlineData("VIDEO/AVI", MediaPreviewKind.Video)]
    [InlineData("video/x-matroska", MediaPreviewKind.Video)]
    [InlineData("image/png", MediaPreviewKind.Image)]
    [InlineData("audio/mpeg", MediaPreviewKind.Image)]
    [InlineData(null, MediaPreviewKind.Image)]
    [InlineData("video", MediaPreviewKind.Image)]
    public void Select_UsesContentTypePrefix(string? contentType, MediaPreviewKind expected)
    {
        Assert.Equal(expected, MediaPreviewRouter.Select(contentType));
    }
}
