using System.Buffers.Binary;
using System.Security.Cryptography;
using Spike.Core;

namespace Spike.Tests;

public sealed class ChunkedCryptoTests
{
    private const int ChunkSize = 4 * 1024 * 1024;
    private const int HeaderSize = 66;

    [Fact]
    public void Encrypt_Decrypt_Roundtrip()
    {
        const int size = 10 * 1024 * 1024;
        var plaintext = TestData.CreatePlaintext(size);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        Assert.NotEmpty(ciphertext);

        var path = TestData.WriteTempFile(ciphertext);
        try
        {
            using var stream = ChunkedEncryptor.OpenRead(path, dek);
            var decrypted = TestData.ReadAll(stream);
            Assert.Equal(plaintext, decrypted);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Encrypt_SameDekTwice_Throws()
    {
        var plaintext = TestData.CreatePlaintext(1024);
        var (dek, identity) = TestData.CreateKey();

        using var first = new MemoryStream();
        ChunkedEncryptor.Encrypt(new MemoryStream(plaintext), first, dek, identity);
        Assert.NotEmpty(first.ToArray());

        using var second = new MemoryStream();
        Assert.Throws<InvalidOperationException>(
            () => ChunkedEncryptor.Encrypt(new MemoryStream(plaintext), second, dek, identity));
        Assert.Empty(second.ToArray());
    }

    [Fact]
    public void Encrypt_EmptyPlaintext_Roundtrip()
    {
        var plaintext = Array.Empty<byte>();
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        TestData.WithTempFile(ciphertext, path =>
        {
            using var stream = ChunkedEncryptor.OpenRead(path, dek);
            Assert.Equal(0, stream.Length);
            Assert.Equal(0, stream.Read(new byte[1], 0, 1));
            Assert.Empty(TestData.ReadAll(stream));
        });
    }

    [Fact]
    public void IdentityMismatch_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(1024);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        using var source = new MemoryStream(ciphertext, writable: false);
        var otherIdentity = new ObjectIdentity(Guid.NewGuid(), Guid.NewGuid());

        Assert.Throws<IOException>(() => new DecryptedReadStream(source, dek, otherIdentity));
    }

    [Fact]
    public void Header_MatchesLockedFormat()
    {
        const int size = 10 * 1024 * 1024;
        const int totalChunks = 3;
        var plaintext = TestData.CreatePlaintext(size);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        var manifestBodyLength = 4 + (totalChunks * (8 + 32));
        var expectedTotalLength = HeaderSize
            + size
            + (totalChunks * 16)
            + 12
            + 4
            + manifestBodyLength
            + 16;

        Assert.Equal(expectedTotalLength, ciphertext.Length);
        Assert.Equal("NISPSPIK"u8.ToArray(), ciphertext[..8]);
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16BigEndian(ciphertext.AsSpan(8, 2)));
        Assert.Equal((uint)ChunkSize, BinaryPrimitives.ReadUInt32BigEndian(ciphertext.AsSpan(10, 4)));
        Assert.Equal(identity.VaultId, new Guid(ciphertext.AsSpan(14, 16)));
        Assert.Equal(identity.ObjectId, new Guid(ciphertext.AsSpan(30, 16)));
        Assert.Equal((ulong)totalChunks, BinaryPrimitives.ReadUInt64BigEndian(ciphertext.AsSpan(50, 8)));
        Assert.Equal((ulong)size, BinaryPrimitives.ReadUInt64BigEndian(ciphertext.AsSpan(58, 8)));
    }

    [Fact]
    public void TamperedChunk_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(10 * 1024 * 1024);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        var tamperIndex = HeaderSize + ChunkSize + 16 + 12345;
        ciphertext[tamperIndex] ^= 0x01;

        TestData.WithTempFile(ciphertext, path =>
        {
            var exception = Record.Exception(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(path, dek);
                TestData.ReadAll(stream);
            });

            Assert.IsType<IOException>(exception);
        });
    }

    [Fact]
    public void TamperedHeader_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(10 * 1024 * 1024);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        // Flip the version field: header must be rejected before any chunk is read.
        ciphertext[9] ^= 0x01;

        TestData.WithTempFile(ciphertext, path =>
        {
            var exception = Record.Exception(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(path, dek);
            });

            Assert.IsType<IOException>(exception);
        });
    }

    [Fact]
    public void TruncatedFile_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(10 * 1024 * 1024);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        var truncated = ciphertext[..^100];

        TestData.WithTempFile(truncated, path =>
        {
            var exception = Record.Exception(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(path, dek);
                TestData.ReadAll(stream);
            });

            Assert.IsType<IOException>(exception);
        });
    }

    [Fact]
    public void WrongDek_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(10 * 1024 * 1024);
        var (dek, identity) = TestData.CreateKey();
        var wrongDek = new byte[32];
        RandomNumberGenerator.Fill(wrongDek);
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        TestData.WithTempFile(ciphertext, path =>
        {
            var exception = Record.Exception(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(path, wrongDek);
                TestData.ReadAll(stream);
            });

            Assert.IsType<IOException>(exception);
        });
    }

    [Fact]
    public void ManifestReorder_ThrowsIOException()
    {
        var plaintext = TestData.CreatePlaintext(10 * 1024 * 1024);
        var (dek, identity) = TestData.CreateKey();
        var ciphertext = TestData.EncryptToArray(plaintext, dek, identity);

        var blockLength = ChunkSize + 16;
        var firstBlock = ciphertext.AsSpan(HeaderSize, blockLength).ToArray();
        ciphertext.AsSpan(HeaderSize + blockLength, blockLength).CopyTo(ciphertext.AsSpan(HeaderSize, blockLength));
        firstBlock.CopyTo(ciphertext.AsSpan(HeaderSize + blockLength, blockLength));

        TestData.WithTempFile(ciphertext, path =>
        {
            var exception = Record.Exception(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(path, dek);
                TestData.ReadAll(stream);
            });

            Assert.IsType<IOException>(exception);
        });
    }
}

internal static class TestData
{
    public static byte[] CreatePlaintext(int length)
    {
        var data = new byte[length];
        RandomNumberGenerator.Fill(data);
        return data;
    }

    public static (byte[] Dek, ObjectIdentity Identity) CreateKey()
    {
        var (identity, dek) = ChunkedEncryptor.CreateIdentity();
        return (dek, identity);
    }

    public static byte[] EncryptToArray(byte[] plaintext, byte[] dek, ObjectIdentity identity)
    {
        using var source = new MemoryStream(plaintext, writable: false);
        using var destination = new MemoryStream();
        ChunkedEncryptor.Encrypt(source, destination, dek, identity);
        return destination.ToArray();
    }

    public static string WriteTempFile(byte[] bytes)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "niskala-spike-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static void WithTempFile(byte[] bytes, Action<string> action)
    {
        var path = WriteTempFile(bytes);
        try
        {
            action(path);
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary container.
            }
        }
    }

    public static byte[] ReadAll(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
