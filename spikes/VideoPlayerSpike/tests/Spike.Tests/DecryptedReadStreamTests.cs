using Spike.Core;

namespace Spike.Tests;

public sealed class ContainerFixture
{
    public ContainerFixture()
    {
        Plaintext = TestData.CreatePlaintext((10 * 1024 * 1024) + 4093);
        (Dek, Identity) = TestData.CreateKey();
        Ciphertext = TestData.EncryptToArray(Plaintext, Dek, Identity);
    }

    public byte[] Plaintext { get; }

    public byte[] Dek { get; }

    public ObjectIdentity Identity { get; }

    public byte[] Ciphertext { get; }
}

public sealed class DecryptedReadStreamTests : IClassFixture<ContainerFixture>
{
    private const int ChunkSize = 4 * 1024 * 1024;

    private readonly ContainerFixture _fixture;

    public DecryptedReadStreamTests(ContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void SequentialRead_MatchesPlaintext()
    {
        using var stream = CreateStream();
        var actual = ReadSequentially(stream, 64 * 1024);

        Assert.Equal(_fixture.Plaintext, actual);
    }

    [Fact]
    public void RandomSeek_ReadsCorrectBytes()
    {
        var length = _fixture.Plaintext.Length;
        var positions = new List<long>
        {
            0,
            ChunkSize - 1,
            ChunkSize,
            ChunkSize + 1,
            (2 * ChunkSize) - 1,
            2 * ChunkSize,
            length - 1,
            length,
        };

        var random = new Random(12345);
        for (var i = 0; i < 60; i++)
        {
            positions.Add(random.NextInt64(0, length));
        }

        using var stream = CreateStream();
        var buffer = new byte[256 * 1024];

        foreach (var position in positions)
        {
            var remaining = length - position;
            var requested = remaining == 0
                ? 0
                : (int)Math.Min(buffer.Length, remaining);

            stream.Seek(position, SeekOrigin.Begin);
            var read = stream.Read(buffer, 0, requested);

            Assert.Equal(requested, read);
            Assert.Equal(
                _fixture.Plaintext.AsSpan((int)position, requested).ToArray(),
                buffer.AsSpan(0, read).ToArray());
            Assert.Equal(position + read, stream.Position);
        }
    }

    [Fact]
    public void SmallReads_AcrossChunkBoundary()
    {
        var start = ChunkSize - 16L;
        using var stream = CreateStream();
        stream.Seek(start, SeekOrigin.Begin);

        for (var i = 0; i < 48; i++)
        {
            var one = new byte[1];
            var read = stream.Read(one, 0, 1);

            Assert.Equal(1, read);
            Assert.Equal(_fixture.Plaintext[(int)(start + i)], one[0]);
        }
    }

    [Fact]
    public void PositionAndLength_Correct()
    {
        using var stream = CreateStream();

        Assert.Equal(_fixture.Plaintext.Length, stream.Length);
        Assert.Equal(0, stream.Position);

        var buffer = new byte[1000];
        Assert.Equal(1000, stream.Read(buffer, 0, buffer.Length));
        Assert.Equal(1000, stream.Position);

        Assert.Equal(ChunkSize - 5, stream.Seek(ChunkSize - 5, SeekOrigin.Begin));
        Assert.Equal(ChunkSize - 5, stream.Position);

        Assert.Equal(ChunkSize + 2, stream.Seek(7, SeekOrigin.Current));
        Assert.Equal(ChunkSize + 2, stream.Position);

        Assert.Equal(stream.Length - 9, stream.Seek(-9, SeekOrigin.End));
        Assert.Equal(stream.Length - 9, stream.Position);

        Assert.Equal(stream.Length, stream.Seek(stream.Length, SeekOrigin.Begin));
    }

    [Fact]
    public void ReadPastEnd_Returns0()
    {
        using var stream = CreateStream();
        var buffer = new byte[16];

        stream.Seek(stream.Length, SeekOrigin.Begin);
        Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));

        stream.Seek(stream.Length - 3, SeekOrigin.Begin);
        Assert.Equal(3, stream.Read(buffer, 0, buffer.Length));
        Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));
    }

    [Fact]
    public void SeekBeyondLength_ThrowsIOException()
    {
        using var stream = CreateStream();

        Assert.Throws<IOException>(() => stream.Seek(stream.Length + 1, SeekOrigin.Begin));
        Assert.Throws<IOException>(() => stream.Seek(1, SeekOrigin.End));
        Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.Begin));
    }

    [Fact]
    public void AfterLock_ReadThrowsObjectDisposed()
    {
        using var stream = CreateStream();
        stream.Lock();

        Assert.True(stream.IsLocked);
        Assert.Throws<ObjectDisposedException>(() => stream.Read(new byte[16], 0, 16));
        Assert.Throws<ObjectDisposedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<ObjectDisposedException>(() => _ = stream.Length);
        Assert.Throws<ObjectDisposedException>(() => _ = stream.Position);
        Assert.Throws<ObjectDisposedException>(() => stream.Position = 0);
    }

    [Fact]
    public void AfterLock_IsLockedTrue_and_LockedEventFired()
    {
        using var stream = CreateStream();
        var fired = 0;
        object? sender = null;
        stream.Locked += (s, _) =>
        {
            fired++;
            sender = s;
        };

        Assert.False(stream.IsLocked);
        stream.Lock();
        stream.Lock();

        Assert.True(stream.IsLocked);
        Assert.Equal(1, fired);
        Assert.Same(stream, sender);
    }

    [Fact]
    public void ReadAhead_MemoryBounded()
    {
        using var stream = CreateStream();
        var actual = ReadSequentially(stream, 64 * 1024);

        Assert.Equal(_fixture.Plaintext, actual);
        Assert.True(
            stream.AllocatedCacheBytes <= ChunkedCryptoOptions.DefaultReadAheadBytes + ChunkSize,
            $"Allocated cache was {stream.AllocatedCacheBytes} bytes.");
        Assert.True(
            stream.AllocatedCacheBytes < _fixture.Plaintext.Length,
            $"Allocated cache was {stream.AllocatedCacheBytes} bytes, plaintext is {_fixture.Plaintext.Length} bytes.");

        using var noReadAhead = CreateStream(readAheadBytes: 0);
        Assert.Equal(_fixture.Plaintext, ReadSequentially(noReadAhead, 64 * 1024));
        Assert.True(
            noReadAhead.AllocatedCacheBytes <= ChunkSize,
            $"Allocated cache was {noReadAhead.AllocatedCacheBytes} bytes.");
    }

    private DecryptedReadStream CreateStream(int readAheadBytes = ChunkedCryptoOptions.DefaultReadAheadBytes)
    {
        var source = new MemoryStream(_fixture.Ciphertext, writable: false);
        return new DecryptedReadStream(source, _fixture.Dek, _fixture.Identity, readAheadBytes);
    }

    private static byte[] ReadSequentially(Stream stream, int bufferSize)
    {
        using var result = new MemoryStream();
        var buffer = new byte[bufferSize];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }
}
