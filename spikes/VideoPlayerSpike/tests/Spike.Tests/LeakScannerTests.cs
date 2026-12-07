using Spike.Core;

namespace Spike.Tests;

public sealed class LeakScannerTests
{
    private const string MediaFileName = "niskala-spike-sample.mp4";
    private const long MaxScannableBytes = 512L * 1024 * 1024;

    [Fact]
    public void CreatePattern_64UniqueBytes()
    {
        var first = Canary.CreatePattern();
        var second = Canary.CreatePattern();

        Assert.Equal(64, first.Length);
        Assert.Equal(64, second.Length);
        Assert.False(first.SequenceEqual(second));
    }

    [Fact]
    public void Scanner_FindsPlantedCanary()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var path = System.IO.Path.Combine(directory.Root, "leak.bin");
        Canary.EmbedInFile(path, canary, leadingPaddingBytes: 12_345);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Contains(report.Findings, finding => finding.Kind == "Canary");
        Assert.Contains(
            report.Findings,
            finding => finding.Kind == "Canary" && finding.Detail.Contains("leak.bin", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_FindsPlantedCanaryAcrossReadBoundary()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var path = System.IO.Path.Combine(directory.Root, "boundary.bin");

        // Straddle the scanner's rolling buffer boundary so the match requires overlap carry.
        Canary.EmbedInFile(path, canary, leadingPaddingBytes: 1_048_607);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Contains(report.Findings, finding => finding.Kind == "Canary");
    }

    [Fact]
    public void Scanner_FindsCanaryAtMultipleBufferOffsets()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var offsets = new[]
        {
            0, 1, 4095, 4096, 4097,
            1_048_575, 1_048_576, 1_048_607, 1_048_608, 2_097_151,
        };

        foreach (var offset in offsets)
        {
            Canary.EmbedInFile(
                System.IO.Path.Combine(directory.Root, $"offset-{offset}.bin"),
                canary,
                leadingPaddingBytes: offset);
        }

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Equal(offsets.Length, report.Findings.Count(finding => finding.Kind == "Canary"));
    }

