using System.Reflection;
using Niskala.Security.MemoryProtection;

namespace Niskala.UnitTests;

public sealed class SecureBufferTests
{
    [Fact]
    public void SecureBuffer_ZeroesOnDispose()
    {
        var buffer = SecureBuffer.From(new byte[] { 1, 2, 3, 4, 5 });

        var payload = GetPinnedPayload(buffer);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, payload);

        buffer.Dispose();

        Assert.True(buffer.Span.IsEmpty);
        Assert.All(payload, b => Assert.Equal(0, b));
    }

    [Fact]
    public void SecureBuffer_DisposeIsIdempotent()
    {
        var buffer = SecureBuffer.From(new byte[] { 9, 8, 7 });

        buffer.Dispose();
        buffer.Dispose();

        Assert.True(buffer.Span.IsEmpty);
    }

    [Fact]
    public void SecureBuffer_CopyAfterDispose_Throws()
    {
        var buffer = SecureBuffer.From(new byte[] { 1 });
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.Copy());
    }

    [Fact]
    public void SecureBuffer_CreateIsZeroed()
    {
        using var buffer = SecureBuffer.Create(32);

        Assert.Equal(32, buffer.Span.Length);
        Assert.All(buffer.Span.ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void SecureBuffer_FromCopiesData()
    {
        var source = new byte[] { 10, 20, 30 };

        using var buffer = SecureBuffer.From(source);
        source[0] = 99;

        Assert.Equal(new byte[] { 10, 20, 30 }, buffer.Span.ToArray());
    }

    [Fact]
    public void SecureBuffer_CopyReturnsDefensiveCopy()
    {
        using var buffer = SecureBuffer.From(new byte[] { 1, 2, 3 });

        var copy = buffer.Copy();
        copy[0] = 42;

        Assert.Equal(1, buffer.Span[0]);
    }

    private static byte[] GetPinnedPayload(SecureBuffer buffer)
    {
        var field = typeof(SecureBuffer).GetField("_buffer", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return Assert.IsType<byte[]>(field!.GetValue(buffer));
    }
}
