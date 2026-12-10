using Niskala.Domain.Entities;

namespace Niskala.Domain.Contracts;

/// <summary>
/// Persists and locates vault headers on disk.
/// </summary>
public interface IVaultHeaderStore
{
    /// <summary>
    /// Reads and validates the vault header at <paramref name="path"/>.
    /// </summary>
    /// <exception cref="System.IO.IOException">The file cannot be read.</exception>
    /// <exception cref="System.FormatException">The header is invalid or its checksum does not match.</exception>
    VaultHeader Read(string path);

    /// <summary>
    /// Serializes the header and writes it atomically (temporary file plus rename).
    /// </summary>
    /// <param name="overwrite">If <see langword="true"/>, an existing file at <paramref name="path"/> is replaced.</param>
    void WriteAtomic(string path, VaultHeader header, bool overwrite = false);

    /// <summary>
    /// Opens the header file with <see cref="System.IO.FileShare.None"/> until the returned handle is disposed.
    /// </summary>
    /// <exception cref="System.IO.IOException">The file is held by another process or handle.</exception>
    IDisposable AcquireExclusive(string path);

    /// <summary>
    /// Returns the paths of all <c>vault.header</c> files immediately below <paramref name="root"/>, sorted.
    /// A missing root yields an empty list.
    /// </summary>
    IReadOnlyList<string> EnumerateVaultHeaders(string root);
}
