using System.IO;
using System.Security;

namespace Spike.Core;

public enum ScanRootKind
{
    FileSystem,
    Registry,
}

public sealed record ScanRoot(ScanRootKind Kind, string Path);

/// <summary>
/// Builds the default leak-scan roots. <paramref name="mediaDir"/> is returned as a
/// file-system root so callers can pass <see cref="DefaultExclusions"/> alongside it;
/// the scanner then records it in <see cref="ScanReport.Exclusions"/> instead of
/// treating the intentionally plaintext media as a leak.
/// </summary>
public static class ScanRoots
{
    /// <summary>
    /// Optional semicolon-separated override for the default file-system roots. The
    /// registry roots, media directory, and exclusion behaviour are unchanged.
    /// </summary>
    public const string OverrideEnvironmentVariable = "NISKALA_SPIKE_SCAN_ROOTS";

    public const string RecentDocsKey =
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs";

    public const string MuiCacheKey =
        @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

    public static IReadOnlyList<ScanRoot> Default(string mediaDir)
    {
        if (string.IsNullOrWhiteSpace(mediaDir))
        {
            throw new ArgumentException("A media directory is required.", nameof(mediaDir));
        }

        var fileRoots = new List<string>();
        var overrideRoots = Environment.GetEnvironmentVariable(OverrideEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideRoots))
        {
            fileRoots.AddRange(
                overrideRoots.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        else
        {
            fileRoots.Add(Path.GetTempPath());
            AddIfPresent(fileRoots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
            AddIfPresent(fileRoots, FindSpikeWorkingDirectory());
            AddIfPresent(fileRoots, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "vlc");
            AddIfPresent(fileRoots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vlc");
            AddIfPresent(fileRoots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps");
        }

        fileRoots.Add(mediaDir);

        var roots = new List<ScanRoot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fileRoot in fileRoots)
        {
            if (string.IsNullOrWhiteSpace(fileRoot))
            {
                continue;
            }

            try
            {
                var fullPath = PathExclusions.NormalizePath(fileRoot);
                if (seen.Add(fullPath))
                {
                    roots.Add(new ScanRoot(ScanRootKind.FileSystem, fullPath));
                }
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                // Ignore roots that cannot be normalised.
            }
        }

        roots.Add(new ScanRoot(ScanRootKind.Registry, RecentDocsKey));
        roots.Add(new ScanRoot(ScanRootKind.Registry, MuiCacheKey));
        return roots;
    }

    public static IReadOnlyList<string> DefaultExclusions(string mediaDir)
    {
        if (string.IsNullOrWhiteSpace(mediaDir))
        {
            throw new ArgumentException("A media directory is required.", nameof(mediaDir));
        }

        return PathExclusions.NormalizeExclusions(new[] { mediaDir });
    }

    private static void AddIfPresent(List<string> roots, params string[] parts)
    {
        if (parts.Any(string.IsNullOrWhiteSpace))
        {
            return;
        }

        roots.Add(Path.Combine(parts));
    }

    private static string FindSpikeWorkingDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "VideoPlayerSpike.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private static bool IsSkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or NotSupportedException
            or SecurityException;
}

internal static class PathExclusions
{
    public static string NormalizePath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(root)
            && fullPath.Length > root.Length
            && (fullPath[^1] == Path.DirectorySeparatorChar || fullPath[^1] == Path.AltDirectorySeparatorChar))
        {
            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return fullPath;
    }

    public static IReadOnlyList<string> NormalizeExclusions(IEnumerable<string> paths)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            try
            {
                var fullPath = NormalizePath(path);
                if (seen.Add(fullPath))
                {
                    normalized.Add(fullPath);
                }
            }
            catch (Exception exception) when (
                exception is ArgumentException or IOException or NotSupportedException or SecurityException)
            {
                // Ignore exclusions that cannot be normalised.
            }
        }

        return normalized;
    }

    public static bool IsExcluded(string fullPath, IReadOnlyList<string> normalizedExclusions)
    {
        foreach (var excluded in normalizedExclusions)
        {
            if (fullPath.Equals(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (fullPath.Length > excluded.Length
                && fullPath[excluded.Length] is '\\' or '/'
                && fullPath.StartsWith(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class FileTreeWalker
{
    /// <summary>
    /// Enumerates files below <paramref name="fullRoot"/>, skipping excluded subtrees,
    /// reparse points, and directories that vanish or deny access mid-walk.
    /// </summary>
    public static IEnumerable<string> EnumerateFiles(
        string fullRoot,
        IReadOnlyList<string> normalizedExclusions)
    {
        if (!Directory.Exists(fullRoot))
        {
            yield break;
        }

        var pending = new Stack<string>();
        pending.Push(fullRoot);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            string[] subdirectories;
            try
            {
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                subdirectories = Array.Empty<string>();
            }

            foreach (var subdirectory in subdirectories)
            {
                try
                {
                    var fullPath = PathExclusions.NormalizePath(subdirectory);
                    if (PathExclusions.IsExcluded(fullPath, normalizedExclusions))
                    {
                        continue;
                    }

                    if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    pending.Push(fullPath);
                }
                catch (Exception exception) when (IsSkippable(exception))
                {
                    // Skip directories we cannot inspect.
                }
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(directory);
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                files = Array.Empty<string>();
            }

            foreach (var file in files)
            {
                string fullPath;
                try
                {
                    fullPath = PathExclusions.NormalizePath(file);
                }
                catch (Exception exception) when (IsSkippable(exception))
                {
                    continue;
                }

                if (PathExclusions.IsExcluded(fullPath, normalizedExclusions))
                {
                    continue;
                }

                yield return fullPath;
            }
        }
    }

    private static bool IsSkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SecurityException;
}
