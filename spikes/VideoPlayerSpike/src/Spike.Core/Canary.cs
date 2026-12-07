using System.IO;
using System.Security.Cryptography;

namespace Spike.Core;

/// <summary>
/// Creates the 64-byte marker planted into generated media. Finding it anywhere
/// outside the intentionally excluded media directory is a plaintext leak.
/// </summary>
public static class Canary
{
    public const int PatternSize = 64;

    /// <summary>
    /// Returns a fresh cryptographically random 64-byte pattern. Two calls never
    /// intentionally reuse the same pattern.
    /// </summary>
    public static byte[] CreatePattern()
    {
        var pattern = new byte[PatternSize];
        RandomNumberGenerator.Fill(pattern);
        return pattern;
    }

    /// <summary>
    /// Creates or overwrites <paramref name="path"/> with zero padding followed by
    /// <paramref name="pattern"/>. Used by tests and the S10 control-leak probe to
    /// embed the canary inside a larger, realistic file.
    /// </summary>
    public static void EmbedInFile(string path, byte[] pattern, int leadingPaddingBytes = 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(pattern);

        if (pattern.Length == 0)
        {
            throw new ArgumentException("The canary pattern must not be empty.", nameof(pattern));
        }

        if (leadingPaddingBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leadingPaddingBytes));
        }

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        if (leadingPaddingBytes > 0)
        {
            stream.SetLength(leadingPaddingBytes);
            stream.Position = leadingPaddingBytes;
        }

        stream.Write(pattern, 0, pattern.Length);
    }
}