    [Fact]
    public void Scanner_FindsJpegSignature()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var bytes = new byte[128];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        directory.Write("frame.bin", bytes);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Contains(report.Findings, finding => finding.Kind == "Signature:JPEG");
    }

    [Fact]
    public void Scanner_FindsRiffAndFtypSignatures()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();

        var riff = new byte[64];
        "RIFF"u8.CopyTo(riff);
        "AVI "u8.CopyTo(riff.AsSpan(8));
        directory.Write("movie.avi", riff);

        var mp4 = new byte[64];
        mp4[3] = 0x18;
        "ftyp"u8.CopyTo(mp4.AsSpan(4));
        directory.Write("movie.mp4", mp4);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Contains(report.Findings, finding => finding.Kind == "Signature:RIFF");
        Assert.Contains(report.Findings, finding => finding.Kind == "Signature:FTYP");
    }

    [Fact]
    public void Scanner_IgnoresSignaturesOutsideFirst4KiB()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var bytes = new byte[8192];
        bytes[5000] = 0xFF;
        bytes[5001] = 0xD8;
        bytes[5002] = 0xFF;
        directory.Write("late-frame.bin", bytes);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.DoesNotContain(report.Findings, finding => finding.Kind == "Signature:JPEG");
    }

    [Fact]
    public void Scanner_RespectsExclusions()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();

        Canary.EmbedInFile(System.IO.Path.Combine(directory.Root, "allowed-leak.bin"), canary);
        var excluded = System.IO.Path.Combine(directory.Root, "excluded");
        Directory.CreateDirectory(excluded);
        Canary.EmbedInFile(System.IO.Path.Combine(excluded, "excluded-leak.bin"), canary);

        var report = CreateScanner(directory.Root, canary, new[] { excluded }).Scan();

        Assert.DoesNotContain(
            report.Findings,
            finding => finding.Kind == "Canary"
                && finding.Detail.Contains("excluded", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            report.Findings,
            finding => finding.Kind == "Canary"
                && finding.Detail.Contains("allowed-leak.bin", StringComparison.Ordinal));
        Assert.Single(report.Exclusions);
        Assert.Equal(1, report.Exclusions.Count(candidate => string.Equals(excluded, candidate, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Scanner_ExclusionMatching_IgnoresCaseTrailingSeparatorAndDuplicates()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var excluded = System.IO.Path.Combine(directory.Root, "Excluded Folder");
        Directory.CreateDirectory(excluded);
        Canary.EmbedInFile(System.IO.Path.Combine(excluded, "leak.bin"), canary);

        var exclusions = new[]
        {
            excluded,
            excluded.ToUpperInvariant(),
            excluded + System.IO.Path.DirectorySeparatorChar,
        };

        var report = CreateScanner(directory.Root, canary, exclusions).Scan();

        Assert.DoesNotContain(
            report.Findings,
            finding => finding.Kind == "Canary");
        Assert.Single(report.Exclusions);
        Assert.Equal(1, report.Exclusions.Count(candidate => string.Equals(excluded, candidate, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Scanner_SkipsLockedFileWithoutThrowing()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var path = System.IO.Path.Combine(directory.Root, "locked.bin");
        Canary.EmbedInFile(path, canary);

        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = CreateScanner(directory.Root, canary).Scan();

            Assert.DoesNotContain(
                report.Findings,
                finding => finding.Kind == "Canary" && finding.Detail.Contains("locked.bin", StringComparison.Ordinal));
        }

        var afterUnlock = CreateScanner(directory.Root, canary).Scan();
        Assert.Contains(
            afterUnlock.Findings,
            finding => finding.Kind == "Canary" && finding.Detail.Contains("locked.bin", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_RecordsSkippedTooLargeFiles()
    {
        using var directory = new LeakTestDirectory();
        var canary = Canary.CreatePattern();
        var path = System.IO.Path.Combine(directory.Root, "too-large.bin");
        CreateSparseFile(path, MaxScannableBytes + 1);

        var report = CreateScanner(directory.Root, canary).Scan();

        Assert.Contains(
            report.Findings,
            finding => finding.Kind == "Skipped" && finding.Detail == "skipped-too-large");
    }

    [Fact]
    public void SnapshotDiff_DetectsAddAndModify()
    {
        using var directory = new LeakTestDirectory();
        directory.Write("unchanged.txt", new byte[] { 1, 2, 3 });
        var modifiedPath = directory.Write("modified.txt", new byte[] { 4, 5, 6 });

        var before = DirSnapshotter.Snapshot(directory.Root);

        directory.Write("added.txt", new byte[] { 7, 8 });
        File.WriteAllBytes(modifiedPath, new byte[] { 9, 9, 9, 9 });

        var after = DirSnapshotter.Snapshot(directory.Root);
        var findings = DirDiff.Compare(before, after, directory.Root);

        Assert.Contains(findings, finding => finding.Kind == "NewFile" && finding.Detail == "added.txt");
        Assert.Contains(findings, finding => finding.Kind == "ModifiedFile" && finding.Detail == "modified.txt");
        Assert.DoesNotContain(findings, finding => finding.Detail == "unchanged.txt");
        Assert.Equal(new[] { "added.txt", "modified.txt" }, findings.Select(finding => finding.Detail));
    }

    [Fact]
    public void Snapshot_IsOrderedAndSha256Hashed()
    {
        using var directory = new LeakTestDirectory();
        directory.Write("b.bin", new byte[] { 2 });
        directory.Write("a.bin", new byte[] { 1 });

        var snapshot = DirSnapshotter.Snapshot(directory.Root);

        Assert.Equal(new[] { "a.bin", "b.bin" }, snapshot.Entries.Select(entry => entry.RelativePath));
        Assert.All(snapshot.Entries, entry => Assert.Equal(64, entry.Sha256.Length));
    }

    [Fact]
    public void Snapshot_SkipsHashForFilesOver512MiB()
    {
        using var directory = new LeakTestDirectory();
        var path = System.IO.Path.Combine(directory.Root, "too-large.bin");
        CreateSparseFile(path, MaxScannableBytes + 1);

        var snapshot = DirSnapshotter.Snapshot(directory.Root);

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(MaxScannableBytes + 1, entry.Length);
        Assert.Equal(DirSnapshotter.SkippedTooLargeSha256, entry.Sha256);
    }

    [Fact]
    public void WatcherSession_RecordsFileEvents()
    {
        using var directory = new LeakTestDirectory();
        using var session = new WatcherSession(
            new[] { new ScanRoot(ScanRootKind.FileSystem, directory.Root) },
            Array.Empty<string>());

        File.WriteAllBytes(System.IO.Path.Combine(directory.Root, "event.bin"), new byte[] { 1, 2, 3 });

        Assert.True(
            SpinWait.SpinUntil(() => session.Events.Count > 0, TimeSpan.FromSeconds(10)),
            "No watcher event was recorded within the timeout.");

        var events = session.Events;
        Assert.Contains(
            events,
            line => line.Contains("event.bin", StringComparison.OrdinalIgnoreCase)
                && line.Contains(" | ", StringComparison.Ordinal));
    }

    [Fact]
    public void WatcherSession_IgnoresExcludedPaths()
    {
        using var directory = new LeakTestDirectory();
        var excluded = System.IO.Path.Combine(directory.Root, "excluded");
        Directory.CreateDirectory(excluded);

        using var session = new WatcherSession(
            new[] { new ScanRoot(ScanRootKind.FileSystem, directory.Root) },
            new[] { excluded });

        File.WriteAllBytes(System.IO.Path.Combine(excluded, "ignored.bin"), new byte[] { 1 });
        File.WriteAllBytes(System.IO.Path.Combine(directory.Root, "watched.bin"), new byte[] { 2 });

        Assert.True(
            SpinWait.SpinUntil(
                () => session.Events.Any(line => line.Contains("watched.bin", StringComparison.OrdinalIgnoreCase)),
                TimeSpan.FromSeconds(10)),
            "No watcher event was recorded within the timeout.");

        Thread.Sleep(200);
        Assert.DoesNotContain(session.Events, line => line.Contains("ignored.bin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WatcherSession_DisposeIsIdempotentAndStopsWatchers()
    {
        using var directory = new LeakTestDirectory();
        var session = new WatcherSession(
            new[] { new ScanRoot(ScanRootKind.FileSystem, directory.Root) },
            Array.Empty<string>());

        session.Dispose();
        session.Dispose();

        File.WriteAllBytes(System.IO.Path.Combine(directory.Root, "after-dispose.bin"), new byte[] { 1 });
        Thread.Sleep(250);

        Assert.Empty(session.Events);
    }

    [Fact]
    public void RegistryScan_RunsAndReports()
    {
        var scanner = new LeakScanner(
            new[]
            {
                new ScanRoot(ScanRootKind.Registry, ScanRoots.RecentDocsKey),
                new ScanRoot(ScanRootKind.Registry, ScanRoots.MuiCacheKey),
            },
            Canary.CreatePattern(),
            MediaFileName,
            Array.Empty<string>());

        var report = scanner.Scan();

        Assert.NotNull(report);
        Assert.True(report.FinishedUtc >= report.StartedUtc);
        Assert.Equal(2, report.Roots.Length);
        Assert.NotNull(report.Findings);
        Assert.NotNull(report.Exclusions);
    }

    [Fact]
    public void RegistryScan_MissingKey_DoesNotThrow()
    {
        var scanner = new LeakScanner(
            new[] { new ScanRoot(ScanRootKind.Registry, @"HKCU\Software\NiskalaSpike\DefinitelyMissing") },
            Canary.CreatePattern(),
            MediaFileName,
            Array.Empty<string>());

        var report = scanner.Scan();

        Assert.Empty(report.Findings);
    }

    [Fact]
    public void ScanRoots_Default_IncludesMediaDirectoryAndRegistryKeys()
    {
        using var directory = new LeakTestDirectory();

        var roots = ScanRoots.Default(directory.Root);

        Assert.Contains(
            roots,
            root => root.Kind == ScanRootKind.FileSystem
                && string.Equals(root.Path, directory.Root, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            roots,
            root => root.Kind == ScanRootKind.Registry && root.Path == ScanRoots.RecentDocsKey);
        Assert.Contains(
            roots,
            root => root.Kind == ScanRootKind.Registry && root.Path == ScanRoots.MuiCacheKey);
        Assert.All(roots, root => Assert.False(string.IsNullOrWhiteSpace(root.Path)));
    }

    private static LeakScanner CreateScanner(
        string root,
        byte[] canary,
        IReadOnlyList<string>? excludedPaths = null)
    {
        return new LeakScanner(
            new[] { new ScanRoot(ScanRootKind.FileSystem, root) },
            canary,
            MediaFileName,
            excludedPaths ?? Array.Empty<string>());
    }

    private static void CreateSparseFile(string path, long length)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.SetLength(length);
    }

    private sealed class LeakTestDirectory : IDisposable
    {
        public LeakTestDirectory()
        {
            Root = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "niskala-leakscanner-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string Write(string relativePath, byte[] content)
        {
            var path = System.IO.Path.Combine(Root, relativePath);
            var parent = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllBytes(path, content);
            return path;
        }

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
}
