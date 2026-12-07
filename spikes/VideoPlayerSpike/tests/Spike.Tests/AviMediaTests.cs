using System.Buffers.Binary;
using System.IO;
using System.Windows.Media.Imaging;
using Spike.Core;

namespace Spike.Tests;

public sealed class AviMediaFixture : IDisposable
{
    public const int Width = 640;
    public const int Height = 360;
    public const int Fps = 10;
    public const long TargetBytes = 2L * 1024 * 1024;

    public AviMediaFixture()
    {
        Root = Path.Combine(
            Path.GetTempPath(),
            "niskala-avi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);

        CanaryPattern = Spike.Core.Canary.CreatePattern();
        MediaPath = Path.Combine(Root, "sample.avi");
        Media = new AviMjpegGenerator().Generate(MediaPath, Width, Height, Fps, TargetBytes, CanaryPattern);
    }

    public string Root { get; }

    public string MediaPath { get; }

    public byte[] CanaryPattern { get; }

    public GeneratedMedia Media { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of the test directory.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of the test directory.
        }
    }
}

public sealed class AviMediaTests : IClassFixture<AviMediaFixture>
{
    private readonly AviMediaFixture _fixture;

    public AviMediaTests(AviMediaFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void Generate_Small_FileValid()
    {
        Assert.True(File.Exists(_fixture.Media.PlaintextPath));

        var info = new FileInfo(_fixture.Media.PlaintextPath);
        Assert.True(info.Length > 0);
        Assert.Equal(info.Length, _fixture.Media.SizeBytes);

        Span<byte> header = stackalloc byte[12];
        using (var stream = new FileStream(_fixture.MediaPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stream.ReadExactly(header);
        }

        Assert.Equal("RIFF"u8.ToArray(), header[..4].ToArray());
        Assert.Equal("AVI "u8.ToArray(), header[8..12].ToArray());

        // Frame count is estimated from the first frame's JPEG size, so allow the
        // documented 10% overshoot but require the target to actually be approached.
        Assert.InRange(
            _fixture.Media.SizeBytes,
            AviMediaFixture.TargetBytes / 2,
            (long)(AviMediaFixture.TargetBytes * 1.10));
    }

    [Fact]
    public void Reader_MatchesRequestedCount()
    {
        var reader = new AviMjpegReader(_fixture.MediaPath);

        Assert.Equal(_fixture.Media.FrameCount, reader.FrameCount);
        Assert.Equal(AviMediaFixture.Width, reader.Width);
        Assert.Equal(AviMediaFixture.Height, reader.Height);
        Assert.Equal(AviMediaFixture.Fps, reader.Fps);
        Assert.True(reader.FrameCount >= 1);
        Assert.Equal(_fixture.Media.SizeBytes, new FileInfo(_fixture.MediaPath).Length);
    }

    [Fact]
    public void ReadFrameJpeg_HasJpegMagic()
    {
        var reader = new AviMjpegReader(_fixture.MediaPath);

        var jpeg = reader.ReadFrameJpeg(0);
        Assert.True(jpeg.Length > 3);
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);
        Assert.Equal(0xFF, jpeg[2]);

        var last = reader.ReadFrameJpeg(reader.FrameCount - 1);
        Assert.Equal(0xFF, last[0]);
        Assert.Equal(0xD8, last[1]);
        Assert.Equal(0xFF, last[2]);
    }

    [Fact]
    public void Canary_PresentInFile()
    {
        var all = File.ReadAllBytes(_fixture.MediaPath);

        Assert.True(
            all.AsSpan().IndexOf(_fixture.CanaryPattern) >= 0,
            "The canary pattern was not found in the generated AVI file.");

        // COM segments are inserted every 30 frames, so a multi-frame file must
        // contain the pattern more than once.
        var first = all.AsSpan().IndexOf(_fixture.CanaryPattern);
        Assert.True(
            all.AsSpan(first + 1).IndexOf(_fixture.CanaryPattern) > 0,
            "The canary pattern should appear in more than one frame.");
    }

    [Fact]
    public void DecodesFrame0_AtDeclaredSize()
    {
        var reader = new AviMjpegReader(_fixture.MediaPath);
        var jpeg = reader.ReadFrameJpeg(0);

        using var stream = new MemoryStream(jpeg, writable: false);
        var decoder = new JpegBitmapDecoder(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        var frame = Assert.Single(decoder.Frames);
        Assert.Equal(reader.Width, frame.PixelWidth);
        Assert.Equal(reader.Height, frame.PixelHeight);
    }

    [Fact]
    public void JunkChunk_CarriesCanary()
    {
        // Just above the 8 MiB JUNK interval so the movi list must contain one.
        const long targetBytes = 9L * 1024 * 1024;
        var path = Path.Combine(_fixture.Root, "junk-sample.avi");
        var pattern = Spike.Core.Canary.CreatePattern();

        var media = new AviMjpegGenerator().Generate(
            path,
            AviMediaFixture.Width,
            AviMediaFixture.Height,
            AviMediaFixture.Fps,
            targetBytes,
            pattern);

        Assert.True(media.SizeBytes > 8L * 1024 * 1024);

        var junkPayloads = ReadMoviJunkPayloads(File.ReadAllBytes(path));
        Assert.NotEmpty(junkPayloads);
        Assert.All(junkPayloads, payload => Assert.Equal(pattern, payload));
    }

    [Fact]
    public void Reader_WithoutIdx1_FallsBackToMoviScan()
    {
        var all = File.ReadAllBytes(_fixture.MediaPath);
        var idx1Position = FindTopLevelChunk(all, "idx1");
        Assert.True(idx1Position > 0);

        var withoutIndex = all.AsSpan(0, (int)idx1Position).ToArray();
        var path = Path.Combine(_fixture.Root, "no-index.avi");
        File.WriteAllBytes(path, withoutIndex);

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            stream.Position = 4;
            Span<byte> riffSize = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(riffSize, (uint)(withoutIndex.Length - 8));
            stream.Write(riffSize);
        }

        var reader = new AviMjpegReader(path);

        Assert.Equal(_fixture.Media.FrameCount, reader.FrameCount);
        Assert.Equal(_fixture.Media.Fps, reader.Fps);
        Assert.Equal(0xFF, reader.ReadFrameJpeg(0)[0]);
        Assert.Equal(0xD8, reader.ReadFrameJpeg(0)[1]);
    }

    [Fact]
    public void Reader_RejectsNonAviFile()
    {
        var path = Path.Combine(_fixture.Root, "not-an-avi.bin");
        File.WriteAllBytes(path, new byte[64]);

        Assert.Throws<IOException>(() => new AviMjpegReader(path));
    }

    private static long FindTopLevelChunk(byte[] file, string fourCc)
    {
        var target = System.Text.Encoding.ASCII.GetBytes(fourCc);
        var position = 12L;

        while (position + 8 <= file.Length)
        {
            var id = file.AsSpan((int)position, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)position + 4, 4));

            if (id.SequenceEqual(target))
            {
                return position;
            }

            position += 8 + size + (size & 1);
        }

        return -1;
    }

    private static List<byte[]> ReadMoviJunkPayloads(byte[] file)
    {
        var result = new List<byte[]>();
        var position = 12L;

        while (position + 8 <= file.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(file, (int)position, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)position + 4, 4));
            var payload = position + 8;

            if (id == "LIST"
                && size >= 4
                && System.Text.Encoding.ASCII.GetString(file, (int)payload, 4) == "movi")
            {
                var chunk = payload + 4;
                var moviEnd = payload + size;

                while (chunk + 8 <= moviEnd)
                {
                    var chunkId = System.Text.Encoding.ASCII.GetString(file, (int)chunk, 4);
                    var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)chunk + 4, 4));

                    if (chunkId == "JUNK")
                    {
                        result.Add(file.AsSpan((int)chunk + 8, (int)chunkSize).ToArray());
                    }

                    chunk += 8 + chunkSize + (chunkSize & 1);
                }

                return result;
            }

            position += 8 + size + (size & 1);
        }

        return result;
    }
}
