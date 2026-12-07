using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Spike.Core;

/// <summary>
/// Metadata for a generated plaintext AVI/MJPEG file.
/// </summary>
public sealed record GeneratedMedia(
    string PlaintextPath,
    long SizeBytes,
    int FrameCount,
    int Width,
    int Height,
    int Fps,
    byte[] CanaryPattern);

/// <summary>
/// Writes a deterministic, visually checkable AVI/MJPEG file to disk.
/// Frames are rendered with WPF and encoded as JPEG at a fixed quality; the
/// file is streamed straight to a <see cref="FileStream"/> and never buffered
/// in full.
/// </summary>
public sealed class AviMjpegGenerator
{
    /// <summary>
    /// Fixed JPEG quality used for every frame. Documented and intentionally
    /// constant so frame sizes (and therefore the estimated frame count) are
    /// reproducible for the same inputs.
    /// </summary>
    public const int JpegQuality = 75;

    /// <summary>Canary is embedded as a JPEG COM segment every 30th frame.</summary>
    public const int CanaryFrameInterval = 30;

    /// <summary>A JUNK chunk carrying the canary is emitted roughly every 8 MiB of movi data.</summary>
    public const int JunkIntervalBytes = 8 * 1024 * 1024;

    private const uint AviHasIndex = 0x00000010;
    private const uint AviKeyFrame = 0x00000010;
    private const int AvihPayloadSize = 56;
    private const int StrhPayloadSize = 56;
    private const int StrfPayloadSize = 40;
    private const int StrlListPayloadSize = 4 + (8 + StrhPayloadSize) + (8 + StrfPayloadSize);
    private const int HdrlListPayloadSize = 4 + (8 + AvihPayloadSize) + (8 + StrlListPayloadSize);

    public GeneratedMedia Generate(
        string outputPath,
        int width,
        int height,
        int fps,
        long targetBytes,
        byte[] canaryPattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        ArgumentNullException.ThrowIfNull(canaryPattern);

        if (width < 1 || width > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be between 1 and 65535.");
        }

        if (height < 1 || height > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be between 1 and 65535.");
        }

        if (fps < 1 || fps > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(fps), "Fps must be between 1 and 1,000,000.");
        }

