using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Niskala.Domain.Contracts;

namespace Niskala.Security.MemoryProtection;

/// <summary>
/// Pinned, zero-on-dispose byte buffer.
/// </summary>
public sealed class SecureBuffer : ISecureBuffer
{
    private byte[]? _buffer;
    private GCHandle _handle;

    private SecureBuffer(byte[] buffer)
    {
        _buffer = buffer;
        _handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
    }

    public ReadOnlySpan<byte> Span => _buffer is null ? ReadOnlySpan<byte>.Empty : (ReadOnlySpan<byte>)_buffer;

    /// <summary>
    /// Creates a buffer containing a pinned copy of <paramref name="data"/>.
    /// </summary>
    public static SecureBuffer From(ReadOnlySpan<byte> data)
    {
        var copy = new byte[data.Length];
        data.CopyTo(copy);
        return new SecureBuffer(copy);
    }

    /// <summary>
    /// Creates a zero-filled buffer of <paramref name="length"/> bytes.
    /// </summary>
    public static SecureBuffer Create(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        return new SecureBuffer(new byte[length]);
    }

    public byte[] Copy()
    {
        var buffer = _buffer ?? throw new ObjectDisposedException(nameof(SecureBuffer));
        return buffer.ToArray();
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is null)
        {
            return;
        }

        try
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
        finally
        {
            if (_handle.IsAllocated)
            {
                _handle.Free();
            }
        }
    }
}
