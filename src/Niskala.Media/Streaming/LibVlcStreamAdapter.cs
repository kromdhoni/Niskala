using System.Buffers.Binary;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;
using Niskala.Security.ChunkedStorage;

namespace Niskala.Media.Streaming;

/// <summary>
/// Adapter yang menyajikan <see cref="DecryptedObjectStream"/> (sebuah <see cref="Stream"/>)
/// ke libVLC melalui <see cref="MediaInput"/> callback, sehingga decrypted bytes langsung
/// mengalir ke demuxer tanpa pernah ditulis sebagai file plaintext di disk.
/// </summary>
internal sealed class LibVlcStreamAdapter : MediaInput
{
    private const int MaxReadChunkBytes = 256 * 1024;

    private readonly DecryptedObjectStream _stream;
    private readonly object _gate = new();
    private readonly byte[] _buffer = new byte[MaxReadChunkBytes];
    private volatile bool _locked;

    public LibVlcStreamAdapter(DecryptedObjectStream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    }

    public bool IsLocked => _locked;

    internal void MarkLocked() => _locked = true;

    public override bool Open(out ulong size)
    {
        size = 0;
        try
        {
            lock (_gate)
            {
                if (_locked)
                {
                    return false;
                }

                size = (ulong)_stream.Length;
                _stream.Position = 0;
                return true;
            }
        }
        catch
        {
            MarkLocked();
            return false;
        }
    }

    public override int Read(IntPtr buf, uint len)
    {
        if (buf == IntPtr.Zero || len == 0)
        {
            return 0;
        }

        try
        {
            lock (_gate)
            {
                if (_locked || _buffer.Length == 0)
                {
                    return 0;
                }

                var count = (int)Math.Min(len, _buffer.Length);
                var read = _stream.Read(_buffer, 0, count);
                if (read <= 0)
                {
                    return 0;
                }

                Marshal.Copy(_buffer, 0, buf, read);
                return read;
            }
        }
        catch
        {
            MarkLocked();
            return 0;
        }
    }

    public override bool Seek(ulong offset)
    {
        try
        {
            lock (_gate)
            {
                if (_locked || offset > long.MaxValue)
                {
                    return false;
                }

                var actual = _stream.Seek((long)offset, System.IO.SeekOrigin.Begin);
                return actual == (long)offset;
            }
        }
        catch
        {
            MarkLocked();
            return false;
        }
    }

    public override void Close()
    {
        // Pemilik stream (caller) yang mengelola siklus hidup; jangan dispose di sini.
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _locked = true;
        }
        base.Dispose(disposing);
    }
}