        if (targetBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(targetBytes), "Target size must be positive.");
        }

        if (canaryPattern.Length == 0)
        {
            throw new ArgumentException("The canary pattern must not be empty.", nameof(canaryPattern));
        }

        if (canaryPattern.Length + 2 > ushort.MaxValue)
        {
            throw new ArgumentException("The canary pattern is too long for a JPEG COM segment.", nameof(canaryPattern));
        }

        // Render frame 0 first so the frame count can be estimated from a real
        // encoded size rather than a guess. Its moving bar sits at position 0
        // regardless of the eventual frame count, so the measured bytes are the
        // exact bytes used later for frame 0.
        var firstJpeg = RenderFrame(0, frameCountHint: 1, width, height, fps, canaryPattern);

        // Initial estimate: how many first-frame-sized JPEGs fit in targetBytes.
        // The writer keeps rendering (and measuring each real frame) until the
        // movi payload reaches targetBytes, so the estimate is only a capacity
        // hint and the overshoot stays bounded by the final frame's size.
        var estimatedFrameCount = targetBytes / Math.Max(1, firstJpeg.Length);
        var frameCountHint = (int)Math.Clamp(estimatedFrameCount, 1, MaxFrameCount());

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"Output directory does not exist: {directory}");
        }

        using var stream = new FileStream(
            outputPath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 64 * 1024);

        WriteHeader(stream, width, height, fps, frameCountHint, firstJpeg.Length);
        var (offsets, lengths, maxFrameSize) = WriteMovi(
            stream,
            width,
            height,
            fps,
            targetBytes,
            frameCountHint,
            canaryPattern,
            firstJpeg);
        var frameCount = offsets.Length;
        WriteIndex(stream, offsets, lengths);
        PatchHeader(stream, frameCount, fps, maxFrameSize);

        stream.Flush(flushToDisk: true);
        var sizeBytes = stream.Length;

        return new GeneratedMedia(
            Path.GetFullPath(outputPath),
            sizeBytes,
            frameCount,
            width,
            height,
            fps,
            canaryPattern);
    }

    private static int MaxFrameCount()
    {
        // idx1 stores 16 bytes per frame and its chunk size is a uint32.
        return (int)Math.Min(int.MaxValue, uint.MaxValue / 16);
    }

    private static void WriteHeader(
        Stream stream,
        int width,
        int height,
        int fps,
        int frameCount,
        int firstFrameSize)
    {
        WriteFourCc(stream, "RIFF");
        WriteU32(stream, 0); // patched once the final length is known
        WriteFourCc(stream, "AVI ");

        WriteFourCc(stream, "LIST");
        WriteU32(stream, HdrlListPayloadSize);
        WriteFourCc(stream, "hdrl");

        WriteFourCc(stream, "avih");
        WriteU32(stream, AvihPayloadSize);
        WriteU32(stream, MicrosecondsPerFrame(fps));
        WriteU32(stream, 0); // dwMaxBytesPerSec, patched
        WriteU32(stream, 0); // dwPaddingGranularity
        WriteU32(stream, AviHasIndex);
        WriteU32(stream, (uint)frameCount);
        WriteU32(stream, 0); // dwInitialFrames
        WriteU32(stream, 1); // dwStreams
        WriteU32(stream, (uint)Math.Max(firstFrameSize, 0)); // dwSuggestedBufferSize, patched
        WriteU32(stream, (uint)width);
        WriteU32(stream, (uint)height);
        WriteU32(stream, 0);
        WriteU32(stream, 0);
        WriteU32(stream, 0);
        WriteU32(stream, 0);

        WriteFourCc(stream, "LIST");
        WriteU32(stream, StrlListPayloadSize);
        WriteFourCc(stream, "strl");

        WriteFourCc(stream, "strh");
        WriteU32(stream, StrhPayloadSize);
        WriteFourCc(stream, "vids");
        WriteFourCc(stream, "MJPG");
        WriteU32(stream, 0); // dwFlags
        WriteU16(stream, 0); // wPriority
        WriteU16(stream, 0); // wLanguage
        WriteU32(stream, 0); // dwInitialFrames
        WriteU32(stream, 1); // dwScale
        WriteU32(stream, (uint)fps); // dwRate
        WriteU32(stream, 0); // dwStart
        WriteU32(stream, (uint)frameCount); // dwLength
        WriteU32(stream, (uint)firstFrameSize); // dwSuggestedBufferSize, patched
        WriteU32(stream, uint.MaxValue); // dwQuality (default)
        WriteU32(stream, 0); // dwSampleSize
        WriteU16(stream, 0);
        WriteU16(stream, 0);
        WriteU16(stream, (ushort)width);
        WriteU16(stream, (ushort)height);

        WriteFourCc(stream, "strf");
        WriteU32(stream, StrfPayloadSize);
        WriteU32(stream, 40); // biSize
        WriteU32(stream, (uint)width);
        WriteU32(stream, (uint)height);
        WriteU16(stream, 1); // biPlanes
        WriteU16(stream, 24); // biBitCount
        WriteFourCc(stream, "MJPG");
        WriteU32(stream, (uint)((long)width * height * 3)); // biSizeImage
        WriteU32(stream, 0); // biXPelsPerMeter
        WriteU32(stream, 0); // biYPelsPerMeter
        WriteU32(stream, 0); // biClrUsed
        WriteU32(stream, 0); // biClrImportant
    }

    private static (uint[] Offsets, int[] Lengths, int MaxFrameSize) WriteMovi(
        Stream stream,
        int width,
        int height,
        int fps,
        long targetBytes,
        int frameCountHint,
        byte[] canaryPattern,
        byte[] firstJpeg)
    {
        WriteFourCc(stream, "LIST");
        var moviSizePosition = stream.Position;
        WriteU32(stream, 0); // patched after the last chunk
        WriteFourCc(stream, "movi");
        var moviFourCcPosition = moviSizePosition + 4;

        var capacity = Math.Min(frameCountHint, 1_000_000);
        var offsets = new List<uint>(capacity);
        var lengths = new List<int>(capacity);
        var maxFrameSize = 0;
        long moviBytes = 0;
        long bytesSinceJunk = 0;

        for (var index = 0; index < MaxFrameCount(); index++)
        {
            var jpeg = index == 0
                ? firstJpeg
                : RenderFrame(index, frameCountHint, width, height, fps, canaryPattern);

            maxFrameSize = Math.Max(maxFrameSize, jpeg.Length);
            var chunkPosition = stream.Position;
            var offset = chunkPosition - moviFourCcPosition;
            if (offset > uint.MaxValue)
            {
                throw new IOException("The generated AVI exceeds the 4 GiB RIFF addressing limit.");
            }

            offsets.Add((uint)offset);
            lengths.Add(jpeg.Length);
            WriteFourCc(stream, "00dc");
            WriteU32(stream, (uint)jpeg.Length);
            stream.Write(jpeg, 0, jpeg.Length);
            if ((jpeg.Length & 1) != 0)
            {
                stream.WriteByte(0);
            }

            var chunkBytes = 8 + jpeg.Length + (jpeg.Length & 1);
            moviBytes += chunkBytes;
            bytesSinceJunk += chunkBytes;
            if (bytesSinceJunk >= JunkIntervalBytes)
            {
                WriteJunkCanary(stream, canaryPattern);
                bytesSinceJunk = 0;
            }

            if (moviBytes >= targetBytes)
            {
                break;
            }
        }

        var moviEnd = stream.Position;
        var moviPayloadSize = moviEnd - moviFourCcPosition; // includes the 'movi' fourcc
        if (moviPayloadSize > uint.MaxValue)
        {
            throw new IOException("The generated movi list exceeds the 4 GiB RIFF limit.");
        }

        var endPosition = stream.Position;
        stream.Position = moviSizePosition;
        WriteU32(stream, (uint)moviPayloadSize);
        stream.Position = endPosition;

        return (offsets.ToArray(), lengths.ToArray(), maxFrameSize);
    }

    private static void WriteJunkCanary(Stream stream, byte[] canaryPattern)
    {
        WriteFourCc(stream, "JUNK");
        WriteU32(stream, (uint)canaryPattern.Length);
        stream.Write(canaryPattern, 0, canaryPattern.Length);
        if ((canaryPattern.Length & 1) != 0)
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteIndex(Stream stream, uint[] offsets, int[] lengths)
    {
        WriteFourCc(stream, "idx1");
        WriteU32(stream, (uint)(offsets.Length * 16));

        for (var index = 0; index < offsets.Length; index++)
        {
            WriteFourCc(stream, "00dc");
            WriteU32(stream, AviKeyFrame);
            WriteU32(stream, offsets[index]);
            WriteU32(stream, (uint)lengths[index]); // dwChunkLength
        }
    }

    private static void PatchHeader(Stream stream, int frameCount, int fps, int maxFrameSize)
    {
        var endPosition = stream.Position;

        // avih payload starts at 12 (RIFF) + 12 (LIST/hdrl) + 8 (chunk header) = 32.
        const long avihPayload = 32;
        // strh payload starts at avihPayload + 56 + 12 (LIST/strl) + 8 (strh header).
        const long strhPayload = avihPayload + AvihPayloadSize + 12 + 8;

        stream.Position = avihPayload + 4;
        WriteU32(stream, (uint)Math.Min(uint.MaxValue, (long)maxFrameSize * fps));
        stream.Position = avihPayload + 16;
        WriteU32(stream, (uint)frameCount);
        stream.Position = avihPayload + 28;
        WriteU32(stream, (uint)maxFrameSize);

        stream.Position = strhPayload + 32;
        WriteU32(stream, (uint)frameCount);
        stream.Position = strhPayload + 36;
        WriteU32(stream, (uint)maxFrameSize);

        stream.Position = 4;
        WriteU32(stream, (uint)(endPosition - 8));
        stream.Position = endPosition;
    }

    private static uint MicrosecondsPerFrame(int fps)
    {
        return (uint)Math.Max(1, 1_000_000L / fps);
    }

    private static byte[] RenderFrame(
        int frameIndex,
        int frameCountHint,
        int width,
        int height,
        int fps,
        byte[] canaryPattern)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var statistics = (double)frameIndex / fps;
            var background = ColorFromSeconds((long)frameIndex / fps);

            context.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, width, height));

            var borderThickness = Math.Max(2.0, height * 0.012);
            context.DrawRectangle(
                null,
                new Pen(new SolidColorBrush(Color.FromRgb(18, 18, 24)), borderThickness),
                new Rect(
                    borderThickness / 2,
                    borderThickness / 2,
                    width - borderThickness,
                    height - borderThickness));

            var typeface = new Typeface(
                new FontFamily("Segoe UI"),
                FontStyles.Normal,
                FontWeights.Bold,
                FontStretches.Normal);

            var number = new FormattedText(
                frameIndex.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                height * 0.48,
                Brushes.White,
                pixelsPerDip: 1.0);
            context.DrawText(
                number,
                new Point(
                    (width - number.Width) / 2,
                    ((height - number.Height) / 2) - (height * 0.08)));

            var label = new FormattedText(
                string.Create(CultureInfo.InvariantCulture, $"NISKALA SPIKE  frame {frameIndex}  {statistics:0.0}s"),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                height * 0.065,
                new SolidColorBrush(Color.FromRgb(235, 235, 245)),
                pixelsPerDip: 1.0);
            context.DrawText(label, new Point((width - label.Width) / 2, height * 0.06));

            var margin = width * 0.08;
            var trackHeight = height * 0.07;
            var trackTop = height * 0.80;
            var trackWidth = width - (2 * margin);
            context.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)),
                null,
                new Rect(margin, trackTop, trackWidth, trackHeight));

            var progress = frameCountHint > 1
                ? (double)frameIndex / (frameCountHint - 1)
                : 0.0;
            progress = Math.Clamp(progress, 0.0, 1.0);

            var barWidth = trackHeight * 1.5;
            var barLeft = margin + (progress * (trackWidth - barWidth));
            context.DrawRectangle(Brushes.White, null, new Rect(barLeft, trackTop, barWidth, trackHeight));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        var jpeg = buffer.ToArray();

        return (frameIndex % CanaryFrameInterval) == 0
            ? InsertComSegment(jpeg, canaryPattern)
            : jpeg;
    }

    /// <summary>
    /// Inserts a JPEG COM (0xFFFE) segment directly after the SOI marker. A COM
    /// segment is legal anywhere between markers; placing it before APP0 keeps
    /// the rest of the stream byte-for-byte intact and leaves decoding valid.
    /// </summary>
    private static byte[] InsertComSegment(byte[] jpeg, byte[] canaryPattern)
    {
        if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new InvalidOperationException("The JPEG encoder produced an unexpected stream header.");
        }

        var segmentLength = canaryPattern.Length + 2;
        var result = new byte[jpeg.Length + 2 + segmentLength];

        result[0] = 0xFF;
        result[1] = 0xD8;
        result[2] = 0xFF;
        result[3] = 0xFE;
        result[4] = (byte)(segmentLength >> 8);
        result[5] = (byte)(segmentLength & 0xFF);
        canaryPattern.CopyTo(result, 6);
        Buffer.BlockCopy(jpeg, 2, result, 6 + canaryPattern.Length, jpeg.Length - 2);

        return result;
    }

    private static Color ColorFromSeconds(long second)
    {
        // Deterministic hue rotation: one full turn every 12 seconds, with a
        // saturated but dark background so the white frame number stays legible.
        var hue = (second * 30) % 360;
        return HsvToColor(hue, 0.62, 0.42);
    }

    private static Color HsvToColor(double hue, double saturation, double value)
    {
        var chroma = value * saturation;
        var sector = hue / 60.0;
        var x = chroma * (1 - Math.Abs((sector % 2) - 1));

        (double r, double g, double b) = sector switch
        {
            < 1 => (chroma, x, 0d),
            < 2 => (x, chroma, 0d),
            < 3 => (0d, chroma, x),
            < 4 => (0d, x, chroma),
            < 5 => (x, 0d, chroma),
            _ => (chroma, 0d, x),
        };

        var match = value - chroma;
        return Color.FromRgb(
            (byte)Math.Round((r + match) * 255),
            (byte)Math.Round((g + match) * 255),
            (byte)Math.Round((b + match) * 255));
    }

    private static void WriteFourCc(Stream stream, string fourCc)
    {
        if (fourCc.Length != 4)
        {
            throw new ArgumentException("FourCC values must be exactly four characters.", nameof(fourCc));
        }

        Span<byte> bytes = stackalloc byte[4];
        Encoding.ASCII.GetBytes(fourCc, bytes);
        stream.Write(bytes);
    }

    private static void WriteU16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void WriteU32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }
}
