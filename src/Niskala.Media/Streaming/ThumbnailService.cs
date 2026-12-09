using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Niskala.Media.Streaming;

/// <summary>
/// Menghasilkan thumbnail dari stream gambar tanpa menyimpan plaintext
/// ke disk (PRD §6.5, §7.4). Hasilnya adalah byte[] PNG di memori.
/// </summary>
public sealed class ThumbnailService : IDisposable
{
    private const int DefaultMaxDimension = 320;
    private const int DefaultQuality = 80;

    private readonly int _maxDimension;
    private readonly int _quality;
    private bool _disposed;

    public ThumbnailService(int maxDimension = DefaultMaxDimension, int quality = DefaultQuality)
    {
        if (maxDimension <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDimension));
        }

        if (quality < 1 || quality > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(quality));
        }

        _maxDimension = maxDimension;
        _quality = quality;
    }

    /// <summary>
    /// Menghasilkan thumbnail PNG dari stream gambar. Stream harus dapat
    /// dibaca dan berisi format gambar yang didukung (JPEG, PNG, BMP, GIF).
    /// Tidak ada file yang ditulis ke disk.
    /// </summary>
    public byte[] GenerateThumbnail(Stream imageStream)
    {
        ArgumentNullException.ThrowIfNull(imageStream);

        if (!imageStream.CanRead)
        {
            throw new ArgumentException("Stream gambar harus dapat dibaca.", nameof(imageStream));
        }

        using var sourceImage = Image.FromStream(imageStream);
        var (newWidth, newHeight) = CalculateDimensions(sourceImage.Width, sourceImage.Height);

        using var thumbnail = new Bitmap(newWidth, newHeight);
        using var graphics = Graphics.FromImage(thumbnail);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        graphics.DrawImage(sourceImage, 0, 0, newWidth, newHeight);

        using var ms = new MemoryStream();
        thumbnail.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static (int Width, int Height) CalculateDimensions(int originalWidth, int originalHeight)
    {
        if (originalWidth <= 0 || originalHeight <= 0)
        {
            return (1, 1);
        }

        var scale = Math.Min(
            (double)DefaultMaxDimension / originalWidth,
            (double)DefaultMaxDimension / originalHeight);

        if (scale >= 1.0)
        {
            return (originalWidth, originalHeight);
        }

        return ((int)Math.Round(originalWidth * scale), (int)Math.Round(originalHeight * scale));
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }
}
