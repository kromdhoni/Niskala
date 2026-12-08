using System.IO;
using System.Runtime.InteropServices;
using Spike.Core;
using Spike.MediaFoundation;

namespace Spike.Tests;

/// <summary>
/// Unit tests for the <see cref="DecryptedByteStream"/> COM bridge. These tests
/// exercise the bridge's HRESULT semantics directly against a
/// <see cref="DecryptedReadStream"/> over an in-memory container; no Media
/// Foundation native code is initialized.
/// </summary>
public sealed class MfByteStreamTests
{
    // IID_IMFByteStream, from mfobjects.h (Windows SDK 10.0.14393).
    private static readonly Guid IidImfByteStream =
        new("ad4c1b00-4bf7-422f-9175-756693d9130d");

    // MFBYTESTREAM_IS_READABLE | MFBYTESTREAM_IS_SEEKABLE (mfobjects.h).
    private const uint ReadableSeekable = 0x00000001 | 0x00000004;

    // MFBYTESTREAM_SEEK_ORIGIN (mfobjects.h): msoBegin = 0, msoCurrent = 1.
    private const uint SeekOriginBegin = 0;
    private const uint SeekOriginCurrent = 1;

    [Fact]
    public void Constructor_NullInner_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DecryptedByteStream(null!));
    }

    [Fact]
    public void Unknown_ExposesComInterfacePointer()
    {
        using var bridge = CreateBridge(out var inner, out var dek, out var identity);
        using (inner)
        {
            var unknown = bridge.Unknown;
            try
            {
                Assert.NotEqual(IntPtr.Zero, unknown);

                // The CCW must answer QueryInterface for the canonical
                // IMFByteStream IID, otherwise the MF source resolver rejects it.
                var queryInterface = Marshal.QueryInterface(
                    unknown, IidImfByteStream, out var byteStreamPointer);
                try
                {
                    Assert.Equal(0, queryInterface);
                    Assert.NotEqual(IntPtr.Zero, byteStreamPointer);
                }
                finally
                {
                    if (byteStreamPointer != IntPtr.Zero)
                    {
                        Marshal.Release(byteStreamPointer);
                    }
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
    }

    [Fact]
    public void ByteStream_ReadSeekSemantics_MatchInnerStream()
    {
        using var bridge = CreateBridge(out var inner, out var dek, out var identity);
        using (inner)
        {
            Assert.True(bridge.IsServing);

            // GetCapabilities reports a readable, seekable stream. The
            // implementation mirrors MF's own file byte stream, which also sets
            // MFBYTESTREAM_DOES_NOT_USE_NETWORK (0x805) — the required
            // contract is the readable|seekable bits, not an exact mask.
            Assert.Equal(0, bridge.HrGetCapabilities(out var capabilities));
            Assert.Equal(ReadableSeekable, capabilities & ReadableSeekable);

            // GetLength mirrors the inner stream length.
            Assert.Equal(0, bridge.HrGetLength(out var length));
            Assert.Equal((ulong)inner.Length, length);

            // GetCurrentPosition starts at zero like a fresh inner stream.
            Assert.Equal(0, bridge.HrGetCurrentPosition(out var position));
            Assert.Equal((ulong)inner.Position, position);

            // Seek(begin, N) mirrors inner Seek(Begin, N).
            Assert.Equal(0, bridge.HrSeek(SeekOriginBegin, 77, out var seeked));
            Assert.Equal(77UL, seeked);
            Assert.Equal(77, inner.Position);

            // Seek(current, delta) mirrors inner Seek(Current, delta).
            Assert.Equal(0, bridge.HrSeek(SeekOriginCurrent, 23, out var seekedRelative));
            Assert.Equal(100UL, seekedRelative);
            Assert.Equal(100, inner.Position);

            // Read returns exactly the bytes the inner stream serves at the
            // same position and advances both cursors identically.
            var expected = new byte[101];
            var innerRead = inner.Read(expected, 0, expected.Length);
            Assert.Equal(0, bridge.HrSeek(SeekOriginBegin, 100, out _));

            var scratch = Marshal.AllocHGlobal(expected.Length);
            try
            {
                Assert.Equal(0, bridge.HrRead(scratch, (uint)expected.Length, out var bytesRead));
                Assert.Equal(innerRead, (int)bytesRead);

                var actual = new byte[bytesRead];
                Marshal.Copy(scratch, actual, 0, (int)bytesRead);
                Assert.Equal(expected.AsSpan(0, (int)bytesRead).ToArray(), actual);
            }
            finally
            {
                Marshal.FreeHGlobal(scratch);
            }

            Assert.Equal(inner.Position, (long)bytesAfterRead(bridge));

            static ulong bytesAfterRead(DecryptedByteStream b)
            {
                b.HrGetCurrentPosition(out var p);
                return p;
            }

            // A short read near the end returns what remains.
            Assert.Equal(0, bridge.HrSeek(SeekOriginBegin, inner.Length - 10, out _));
            var tail = Marshal.AllocHGlobal(64);
            try
            {
                Assert.Equal(0, bridge.HrRead(tail, 64, out var tailBytes));
                Assert.Equal(10U, tailBytes);
            }
            finally
            {
                Marshal.FreeHGlobal(tail);
            }

            // Reading at end-of-stream succeeds with zero bytes.
            Assert.Equal(0, bridge.HrSeek(SeekOriginBegin, inner.Length, out _));
            Assert.Equal(0, bridge.HrIsEndOfStream(out var isEnd));
            Assert.Equal(1, isEnd);

            var endBuffer = Marshal.AllocHGlobal(16);
            try
            {
                Assert.Equal(0, bridge.HrRead(endBuffer, 16, out var endBytes));
                Assert.Equal(0U, endBytes);
            }
            finally
            {
                Marshal.FreeHGlobal(endBuffer);
            }

            // Mid-stream the end-of-stream flag is clear.
            Assert.Equal(0, bridge.HrSeek(SeekOriginBegin, 0, out _));
            Assert.Equal(0, bridge.HrIsEndOfStream(out isEnd));
            Assert.Equal(0, isEnd);
        }
    }

    [Fact]
    public void ByteStream_AfterLock_ReadFails()
    {
        using var bridge = CreateBridge(out var inner, out var dek, out var identity);
        using (inner)
        {
            var lockFired = new ManualResetEventSlim(false);
            inner.Locked += (_, _) => lockFired.Set();

            inner.Lock();

            Assert.True(lockFired.IsSet, "DecryptedReadStream.Locked event did not fire.");
            Assert.False(bridge.IsServing, "The bridge must stop serving after Lock().");

            var buffer = Marshal.AllocHGlobal(64);
            try
            {
                Assert.True(bridge.HrRead(buffer, 64, out var bytesRead) < 0,
                    "Read must return a failure HRESULT after Lock().");
                Assert.Equal(0U, bytesRead);

                Assert.True(bridge.HrGetLength(out _) < 0,
                    "GetLength must return a failure HRESULT after Lock().");
                Assert.True(bridge.HrSeek(SeekOriginBegin, 0, out _) < 0,
                    "Seek must return a failure HRESULT after Lock().");
                Assert.True(bridge.HrGetCurrentPosition(out _) < 0,
                    "GetCurrentPosition must return a failure HRESULT after Lock().");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    [Fact]
    public void ByteStream_Close_IsNonDestructive()
    {
        using var bridge = CreateBridge(out var inner, out var dek, out var identity);
        using (inner)
        {
            // MF's source resolver and byte-stream handlers call Close between
            // failed resolution attempts, so Close must not revoke the stream;
            // only Lock (and Dispose) stop it from serving.
            Assert.Equal(0, bridge.HrClose());
            Assert.True(bridge.IsServing);

            var buffer = Marshal.AllocHGlobal(16);
            try
            {
                Assert.Equal(0, bridge.HrRead(buffer, 16, out var bytesRead));
                Assert.True(bytesRead > 0, "Read must keep serving after Close().");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    [Fact]
    public void ByteStream_NullBuffer_ReturnsPointerError()
    {
        using var bridge = CreateBridge(out var inner, out var dek, out var identity);
        using (inner)
        {
            Assert.True(bridge.HrRead(IntPtr.Zero, 16, out _) < 0,
                "Read with a null buffer must return a failure HRESULT.");
        }
    }

    private static DecryptedByteStream CreateBridge(
        out DecryptedReadStream inner,
        out byte[] dek,
        out ObjectIdentity identity)
    {
        (identity, dek) = ChunkedEncryptor.CreateIdentity();

        var plaintext = new byte[512 * 1024];
        for (var index = 0; index < plaintext.Length; index++)
        {
            plaintext[index] = (byte)(index & 0xFF);
        }

        var encrypted = new MemoryStream();
        using (var source = new MemoryStream(plaintext))
        {
            ChunkedEncryptor.Encrypt(source, encrypted, dek, identity);
        }

        encrypted.Position = 0;
        inner = new DecryptedReadStream(encrypted, dek, identity);
        return new DecryptedByteStream(inner);
    }
}
