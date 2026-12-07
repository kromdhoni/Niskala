using System.IO;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;
using Spike.Core;

namespace Spike.LibVlcHost;

/// <summary>
/// Adapts a <see cref="Stream"/> to libVLC's media callbacks. All callbacks are
/// serialized, never throw across the native boundary, and stop serving once the
/// underlying stream is locked or disposed.
/// </summary>
/// <remarks>
/// libVLC invokes read/seek callbacks from its own demux threads, while
/// <see cref="DecryptedReadStream"/> is not thread-safe, so every access is taken
/// under a single gate. The caller owns the supplied stream; this bridge never
/// disposes it. Locking is cooperative: once <see cref="MarkLocked"/> is called
/// (from the stream's <c>Locked</c> event) every later callback reports EOF or a
/// failed seek instead of touching the stream.
/// </remarks>
internal sealed class VlcCallbackBridge : MediaInput
{
    /// <summary>Upper bound for a single read so a very large native request is served in chunks.</summary>
    internal const int MaxReadChunkBytes = 256 * 1024;

    private readonly Stream _stream;
    private readonly object _gate = new();
    private readonly EventHandler _lockedHandler;

    private byte[] _buffer = new byte[MaxReadChunkBytes];
    private volatile bool _locked;

    public VlcCallbackBridge(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _lockedHandler = OnStreamLocked;

        if (stream is DecryptedReadStream decrypted)
        {
            decrypted.Locked += _lockedHandler;
        }
    }

    public bool IsLocked => _locked;

    /// <summary>
    /// Stops serving reads/seeks. Called by the owning player when the decrypted
    /// stream is locked, and directly by unit tests.
    /// </summary>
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

                var length = _stream.Length;
                if (length < 0)
                {
                    return false;
                }

                size = (ulong)length;

                if (_stream.CanSeek)
                {
                    _stream.Seek(0, SeekOrigin.Begin);
                }

                return true;
            }
        }
        catch (ObjectDisposedException)
        {
            MarkLocked();
            return false;
        }
        catch (Exception)
        {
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
                if (_locked)
                {
                    return 0;
                }

                var buffer = _buffer;
                if (buffer.Length == 0)
                {
                    return 0;
                }

                var count = (int)Math.Min(len, (uint)buffer.Length);
                var read = _stream.Read(buffer, 0, count);
                if (read <= 0)
                {
                    return 0;
                }

                Marshal.Copy(buffer, 0, buf, read);
                return read;
            }
        }
        catch (ObjectDisposedException)
        {
            MarkLocked();
            return 0;
        }
        catch (Exception)
        {
            // EOF is the safest signal for a corrupt/removed source: libVLC stops
            // the input instead of receiving an exception across the native boundary.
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

                var target = (long)offset;
                var actual = _stream.Seek(target, SeekOrigin.Begin);
                return actual == target;
            }
        }
        catch (ObjectDisposedException)
        {
            MarkLocked();
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public override void Close()
    {
        // libVLC calls this when it has finished with the input. The caller owns
        // the stream, and rewinding it would race with a pending Lock().
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_stream is DecryptedReadStream decrypted)
            {
                decrypted.Locked -= _lockedHandler;
            }

            lock (_gate)
            {
                _locked = true;
                _buffer = Array.Empty<byte>();
            }
        }

        base.Dispose(disposing);
    }

    private void OnStreamLocked(object? sender, EventArgs e) => MarkLocked();
}
