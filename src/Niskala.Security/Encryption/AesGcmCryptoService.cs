using System.Security.Cryptography;
using Niskala.Domain.Contracts;

namespace Niskala.Security.Encryption;

/// <summary>
/// AES-256-GCM with a random 12-byte nonce per encryption and a 16-byte tag.
/// </summary>
public sealed class AesGcmCryptoService : ICryptoService
{
    private const int KeySizeInBytes = 32;
    private const int NonceSizeInBytes = 12;
    private const int TagSizeInBytes = 16;

    public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad, out byte[] nonce12)
    {
        ValidateKey(key);

        nonce12 = RandomNumberGenerator.GetBytes(NonceSizeInBytes);
        var ciphertextWithTag = new byte[plaintext.Length + TagSizeInBytes];

        using var aes = new AesGcm(key, TagSizeInBytes);
        aes.Encrypt(
            nonce12,
            plaintext,
            ciphertextWithTag.AsSpan(0, plaintext.Length),
            ciphertextWithTag.AsSpan(plaintext.Length, TagSizeInBytes),
            aad);

        return ciphertextWithTag;
    }

    public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> ciphertextWithTag, ReadOnlySpan<byte> aad)
    {
        ValidateKey(key);

        if (nonce12.Length != NonceSizeInBytes)
        {
            throw new ArgumentException($"Nonce must be {NonceSizeInBytes} bytes.", nameof(nonce12));
        }

        if (ciphertextWithTag.Length < TagSizeInBytes)
        {
            throw new ArgumentException($"Ciphertext must include a {TagSizeInBytes}-byte tag.", nameof(ciphertextWithTag));
        }

        var ciphertextLength = ciphertextWithTag.Length - TagSizeInBytes;
        var plaintext = new byte[ciphertextLength];

        using var aes = new AesGcm(key, TagSizeInBytes);
        aes.Decrypt(
            nonce12,
            ciphertextWithTag[..ciphertextLength],
            ciphertextWithTag[ciphertextLength..],
            plaintext,
            aad);

        return plaintext;
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySizeInBytes)
        {
            throw new ArgumentException($"Key must be {KeySizeInBytes} bytes.", nameof(key));
        }
    }
}
