using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Spike.Core;

/// <summary>
/// Reads the AVI/MJPEG files produced by <see cref="AviMjpegGenerator"/>.
/// Metadata and the frame index are parsed once in the constructor; the file is
/// reopened for each <see cref="ReadFrameJpeg"/> call so no handle is kept alive.
/// </summary>
public sealed class AviMjpegReader
{
    private readonly string _path;
    private readonly long _moviFourCcPosition;
    private readonly uint[] _frameOffsets;

    public AviMjpegReader(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 12)
        {
            throw new IOException("The file is too small to be a RIFF/AVI file.");
        }

        var header = new byte[12];
        stream.ReadExactly(header);

        if (!header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            || !header.AsSpan(8, 4).SequenceEqual("AVI "u8))
        {
            throw new IOException("The file is not a RIFF 'AVI ' file.");
        }

        var riffSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (riffSize < 4)
        {
            throw new IOException("The RIFF header declares an invalid size.");
        }

        var riffEnd = 8L + riffSize;
        if (riffEnd > stream.Length)
        {
            throw new IOException("The RIFF header claims more data than the file contains.");
        }

        var parsed = new ParsedHeader();
        long moviFourCcPosition = -1;
        long moviDataStart = -1;
        long moviDataEnd = -1;
        uint[]? indexOffsets = null;

        var chunkHeader = new byte[8];
        var listType = new byte[4];
        var position = 12L;

