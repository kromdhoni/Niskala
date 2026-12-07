using System.Security.Cryptography;

namespace Niskala.Security.KeyManagement;

/// <summary>
/// RFC 4648 Base32 (A-Z, 2-7, no padding) codec for 32-byte recovery keys.
/// </summary>
public static class RecoveryKeyCodec
{
    public const int KeySize = 32;
    public const int EncodedLength = 52;

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>
    /// Generates a 32-byte recovery key from the system CSPRNG.
    /// </summary>
    public static byte[] Generate() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>
    /// Encodes <paramref name="key"/> as unpadded Base32. A 32-byte key yields exactly 52 characters.
    /// </summary>
    public static string Encode(ReadOnlySpan<byte> key)
    {
        if (key.Length == 0)
        {
            return string.Empty;
        }

        var output = new char[(key.Length * 8 + 4) / 5];
        var buffer = 0u;
        var bits = 0;
        var index = 0;

        foreach (var value in key)
        {
            buffer = (buffer << 8) | value;
            bits += 8;

            while (bits >= 5)
            {
                output[index++] = Alphabet[(int)((buffer >> (bits - 5)) & 0x1Fu)];
                bits -= 5;
            }

            buffer &= bits == 0 ? 0u : (1u << bits) - 1u;
        }

        if (bits > 0)
        {
            output[index++] = Alphabet[(int)((buffer << (5 - bits)) & 0x1Fu)];
        }

        return new string(output, 0, index);
    }

    /// <summary>
    /// Parses a Base32 recovery key, ignoring whitespace and hyphens and accepting lowercase.
    /// </summary>
    /// <exception cref="FormatException">The text contains invalid characters or does not decode to 32 bytes.</exception>
    public static byte[] Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var output = new byte[KeySize];
        var outputLength = 0;
        var buffer = 0u;
        var bits = 0;

        foreach (var raw in text)
        {
            if (char.IsWhiteSpace(raw) || raw == '-')
            {
                continue;
            }

            var value = Alphabet.IndexOf(char.ToUpperInvariant(raw));
            if (value < 0)
            {
                throw new FormatException("Recovery key contains an invalid character.");
            }

            buffer = (buffer << 5) | (uint)value;
            bits += 5;

            while (bits >= 8)
            {
                if (outputLength == output.Length)
                {
                    throw new FormatException($"Recovery key must decode to {KeySize} bytes.");
                }

                output[outputLength++] = (byte)((buffer >> (bits - 8)) & 0xFFu);
                bits -= 8;
            }

            buffer &= bits == 0 ? 0u : (1u << bits) - 1u;
        }

        if (bits > 0 && buffer != 0)
        {
            throw new FormatException("Recovery key has non-zero trailing bits.");
        }

        if (outputLength != KeySize)
        {
            throw new FormatException($"Recovery key must decode to {KeySize} bytes.");
        }

        return output;
    }
}
