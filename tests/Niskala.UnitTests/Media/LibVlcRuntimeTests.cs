using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using Niskala.Media.Streaming;

namespace Niskala.UnitTests.Media;

/// <summary>
/// Uji LibVlcRuntime: ekstraksi arsip LibVLC ke folder runtime pengguna,
/// idempoten, aman terhadap arsip rusak dan zip-slip, serta tetap benar
/// saat arsip berubah (upgrade aplikasi).
/// </summary>
public sealed class LibVlcRuntimeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "niskala-libvlc-" + Guid.NewGuid().ToString("N"));

    private string Archive => Path.Combine(_root, "libvlc.zip");
    private string Target => Path.Combine(_root, "runtime", "libvlc");
    private string Marker => Path.Combine(Target, ".ready");
    private string RuntimeDll => Path.Combine(Target, "win-x64", "libvlc.dll");

    [Fact]
    public void EnsureExtracted_FirstCall_ExtractsArchiveAndWritesMarker()
    {
        WriteArchive(new byte[] { 1, 2, 3 });

        var result = LibVlcRuntime.EnsureExtracted(Archive, Target);

        Assert.Equal(Path.Combine(Target, "win-x64"), result);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(RuntimeDll));
        Assert.True(File.Exists(Marker));
    }

    [Fact]
    public void EnsureExtracted_SecondCall_DoesNotRewriteMarker()
    {
        WriteArchive(new byte[] { 1, 2, 3 });
        LibVlcRuntime.EnsureExtracted(Archive, Target);
        var firstWrite = File.GetLastWriteTimeUtc(Marker);
        Thread.Sleep(50);

        LibVlcRuntime.EnsureExtracted(Archive, Target);

        Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(Marker));
    }

    [Fact]
    public void EnsureExtracted_ChangedArchive_ReplacesRuntime()
    {
        WriteArchive(new byte[] { 1, 2, 3 });
        LibVlcRuntime.EnsureExtracted(Archive, Target);

        WriteArchive(new byte[] { 9, 9, 9, 9, 9 });
        var result = LibVlcRuntime.EnsureExtracted(Archive, Target);

        Assert.Equal(new byte[] { 9, 9, 9, 9, 9 }, File.ReadAllBytes(Path.Combine(result, "libvlc.dll")));
    }

    [Fact]
    public void EnsureExtracted_CorruptArchive_ThrowsTypedExceptionAndLeavesNoRuntime()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Archive, "bukan zip");

        var error = Assert.Throws<LibVlcRuntimeException>(
            () => LibVlcRuntime.EnsureExtracted(Archive, Target));
        Assert.Equal(
            "Paket pemutar video tidak valid atau rusak. Jalankan ulang installer Niskala.",
            error.Message);
        Assert.False(Directory.Exists(Path.Combine(Target, "win-x64")));
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void EnsureExtracted_ArchiveRemovedAfterExtraction_StillUsesRuntime()
    {
        WriteArchive(new byte[] { 1, 2, 3 });
        var first = LibVlcRuntime.EnsureExtracted(Archive, Target);

        File.Delete(Archive);
        var second = LibVlcRuntime.EnsureExtracted(Archive, Target);

        Assert.Equal(first, second);
        Assert.True(File.Exists(RuntimeDll));
    }

    [Fact]
    public void EnsureExtracted_ZipSlipEntry_IsRejected()
    {
        Directory.CreateDirectory(_root);
        using (var zip = ZipFile.Open(Archive, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../evil.txt");
            using var stream = entry.Open();
            stream.WriteByte(65);
        }

        Assert.Throws<LibVlcRuntimeException>(() => LibVlcRuntime.EnsureExtracted(Archive, Target));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(Target)!, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(_root, "evil.txt")));
    }

    [Fact]
    public void EnsureExtracted_MissingArchive_ThrowsTypedException()
    {
        Assert.Throws<LibVlcRuntimeException>(() => LibVlcRuntime.EnsureExtracted(Archive, Target));
    }

    [Fact]
    public void EnsureExtracted_ConcurrentCalls_DoNotThrowAndProduceRuntime()
    {
        WriteArchive(new byte[] { 7, 7, 7 });

        Parallel.For(0, 4, _ => LibVlcRuntime.EnsureExtracted(Archive, Target));

        Assert.True(File.Exists(RuntimeDll));
    }

    [Fact]
    public void EnsureExtracted_TargetWithTrailingSeparator_IsIdempotent()
    {
        WriteArchive(new byte[] { 1, 2, 3 });
        var targetWithSeparator = Target + Path.DirectorySeparatorChar;

        var first = LibVlcRuntime.EnsureExtracted(Archive, targetWithSeparator);
        var second = LibVlcRuntime.EnsureExtracted(Archive, targetWithSeparator);

        Assert.Equal(Path.Combine(Target, "win-x64"), first);
        Assert.Equal(first, second);
        Assert.True(File.Exists(RuntimeDll));
    }

    [Fact]
    public void EnsureExtracted_StaleStagingFolder_IsRemoved()
    {
        WriteArchive(new byte[] { 1, 2, 3 });
        var stale = Target + ".tmp-dead";
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "leftover.dll"), "x");
        Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));

        LibVlcRuntime.EnsureExtracted(Archive, Target);

        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void EnsureExtracted_TargetIsAFile_ThrowsTypedException()
    {
        WriteArchive(new byte[] { 1 });
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, "x");

        Assert.Throws<LibVlcRuntimeException>(() => LibVlcRuntime.EnsureExtracted(Archive, Target));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }

    private void WriteArchive(byte[] payload)
    {
        Directory.CreateDirectory(_root);
        if (File.Exists(Archive))
        {
            File.Delete(Archive);
        }

        using var file = new FileStream(Archive, FileMode.CreateNew);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("win-x64/libvlc.dll");
        using var stream = entry.Open();
        stream.Write(payload);
    }
}
