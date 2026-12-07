using System.Security.Cryptography;
using Niskala.Security.Encryption;

namespace Niskala.UnitTests;

public sealed class AesGcmTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] OtherKey = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] Plaintext = "niskala secret payload"u8.ToArray();
    private static readonly byte[] Aad = "header"u8.ToArray();

    [Fact]
    public void EncryptDecrypt_Roundtrip()
    {
        var service = new AesGcmCryptoService();

        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);

        Assert.Equal(12, nonce.Length);
        Assert.Equal(Plaintext.Length + 16, ciphertext.Length);
        Assert.NotEqual(Plaintext, ciphertext);

        var decrypted = service.Decrypt(Key, nonce, ciphertext, Aad);

        Assert.Equal(Plaintext, decrypted);
    }

    [Fact]
    public void EncryptDecrypt_EmptyPlaintext_Roundtrip()
    {
        var service = new AesGcmCryptoService();

        var ciphertext = service.Encrypt(Key, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty, out var nonce);

        Assert.Equal(16, ciphertext.Length);
        Assert.Empty(service.Decrypt(Key, nonce, ciphertext, ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void WrongKey_Throws()
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);

        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt(OtherKey, nonce, ciphertext, Aad));
    }

    [Fact]
    public void TamperedCiphertext_Throws()
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);
        ciphertext[0] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt(Key, nonce, ciphertext, Aad));
    }

    [Fact]
    public void TamperedTag_Throws()
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);
        ciphertext[^1] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt(Key, nonce, ciphertext, Aad));
    }

    [Fact]
    public void TamperedAad_Throws()
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);

        Assert.ThrowsAny<CryptographicException>(() =>
            service.Decrypt(Key, nonce, ciphertext, "different"u8));
    }

    [Fact]
    public void Nonce_IsRandomPerCall()
    {
        var service = new AesGcmCryptoService();

        service.Encrypt(Key, Plaintext, Aad, out var first);
        service.Encrypt(Key, Plaintext, Aad, out var second);

        Assert.Equal(12, first.Length);
        Assert.Equal(12, second.Length);
        Assert.False(first.AsSpan().SequenceEqual(second));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(31)]
    [InlineData(33)]
    public void Encrypt_InvalidKeyLength_Throws(int length)
    {
        var service = new AesGcmCryptoService();

        Assert.Throws<ArgumentException>(() =>
            service.Encrypt(new byte[length], Plaintext, Aad, out _));
    }

    [Fact]
    public void Decrypt_InvalidKeyLength_Throws()
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out var nonce);

        Assert.Throws<ArgumentException>(() =>
            service.Decrypt(new byte[16], nonce, ciphertext, Aad));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(16)]
    public void Decrypt_InvalidNonceLength_Throws(int length)
    {
        var service = new AesGcmCryptoService();
        var ciphertext = service.Encrypt(Key, Plaintext, Aad, out _);

        Assert.Throws<ArgumentException>(() =>
            service.Decrypt(Key, new byte[length], ciphertext, Aad));
    }

    [Fact]
    public void Decrypt_TooShortCiphertext_Throws()
    {
        var service = new AesGcmCryptoService();

        Assert.Throws<ArgumentException>(() =>
            service.Decrypt(Key, new byte[12], new byte[15], Aad));
    }
}
