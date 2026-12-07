using System.Collections.Concurrent;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Spike.Core;

public sealed record ScanFinding(string Root, string Kind, string Detail);

public sealed record ScanReport(
    DateTime StartedUtc,
    DateTime FinishedUtc,
    string[] Roots,
    ScanFinding[] Findings,
    string[] Exclusions);

/// <summary>
/// Scans file-system roots for the canary marker and media signatures, and registry
/// roots for the media file name. File scanning is parallel per file and never lets
/// one unreadable/locked file abort the run.
/// </summary>
public sealed class LeakScanner
{
    private const int SignatureWindowBytes = 4 * 1024;
    private const int ScanBlockBytes = 1024 * 1024;
    private const int RegistryMaxDepth = 4;

    private static readonly byte[] JpegStartOfImage = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] RiffMarker = "RIFF"u8.ToArray();
    private static readonly byte[] FtypMarker = "ftyp"u8.ToArray();

    private readonly ScanRoot[] _roots;
    private readonly byte[] _canary;
    private readonly string _mediaFileName;
    private readonly string[] _excludedPaths;
    private readonly byte[] _asciiMediaName;
    private readonly byte[] _utf16MediaName;

    public LeakScanner(
        IReadOnlyList<ScanRoot> roots,
        byte[] canary,
        string mediaFileName,
        IReadOnlyList<string> excludedPaths)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(canary);
        ArgumentNullException.ThrowIfNull(excludedPaths);
        if (string.IsNullOrWhiteSpace(mediaFileName))
        {
            throw new ArgumentException("A media file name is required.", nameof(mediaFileName));
        }

        if (canary.Length == 0)
        {
            throw new ArgumentException("The canary pattern must not be empty.", nameof(canary));
        }

        _roots = roots.ToArray();
        _canary = (byte[])canary.Clone();
        _mediaFileName = mediaFileName;
        _excludedPaths = excludedPaths.ToArray();
        _asciiMediaName = Encoding.ASCII.GetBytes(mediaFileName);
        _utf16MediaName = Encoding.Unicode.GetBytes(mediaFileName);
    }

    public ScanReport Scan()
    {
        var startedUtc = DateTime.UtcNow;
        var exclusions = PathExclusions.NormalizeExclusions(_excludedPaths);
        var findings = new ConcurrentBag<ScanFinding>();
        var files = new List<FileScanWork>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var rootLabels = new string[_roots.Length];
        for (var index = 0; index < _roots.Length; index++)
        {
            var root = _roots[index];
            rootLabels[index] = root.Path;
            if (string.IsNullOrWhiteSpace(root.Path))
            {
                continue;
            }

            if (root.Kind == ScanRootKind.FileSystem)
            {
                CollectFiles(root, exclusions, seenFiles, files);
            }
            else
            {
                ScanRegistryRoot(root.Path, findings);
            }
        }

        Parallel.ForEach(files, work => ScanFile(work, findings));

        var orderedFindings = findings
            .OrderBy(finding => finding.Root, StringComparer.Ordinal)
            .ThenBy(finding => finding.Kind, StringComparer.Ordinal)
            .ThenBy(finding => finding.Detail, StringComparer.Ordinal)
            .ToArray();

        return new ScanReport(
            startedUtc,
            DateTime.UtcNow,
            rootLabels,
            orderedFindings,
            exclusions.ToArray());
    }

    private static void CollectFiles(
        ScanRoot root,
        IReadOnlyList<string> exclusions,
        HashSet<string> seenFiles,
        List<FileScanWork> files)
    {
        string fullRoot;
        try
        {
            fullRoot = PathExclusions.NormalizePath(root.Path);
        }
        catch (Exception exception) when (IsSkippable(exception))
        {
            return;
        }

        if (PathExclusions.IsExcluded(fullRoot, exclusions))
        {
            return;
        }

        foreach (var file in FileTreeWalker.EnumerateFiles(fullRoot, exclusions))
        {
            if (seenFiles.Add(file))
            {
                files.Add(new FileScanWork(root.Path, file));
            }
        }
    }

    private void ScanFile(FileScanWork work, ConcurrentBag<ScanFinding> findings)
    {
        try
        {
            var info = new FileInfo(work.FullPath);
            if (!info.Exists)
            {
                return;
            }

            var length = info.Length;
            if (length > ScanLimits.MaxFileBytes)
            {
                findings.Add(new ScanFinding(work.Root, "Skipped", "skipped-too-large"));
                return;
            }

            using var stream = new FileStream(
                work.FullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                FileOptions.SequentialScan);

            var head = new byte[(int)Math.Min(SignatureWindowBytes, length)];
            var headLength = ReadFully(stream, head);
            var headSpan = head.AsSpan(0, headLength);

            ScanSignatures(work.Root, work.FullPath, headSpan, findings);

            if (ContainsPattern(stream, headSpan, _canary))
            {
                findings.Add(new ScanFinding(work.Root, "Canary", work.FullPath));
            }
        }
        catch (Exception exception) when (IsSkippable(exception))
        {
            // Locked, unreadable, or vanished files are skipped by design.
        }
    }

    private static void ScanSignatures(
        string root,
        string filePath,
        ReadOnlySpan<byte> head,
        ConcurrentBag<ScanFinding> findings)
    {
        AddSignature(root, filePath, head, JpegStartOfImage, "Signature:JPEG", findings);
        AddSignature(root, filePath, head, RiffMarker, "Signature:RIFF", findings);
        AddSignature(root, filePath, head, FtypMarker, "Signature:FTYP", findings);
    }

    private static void AddSignature(
        string root,
        string filePath,
        ReadOnlySpan<byte> head,
        ReadOnlySpan<byte> marker,
        string kind,
        ConcurrentBag<ScanFinding> findings)
    {
        var offset = head.IndexOf(marker);
        if (offset >= 0)
        {
            findings.Add(new ScanFinding(root, kind, $"{filePath} (offset {offset})"));
        }
    }

    private static int ReadFully(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    /// <summary>
    /// Searches <paramref name="stream"/> for <paramref name="pattern"/>, reusing the
    /// already-read <paramref name="prefix"/> and carrying the last bytes of each block
    /// so matches spanning block boundaries are found.
    /// </summary>
    private static bool ContainsPattern(Stream stream, ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> pattern)
    {
        if (pattern.IsEmpty)
        {
            return false;
        }

        var carrySize = pattern.Length - 1;
        var buffer = new byte[ScanBlockBytes + carrySize];
        var buffered = Math.Min(prefix.Length, buffer.Length);
        prefix[..buffered].CopyTo(buffer);

        while (true)
        {
            if (buffer.AsSpan(0, buffered).IndexOf(pattern) >= 0)
            {
                return true;
            }

            if (buffered == buffer.Length)
            {
                Buffer.BlockCopy(buffer, buffered - carrySize, buffer, 0, carrySize);
                buffered = carrySize;
            }

            var read = stream.Read(buffer, buffered, buffer.Length - buffered);
            if (read == 0)
            {
                return false;
            }

            buffered += read;
        }
    }

    private void ScanRegistryRoot(string rootPath, ConcurrentBag<ScanFinding> findings)
    {
        try
        {
            using var key = OpenRegistryKey(rootPath);
            if (key is null)
            {
                return;
            }

            SearchRegistryKey(key, rootPath, findings, depth: 0);
        }
        catch (Exception exception) when (IsRegistrySkippable(exception))
        {
            // Missing keys, access denied, and dead hives are not scanner failures.
        }
    }

    private void SearchRegistryKey(
        RegistryKey key,
        string rootPath,
        ConcurrentBag<ScanFinding> findings,
        int depth)
    {
        string[] valueNames;
        try
        {
            valueNames = key.GetValueNames();
        }
        catch (Exception exception) when (IsRegistrySkippable(exception))
        {
            valueNames = Array.Empty<string>();
        }

        foreach (var valueName in valueNames)
        {
            try
            {
                InspectRegistryValue(key, valueName, rootPath, findings);
            }
            catch (Exception exception) when (IsRegistrySkippable(exception))
            {
                // Skip values that disappear or cannot be read.
            }
        }

        if (depth >= RegistryMaxDepth)
        {
            return;
        }

        string[] subKeyNames;
        try
        {
            subKeyNames = key.GetSubKeyNames();
        }
        catch (Exception exception) when (IsRegistrySkippable(exception))
        {
            return;
        }

        foreach (var subKeyName in subKeyNames)
        {
            try
            {
                using var subKey = key.OpenSubKey(subKeyName, writable: false);
                if (subKey is not null)
                {
                    SearchRegistryKey(subKey, rootPath, findings, depth + 1);
                }
            }
            catch (Exception exception) when (IsRegistrySkippable(exception))
            {
                // Skip subkeys that cannot be opened.
            }
        }
    }

    private void InspectRegistryValue(
        RegistryKey key,
        string valueName,
        string rootPath,
        ConcurrentBag<ScanFinding> findings)
    {
        if (ContainsMediaName(valueName))
        {
            findings.Add(new ScanFinding(
                rootPath,
                "Registry",
                $"{DisplayValueName(valueName)} (value name)"));
            return;
        }

        var value = key.GetValue(valueName, defaultValue: null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        switch (value)
        {
            case string text when ContainsMediaName(text):
                findings.Add(new ScanFinding(
                    rootPath,
                    "Registry",
                    $"{DisplayValueName(valueName)} (string)"));
                break;

            case string[] values when values.Any(ContainsMediaName):
                findings.Add(new ScanFinding(
                    rootPath,
                    "Registry",
                    $"{DisplayValueName(valueName)} (multi-string)"));
                break;

            case byte[] bytes:
                if (ContainsBytesIgnoreCase(bytes, _utf16MediaName))
                {
                    findings.Add(new ScanFinding(
                        rootPath,
                        "Registry",
                        $"{DisplayValueName(valueName)} (UTF-16LE)"));
                }
                else if (ContainsBytesIgnoreCase(bytes, _asciiMediaName))
                {
                    findings.Add(new ScanFinding(
                        rootPath,
                        "Registry",
                        $"{DisplayValueName(valueName)} (ASCII)"));
                }

                break;
        }
    }

    private bool ContainsMediaName(string? text) =>
        text is not null && text.Contains(_mediaFileName, StringComparison.OrdinalIgnoreCase);

    private static string DisplayValueName(string valueName) =>
        string.IsNullOrEmpty(valueName) ? "(default)" : valueName;

    private static bool ContainsBytesIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.IsEmpty || haystack.Length < needle.Length)
        {
            return false;
        }

        for (var index = 0; index <= haystack.Length - needle.Length; index++)
        {
            var matched = true;
            for (var offset = 0; offset < needle.Length; offset++)
            {
                if (ToLowerAscii(haystack[index + offset]) != ToLowerAscii(needle[offset]))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    private static int ToLowerAscii(byte value) =>
        value is >= (byte)'A' and <= (byte)'Z' ? value + 32 : value;

    private static RegistryKey? OpenRegistryKey(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var separatorIndex = trimmed.IndexOf('\\');
        var hive = separatorIndex < 0 ? trimmed : trimmed[..separatorIndex];
        var subKeyPath = separatorIndex < 0 ? string.Empty : trimmed[(separatorIndex + 1)..];

        RegistryKey? baseKey = hive.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
            "HKU" or "HKEY_USERS" => Registry.Users,
            "HKCC" or "HKEY_CURRENT_CONFIG" => Registry.CurrentConfig,
            _ => null,
        };

        if (baseKey is null)
        {
            return null;
        }

        if (subKeyPath.Length == 0)
        {
            return baseKey;
        }

        using (baseKey)
        {
            return baseKey.OpenSubKey(subKeyPath, writable: false);
        }
    }

    private static bool IsSkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SecurityException;

    private static bool IsRegistrySkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or NotSupportedException
            or SecurityException;

    private readonly record struct FileScanWork(string Root, string FullPath);
}

/// <summary>
/// Live FileSystemWatcher session over the scan roots. Events are recorded as
/// "time | root-relative-path | change-kind" and excluded paths are ignored.
/// </summary>
public sealed class WatcherSession : IDisposable
{
    private readonly object _gate = new();
    private readonly List<string> _events = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly IReadOnlyList<string> _exclusions;
    private bool _disposed;

    public WatcherSession(IReadOnlyList<ScanRoot> fileRoots, IReadOnlyList<string> excludePaths)
    {
        ArgumentNullException.ThrowIfNull(fileRoots);
        ArgumentNullException.ThrowIfNull(excludePaths);

        _exclusions = PathExclusions.NormalizeExclusions(excludePaths);
        foreach (var root in fileRoots)
        {
            if (root.Kind != ScanRootKind.FileSystem || string.IsNullOrWhiteSpace(root.Path))
            {
                continue;
            }

            string fullRoot;
            try
            {
                fullRoot = PathExclusions.NormalizePath(root.Path);
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                continue;
            }

            if (PathExclusions.IsExcluded(fullRoot, _exclusions) || !Directory.Exists(fullRoot))
            {
                continue;
            }

            try
            {
                var watcher = new FileSystemWatcher(fullRoot)
                {
                    IncludeSubdirectories = true,
                    Filter = "*",
                    NotifyFilter = NotifyFilters.FileName
                        | NotifyFilters.DirectoryName
                        | NotifyFilters.LastWrite
                        | NotifyFilters.CreationTime
                        | NotifyFilters.Size,
                };

                watcher.Created += (_, args) => Record(fullRoot, args.FullPath, "Created");
                watcher.Changed += (_, args) => Record(fullRoot, args.FullPath, "Changed");
                watcher.Deleted += (_, args) => Record(fullRoot, args.FullPath, "Deleted");
                watcher.Renamed += (_, args) => Record(fullRoot, args.FullPath, "Renamed");
                watcher.Error += (_, _) => { };
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception exception) when (IsSkippable(exception))
            {
                // A root we cannot watch simply contributes no events.
            }
        }
    }

    public IReadOnlyList<string> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public void Dispose()
    {
        FileSystemWatcher[] watchers;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            watchers = _watchers.ToArray();
            _watchers.Clear();
        }

        foreach (var watcher in watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (Exception)
            {
                // Dispose must never throw.
            }

            try
            {
                watcher.Dispose();
            }
            catch (Exception)
            {
                // Dispose must never throw.
            }
        }
    }

    private void Record(string root, string fullPath, string changeKind)
    {
        try
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return;
            }

            var normalized = PathExclusions.NormalizePath(fullPath);
            if (PathExclusions.IsExcluded(normalized, _exclusions))
            {
                return;
            }

            var relativePath = Path.GetRelativePath(root, normalized);
            var line = $"{DateTime.UtcNow:O} | {relativePath} | {changeKind}";

            lock (_gate)
            {
                if (!_disposed)
                {
                    _events.Add(line);
                }
            }
        }
        catch (Exception exception) when (IsSkippable(exception))
        {
            // Watcher callbacks run on the thread pool; never let one abort the process.
        }
    }

    private static bool IsSkippable(Exception exception) =>
        exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SecurityException;
}