        while (position + 8 <= riffEnd)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);

            var id = ReadFourCc(chunkHeader, 0);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            var payload = position + 8;
            if (payload + size > riffEnd)
            {
                throw new IOException($"The '{id}' chunk extends past the RIFF boundary.");
            }

            if (id == "LIST")
            {
                if (size < 4)
                {
                    throw new IOException("A LIST chunk is too small to contain a list type.");
                }

                stream.ReadExactly(listType);
                var type = ReadFourCc(listType, 0);

                if (type == "hdrl")
                {
                    ParseHdrl(stream, payload + 4, payload + size, parsed);
                }
                else if (type == "movi")
                {
                    moviFourCcPosition = payload;
                    moviDataStart = payload + 4;
                    moviDataEnd = payload + size;
                }
            }
            else if (id == "idx1")
            {
                indexOffsets = ParseIndex(stream, payload, size);
            }

            position = payload + size + (size & 1);
        }

        if (moviFourCcPosition < 0 || moviDataStart < 0 || moviDataEnd < 0)
        {
            throw new IOException("The AVI file has no 'movi' list.");
        }

        if (!parsed.HasMjpegStream || !parsed.HasMjpegFormat)
        {
            throw new IOException("The AVI file does not describe an MJPEG video stream.");
        }

        if (parsed.TotalFrames is null or < 1
            || parsed.Width is null or < 1
            || parsed.Height is null or < 1
            || parsed.Fps is null or < 1)
        {
            throw new IOException("The AVI file is missing valid frame, size, or rate metadata.");
        }

        var totalFrames = parsed.TotalFrames.Value;
        uint[] offsets;

        if (indexOffsets is not null)
        {
            if (indexOffsets.Length != totalFrames)
            {
                throw new IOException(
                    $"The idx1 index has {indexOffsets.Length} entries but avih declares {totalFrames} frames.");
            }

            offsets = indexOffsets;
        }
        else
        {
            offsets = ScanMoviChunks(stream, moviFourCcPosition, moviDataStart, moviDataEnd);
            if (offsets.Length != totalFrames)
            {
                throw new IOException(
                    $"The movi list has {offsets.Length} frames but avih declares {totalFrames} frames.");
            }
        }

        if (offsets.Length == 0)
        {
            throw new IOException("The AVI file contains no video frames.");
        }

        foreach (var offset in offsets)
        {
            if (offset < 4 || moviFourCcPosition + offset + 8 > moviDataEnd)
            {
                throw new IOException("An AVI frame index entry points outside the movi list.");
            }
        }

        _moviFourCcPosition = moviFourCcPosition;
        _frameOffsets = offsets;
        FrameCount = offsets.Length;
        Width = parsed.Width.Value;
        Height = parsed.Height.Value;
        Fps = parsed.Fps.Value;
    }

    public int FrameCount { get; }

    public int Width { get; }

    public int Height { get; }

    public int Fps { get; }

    public byte[] ReadFrameJpeg(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)_frameOffsets.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex),
                frameIndex,
                $"Frame index must be between 0 and {_frameOffsets.Length - 1}.");
        }

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        stream.Position = _moviFourCcPosition + _frameOffsets[frameIndex];

        var chunkHeader = new byte[8];
        stream.ReadExactly(chunkHeader);
        var id = ReadFourCc(chunkHeader, 0);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));

        if (id != "00dc")
        {
            throw new IOException($"Frame {frameIndex} is not stored in a '00dc' chunk.");
        }

        if (size == 0 || stream.Position + size > stream.Length)
        {
            throw new IOException($"Frame {frameIndex} declares an invalid chunk size.");
        }

        var jpeg = new byte[size];
        stream.ReadExactly(jpeg);
        return jpeg;
    }

    private static uint[] ParseIndex(Stream stream, long payload, uint size)
    {
        if (size % 16 != 0)
        {
            throw new IOException("The idx1 chunk size is not a multiple of 16 bytes.");
        }

        var entryCount = (int)(size / 16);
        var offsets = new uint[entryCount];
        var entry = new byte[16];

        for (var index = 0; index < entryCount; index++)
        {
            stream.ReadExactly(entry);
            var id = ReadFourCc(entry, 0);
            if (id != "00dc")
            {
                throw new IOException($"idx1 entry {index} is not a '00dc' video chunk.");
            }

            offsets[index] = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(8, 4));
        }

        return offsets;
    }

    private static uint[] ScanMoviChunks(
        Stream stream,
        long moviFourCcPosition,
        long moviDataStart,
        long moviDataEnd)
    {
        var offsets = new List<uint>();
        var chunkHeader = new byte[8];
        var position = moviDataStart;

        while (position + 8 <= moviDataEnd)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);

            var id = ReadFourCc(chunkHeader, 0);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            var payload = position + 8;
            if (payload + size > moviDataEnd)
            {
                throw new IOException($"The movi chunk '{id}' extends past the end of the movi list.");
            }

            if (id == "00dc")
            {
                offsets.Add((uint)(position - moviFourCcPosition));
            }

            position = payload + size + (size & 1);
        }

        return offsets.ToArray();
    }

    private static void ParseHdrl(Stream stream, long start, long end, ParsedHeader parsed)
    {
        var chunkHeader = new byte[8];
        var listType = new byte[4];
        var payload = new byte[56];
        var position = start;

        while (position + 8 <= end)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);

            var id = ReadFourCc(chunkHeader, 0);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            var payloadStart = position + 8;
            if (payloadStart + size > end)
            {
                throw new IOException($"The hdrl chunk '{id}' extends past the end of the hdrl list.");
            }

            if (id == "avih")
            {
                if (size < 56)
                {
                    throw new IOException("The avih chunk is smaller than 56 bytes.");
                }

                stream.ReadExactly(payload.AsSpan(0, 56));
                var microsecondsPerFrame = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0, 4));
                parsed.TotalFrames = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(16, 4));
                parsed.Width = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(32, 4));
                parsed.Height = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(36, 4));

                if (parsed.Fps is null && microsecondsPerFrame > 0)
                {
                    parsed.Fps = (int)Math.Round(1_000_000.0 / microsecondsPerFrame);
                }
            }
            else if (id == "LIST")
            {
                if (size < 4)
                {
                    throw new IOException("A LIST chunk in hdrl is too small to contain a list type.");
                }

                stream.ReadExactly(listType);
                if (ReadFourCc(listType, 0) == "strl")
                {
                    ParseStrl(stream, payloadStart + 4, payloadStart + size, parsed);
                }
            }

            position = payloadStart + size + (size & 1);
        }
    }

    private static void ParseStrl(Stream stream, long start, long end, ParsedHeader parsed)
    {
        var chunkHeader = new byte[8];
        var payload = new byte[56];
        var position = start;

        while (position + 8 <= end)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);

            var id = ReadFourCc(chunkHeader, 0);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            var payloadStart = position + 8;
            if (payloadStart + size > end)
            {
                throw new IOException($"The strl chunk '{id}' extends past the end of the strl list.");
            }

            if (id == "strh")
            {
                if (size < 56)
                {
                    throw new IOException("The strh chunk is smaller than 56 bytes.");
                }

                stream.ReadExactly(payload.AsSpan(0, 56));
                var streamType = ReadFourCc(payload, 0);
                var handler = ReadFourCc(payload, 4);
                var scale = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(20, 4));
                var rate = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(24, 4));

                if (streamType == "vids" && handler == "MJPG")
                {
                    parsed.HasMjpegStream = true;
                    if (scale > 0 && rate > 0)
                    {
                        parsed.Fps = (int)Math.Round((double)rate / scale);
                    }
                }
            }
            else if (id == "strf")
            {
                if (size < 40)
                {
                    throw new IOException("The strf chunk is smaller than 40 bytes.");
                }

                stream.ReadExactly(payload.AsSpan(0, 40));
                var compression = ReadFourCc(payload, 16);
                if (compression == "MJPG")
                {
                    parsed.HasMjpegFormat = true;
                }
            }

            position = payloadStart + size + (size & 1);
        }
    }

    private static string ReadFourCc(ReadOnlySpan<byte> buffer, int offset)
    {
        return Encoding.ASCII.GetString(buffer.Slice(offset, 4));
    }

    private sealed class ParsedHeader
    {
        public int? TotalFrames { get; set; }

        public int? Width { get; set; }

        public int? Height { get; set; }

        public int? Fps { get; set; }

        public bool HasMjpegStream { get; set; }

        public bool HasMjpegFormat { get; set; }
    }
}
