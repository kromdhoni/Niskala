using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;
using Niskala.Security.KeyManagement;

namespace Niskala.Storage;

/// <summary>
/// File-system implementation of <see cref="IVaultHeaderStore"/> using the v1 binary codec.
/// </summary>
public sealed class FileVaultHeaderStore : IVaultHeaderStore
{
    private const string HeaderFileName = "vault.header";

    public VaultHeader Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var bytes = File.ReadAllBytes(path);
        return VaultHeaderCodec.Deserialize(bytes);
    }

    public void WriteAtomic(string path, VaultHeader header, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(header);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + ".tmp";
        var bytes = VaultHeaderCodec.Serialize(header);

        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: overwrite);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public IDisposable AcquireExclusive(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    public IReadOnlyList<string> EnumerateVaultHeaders(string root)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (!Directory.Exists(root))
        {
            return Array.Empty<string>();
        }

        var matches = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (string.Equals(Path.GetFileName(file), HeaderFileName, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(file);
                    break;
                }
            }
        }

        matches.Sort(StringComparer.OrdinalIgnoreCase);
        return matches;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
