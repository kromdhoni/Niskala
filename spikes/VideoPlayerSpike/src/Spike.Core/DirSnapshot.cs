using System.IO;
using System.Security;
using System.Security.Cryptography;

namespace Spike.Core;

public sealed record DirEntry(string RelativePath, long Length, string Sha256);

public sealed record DirSnapshot(IReadOnlyList<DirEntry> Entries);

/// <summary>
/// Captures a deterministic, SHA-256 based snapshot of a directory tree. Files larger
/// than 512 MiB keep their length but skip hashing: reading multi-gigabyte media just
/// to compare snapshots would distort the spike's memory/throughput measurements.
/// </summary>
public static class DirSnapshotter
{
    public const string SkippedTooLargeSha256 = "skipped-too-large";

    public const string UnreadableSha256 = "unreadable";

    public static DirSnapshot Snapshot(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);

        string fullRoot;
        try
        {
            fullRoot = PathExclusions.NormalizePath(root);
        }
        catch (Exception exception) when (IsSkippable(exception))
        {
            return new DirSnapshot(Array.Empty<DirEntry>());
        }

        if (!Directory.Exists(fullRoot))
        {
            return new DirSnapshot(Array.Empty<DirEntry>());
        }

        var entries = new List<DirEntry>();
        foreach (var file in FileTreeWalker.EnumerateFiles(fullRoot, Array.Empty<string>()))
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists)
                {
                    continue;
                }

                var length = info.Length;
                var relativePath = Path.GetRelativePath(fullRoot, file);
                entries.Add(CreateEntry(file, relativePath, length));
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                // The file vanished or became inaccessible while walking the tree.
            }
        }

        entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.RelativePath, right.RelativePath));
        return new DirSnapshot(entries);
    }

    private static DirEntry CreateEntry(string filePath, string relativePath, long length)
    {
        if (length > ScanLimits.MaxFileBytes)
        {
            return new DirEntry(relativePath, length, SkippedTooLargeSha256);
        }

        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                FileOptions.SequentialScan);
            var hash = SHA256.HashData(stream);
            return new DirEntry(relativePath, length, Convert.ToHexString(hash).ToLowerInvariant());
        }
        catch (Exception exception) when (IsSkippable(exception))
        {
            return new DirEntry(relativePath, length, UnreadableSha256);
        }
    }

    private static bool IsSkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SecurityException;
}

public static class DirDiff
{
    /// <summary>
    /// Reports files that were added or whose length/SHA-256 changed. Unchanged and
    /// deleted files are deliberately not reported.
    /// </summary>
    public static IReadOnlyList<ScanFinding> Compare(DirSnapshot before, DirSnapshot after, string root)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentException.ThrowIfNullOrEmpty(root);

        var beforeByPath = new Dictionary<string, DirEntry>(StringComparer.Ordinal);
        foreach (var entry in before.Entries)
        {
            beforeByPath[entry.RelativePath] = entry;
        }

        var findings = new List<ScanFinding>();
        foreach (var entry in after.Entries.OrderBy(item => item.RelativePath, StringComparer.Ordinal))
        {
            if (!beforeByPath.TryGetValue(entry.RelativePath, out var previous))
            {
                findings.Add(new ScanFinding(root, "NewFile", entry.RelativePath));
                continue;
            }

            if (previous.Length != entry.Length
                || !string.Equals(previous.Sha256, entry.Sha256, StringComparison.Ordinal))
            {
                findings.Add(new ScanFinding(root, "ModifiedFile", entry.RelativePath));
            }
        }

        return findings;
    }
}

internal static class ScanLimits
{
    public const long MaxFileBytes = 512L * 1024 * 1024;
}
