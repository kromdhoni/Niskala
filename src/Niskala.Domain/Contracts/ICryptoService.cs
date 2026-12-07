namespace Niskala.Domain.Contracts;

/// <summary>
/// Authenticated symmetric encryption.
/// </summary>
public interface ICryptoService
{
    /// <summary>
    /// Encrypts <paramref name="plaintext"/> and returns ciphertext followed by the authentication tag.
    /// </summary>
    byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad, out byte[] nonce12);

    /// <summary>
    /// Decrypts ciphertext-with-tag produced by <see cref="Encrypt"/>.
    /// </summary>
    /// <exception cref="System.Security.Cryptography.CryptographicException">Authentication failed.</exception>
    byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> ciphertextWithTag, ReadOnlySpan<byte> aad);
}
