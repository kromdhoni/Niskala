using System.IO;
using System.Runtime.InteropServices;
using Spike.LibVlcHost;

namespace Spike.Tests;

public sealed class VlcBridgeTests
{
    [Fact]
    public void Bridge_SeeksMapToStreamPositions()
    {
        var data = Enumerable.Range(0, 512).Select(value => (byte)value).ToArray();
        var stream = new RecordingStream(data);
        using var bridge = new VlcCallbackBridge(stream);

        Assert.True(bridge.Open(out var size));
        Assert.Equal((ulong)data.Length, size);
        Assert.Equal(0L, stream.Position);
        Assert.NotEmpty(stream.LengthReads);

        var buffer = Marshal.AllocHGlobal(64);
        try
        {
            Assert.Equal(64, bridge.Read(buffer, 64));
            Assert.Equal(64L, stream.Position);
            Assert.Equal(new[] { 0L }, stream.ReadStarts);

            var first = new byte[64];
            Marshal.Copy(buffer, first, 0, first.Length);
            Assert.Equal(data.Take(64), first);

            Assert.True(bridge.Seek(100));
            Assert.Equal(100L, stream.Position);
            Assert.Contains(100L, stream.SeekTargets);

            Assert.Equal(32, bridge.Read(buffer, 32));
            var second = new byte[32];
            Marshal.Copy(buffer, second, 0, second.Length);
            Assert.Equal(data.Skip(100).Take(32), second);
            Assert.Equal(new[] { 0L, 100L }, stream.ReadStarts);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [Fact]
    public void Bridge_AfterLock_StopsServing()
    {
        var stream = new RecordingStream(new byte[128]);
        using var bridge = new VlcCallbackBridge(stream);

        Assert.True(bridge.Open(out _));
        var seeksBeforeLock = stream.SeekTargets.Count;
        bridge.MarkLocked();

        var buffer = Marshal.AllocHGlobal(16);
        try
        {
            Assert.Equal(0, bridge.Read(buffer, 16));
            Assert.False(bridge.Seek(32));
            Assert.False(bridge.Open(out var size));
            Assert.Equal(0UL, size);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        Assert.True(bridge.IsLocked);
        Assert.Empty(stream.ReadStarts);
        Assert.Equal(seeksBeforeLock, stream.SeekTargets.Count);
        Assert.Equal(0L, stream.Position);
    }

    [Fact]
    public void Bridge_DisposedStream_ReturnsZeroWithoutThrowing()
    {
        var stream = new RecordingStream(new byte[64]) { ThrowDisposed = true };
        using var bridge = new VlcCallbackBridge(stream);

        var buffer = Marshal.AllocHGlobal(16);
        try
        {
            Assert.Equal(0, bridge.Read(buffer, 16));
            Assert.True(bridge.IsLocked);
            Assert.False(bridge.Seek(0));
            Assert.False(bridge.Open(out _));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private sealed class RecordingStream : Stream
    {
        private readonly byte[] _data;
        private long _position;

        public RecordingStream(byte[] data)
        {
            _data = data;
        }

        public bool ThrowDisposed { get; set; }

        public List<long> ReadStarts { get; } = new();

        public List<long> SeekTargets { get; } = new();

        public List<long> LengthReads { get; } = new();

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length
        {
            get
            {
                ThrowIfDisposed();
                LengthReads.Add(_data.Length);
                return _data.Length;
            }
        }

        public override long Position
        {
            get => _position;
            set
            {
                ThrowIfDisposed();
                _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ThrowIfDisposed();
            ReadStarts.Add(_position);
            var available = (int)Math.Min(count, _data.Length - _position);
            Array.Copy(_data, _position, buffer, offset, available);
            _position += available;
            return available;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ThrowIfDisposed();
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _data.Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };

            SeekTargets.Add(target);
            _position = target;
            return target;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void ThrowIfDisposed()
        {
            if (ThrowDisposed)
            {
                throw new ObjectDisposedException(nameof(RecordingStream));
            }
        }
    }
}
