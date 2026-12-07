using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace Spike.Core;

/// <summary>
/// Read-only, seekable view over a chunked AES-256-GCM container.
/// The stream decrypts chunks lazily and keeps a small LRU of decrypted chunks;
/// it never decrypts the whole container into memory. Not thread-safe.
/// </summary>
public sealed class DecryptedReadStream : Stream
{
    private readonly Stream _source;
    private readonly byte[] _dek;
    private readonly byte[] _header;
    private readonly uint _noncePrefix;
    private readonly int _totalChunks;
    private readonly long _length;
    private readonly long[] _chunkOffsets;
    private readonly int[] _chunkCipherLengths;
    private readonly byte[] _chunkHashes;
    private readonly ChunkSlot[] _slots;

    private AesGcm? _aes;
    private long _position;
    private long _useCounter;
    private bool _locked;
    private bool _disposed;

    public DecryptedReadStream(
        Stream encryptedSource,
        byte[] dek,
        ObjectIdentity identity,
        int readAheadBytes = ChunkedCryptoOptions.DefaultReadAheadBytes)
    {
        ArgumentNullException.ThrowIfNull(encryptedSource);
        ArgumentNullException.ThrowIfNull(dek);

        if (dek.Length != ChunkedCryptoOptions.DekSize)
        {
            throw new ArgumentException(
                $"DEK must be {ChunkedCryptoOptions.DekSize} bytes.", nameof(dek));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(readAheadBytes);

        if (!encryptedSource.CanRead)
        {
            throw new ArgumentException("Encrypted source must be readable.", nameof(encryptedSource));
        }

        if (!encryptedSource.CanSeek)
        {
            throw new ArgumentException("Encrypted source must be seekable.", nameof(encryptedSource));
        }

        _source = encryptedSource;
        _dek = (byte[])dek.Clone();

        try
        {
            var header = ContainerHeaderCodec.ReadFrom(encryptedSource);

            if (header.VaultId != identity.VaultId || header.ObjectId != identity.ObjectId)
            {
                throw new IOException(
                    "Encrypted container identity does not match the supplied object identity.");
            }

            if (header.PlaintextLength > long.MaxValue)
            {
                throw new IOException("Encrypted container declares an unsupported plaintext length.");
            }

            var length = (long)header.PlaintextLength;
            if (length > encryptedSource.Length)
            {
                throw new IOException(
                    "Encrypted container declares a plaintext length larger than the file.");
            }

            var expectedChunks = length == 0
                ? 0UL
                : (ulong)((length - 1) / ChunkedCryptoOptions.ChunkSize + 1);

            if (header.TotalChunks != expectedChunks)
            {
                throw new IOException("Encrypted container chunk count is invalid.");
            }

            if (header.TotalChunks > (ulong)int.MaxValue)
            {
                throw new IOException("Encrypted container has too many chunks.");
            }

            _totalChunks = (int)header.TotalChunks;

            if (_totalChunks > (int.MaxValue - ChunkedCryptoOptions.ManifestBodyPrefixSize)
                / ChunkedCryptoOptions.ManifestEntrySize)
            {
                throw new IOException("Encrypted container manifest is too large.");
            }

            _length = length;
            _header = header.RawBytes;
            _noncePrefix = header.NoncePrefix;
            _chunkOffsets = new long[_totalChunks];
            _chunkCipherLengths = new int[_totalChunks];
            _chunkHashes = new byte[_totalChunks * ChunkedCryptoOptions.ManifestHashSize];

            var encryptedEnd = ChunkedCryptoOptions.HeaderSize
                + length
                + ((long)_totalChunks * ChunkedCryptoOptions.TagSize);

            _aes = new AesGcm(_dek, ChunkedCryptoOptions.TagSize);
            ReadManifest(encryptedSource, encryptedEnd);
        }
        catch
        {
            _aes?.Dispose();
            _aes = null;
            CryptographicOperations.ZeroMemory(_dek);
            throw;
        }

        // At least the current chunk is kept; read-ahead adds at most one more
        // decrypted chunk so the cache stays below readAheadBytes + one chunk.
        var cacheSlots = readAheadBytes <= 0
            ? 1
            : (int)Math.Clamp(
                (long)readAheadBytes / ChunkedCryptoOptions.ChunkSize,
                1,
                2);

        _slots = new ChunkSlot[cacheSlots];
        for (var index = 0; index < _slots.Length; index++)
        {
            _slots[index] = new ChunkSlot();
        }
    }

    public bool IsLocked => _locked;

    public event EventHandler? Locked;

    /// <summary>
    /// Permanently revokes access: clears cached plaintext, disposes the cipher
    /// and zeroes the internal DEK copy. Subsequent Read/Seek/Length/Position
    /// calls throw <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Lock()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(DecryptedReadStream));
        }

        if (_locked)
        {
            return;
        }

        _locked = true;
        _aes?.Dispose();
        _aes = null;
        ClearCache();
        CryptographicOperations.ZeroMemory(_dek);
        Locked?.Invoke(this, EventArgs.Empty);
    }

    public override bool CanRead => !_disposed && !_locked;

    public override bool CanSeek => !_disposed && !_locked;

    public override bool CanWrite => false;

    public override long Length
    {
        get
        {
            ThrowIfLockedOrDisposed();
            return _length;
        }
    }

    public override long Position
    {
        get
        {
            ThrowIfLockedOrDisposed();
            return _position;
        }
        set => Seek(value, SeekOrigin.Begin);
    }

    internal long AllocatedCacheBytes
    {
        get
        {
            long total = 0;
            foreach (var slot in _slots)
            {
                if (slot.Buffer is not null)
                {
                    total += slot.Buffer.Length;
                }
            }

            return total;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ThrowIfLockedOrDisposed();
        ArgumentNullException.ThrowIfNull(buffer);

        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }

        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (buffer.Length - offset < count)
        {
            throw new ArgumentException(
                "Offset and count exceed the buffer length.", nameof(count));
        }

        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        ThrowIfLockedOrDisposed();

        if (buffer.IsEmpty)
        {
            return 0;
        }

        var remaining = _length - _position;
        if (remaining <= 0)
        {
            return 0;
        }

        var total = (int)Math.Min(buffer.Length, remaining);
        var written = 0;

        while (written < total)
        {
            var chunkIndex = _position / ChunkedCryptoOptions.ChunkSize;
            var offsetInChunk = (int)(_position - (chunkIndex * ChunkedCryptoOptions.ChunkSize));
            var slot = GetChunk(chunkIndex);

            if (slot.Buffer is null)
            {
                throw new IOException("Encrypted container chunk layout is inconsistent.");
            }

            var available = slot.Length - offsetInChunk;
            if (available <= 0)
            {
                throw new IOException("Encrypted container chunk layout is inconsistent.");
            }

            var toCopy = Math.Min(available, total - written);
            slot.Buffer.AsSpan(offsetInChunk, toCopy).CopyTo(buffer[written..]);

            written += toCopy;
            _position += toCopy;
        }

        return written;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ThrowIfLockedOrDisposed();

        long target;
        try
        {
            target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(_position + offset),
                SeekOrigin.End => checked(_length + offset),
                _ => throw new ArgumentException("Invalid seek origin.", nameof(origin)),
            };
        }
        catch (OverflowException ex)
        {
            throw new IOException("Seek position is outside the supported range.", ex);
        }

        if (target < 0)
        {
            throw new IOException("Cannot seek before the beginning of the container.");
        }

        if (target > _length)
        {
            throw new IOException("Cannot seek beyond the end of the container.");
        }

        _position = target;
        return target;
    }

    public override void Flush()
    {
        ThrowIfLockedOrDisposed();
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (disposing)
        {
            _aes?.Dispose();
            _aes = null;
            ClearCache();
            CryptographicOperations.ZeroMemory(_dek);
            _source.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ReadManifest(Stream source, long manifestOffset)
    {
        var minimumLength = manifestOffset
            + ChunkedCryptoOptions.NonceSize
            + 4
            + ChunkedCryptoOptions.TagSize;

        if (source.Length < minimumLength)
        {
            throw new IOException("Encrypted container is truncated before the manifest.");
        }

        source.Position = manifestOffset;

        Span<byte> nonce = stackalloc byte[ChunkedCryptoOptions.NonceSize];
        ReadExactly(source, nonce, "Encrypted container manifest header is truncated.");

        Span<byte> bodyLengthBytes = stackalloc byte[4];
        ReadExactly(source, bodyLengthBytes, "Encrypted container manifest header is truncated.");
        var bodyLength = BinaryPrimitives.ReadUInt32BigEndian(bodyLengthBytes);

        var expectedBodyLength = (long)ChunkedCryptoOptions.ManifestBodyPrefixSize
            + ((long)_totalChunks * ChunkedCryptoOptions.ManifestEntrySize);

        if (bodyLength != expectedBodyLength)
        {
            throw new IOException("Encrypted container manifest length is invalid.");
        }

        var expectedFileLength = manifestOffset
            + ChunkedCryptoOptions.NonceSize
            + 4
            + (long)bodyLength
            + ChunkedCryptoOptions.TagSize;

        if (source.Length != expectedFileLength)
        {
            throw new IOException(
                "Encrypted container length is invalid (truncated or has trailing data).");
        }

        Span<byte> expectedNonce = stackalloc byte[ChunkedCryptoOptions.NonceSize];
        BuildNonce((ulong)_totalChunks, expectedNonce);
        if (!nonce.SequenceEqual(expectedNonce))
        {
            throw new IOException("Encrypted container manifest nonce is invalid.");
        }

        var bodyLengthInt = (int)bodyLength;
        var ciphertextAndTag = new byte[bodyLengthInt + ChunkedCryptoOptions.TagSize];
        ReadExactly(source, ciphertextAndTag, "Encrypted container manifest is truncated.");

        var manifest = new byte[bodyLengthInt];
        var aad = new byte[ChunkedCryptoOptions.HeaderSize + 8];
        _header.AsSpan().CopyTo(aad);
        aad.AsSpan(ChunkedCryptoOptions.HeaderSize, 8).Fill(0xFF);

        try
        {
            _aes!.Decrypt(
                nonce,
                ciphertextAndTag.AsSpan(0, bodyLengthInt),
                ciphertextAndTag.AsSpan(bodyLengthInt, ChunkedCryptoOptions.TagSize),
                manifest,
                aad);
        }
        catch (CryptographicException ex)
        {
            throw new IOException(
                "Encrypted container manifest failed authentication; " +
                "the file is damaged or the DEK is wrong.",
                ex);
        }

        var count = BinaryPrimitives.ReadUInt32BigEndian(manifest.AsSpan(0, 4));
        if (count != (uint)_totalChunks)
        {
            throw new IOException("Encrypted container manifest chunk count is invalid.");
        }

        var position = ChunkedCryptoOptions.ManifestBodyPrefixSize;
        long offset = ChunkedCryptoOptions.HeaderSize;

        for (var index = 0; index < _totalChunks; index++)
        {
            var chunkLength = BinaryPrimitives.ReadUInt64BigEndian(manifest.AsSpan(position, 8));
            position += 8;

            var expectedChunkLength =
                (ulong)Math.Min(
                    ChunkedCryptoOptions.ChunkSize,
                    _length - ((long)index * ChunkedCryptoOptions.ChunkSize))
                + ChunkedCryptoOptions.TagSize;

            if (chunkLength != expectedChunkLength)
            {
                throw new IOException($"Encrypted container chunk {index} length is invalid.");
            }

            _chunkCipherLengths[index] = (int)expectedChunkLength;
            _chunkOffsets[index] = offset;
            offset += (long)expectedChunkLength;

            manifest.AsSpan(position, ChunkedCryptoOptions.ManifestHashSize)
                .CopyTo(_chunkHashes.AsSpan(
                    index * ChunkedCryptoOptions.ManifestHashSize,
                    ChunkedCryptoOptions.ManifestHashSize));
            position += ChunkedCryptoOptions.ManifestHashSize;
        }

        if (offset != manifestOffset)
        {
            throw new IOException("Encrypted container chunk layout is invalid.");
        }

        CryptographicOperations.ZeroMemory(manifest);
    }

    private ChunkSlot GetChunk(long index)
    {
        foreach (var slot in _slots)
        {
            if (slot.Index == index)
            {
                slot.LastUse = ++_useCounter;
                return slot;
            }
        }

        var victim = _slots[0];
        foreach (var candidate in _slots)
        {
            if (candidate.LastUse < victim.LastUse)
            {
                victim = candidate;
            }
        }

        if (victim.Buffer is not null && victim.Index >= 0)
        {
            CryptographicOperations.ZeroMemory(victim.Buffer.AsSpan(0, victim.Length));
        }

        victim.Index = -1;
        victim.Length = 0;

        LoadChunk(victim, index);
        return victim;
    }

    private void LoadChunk(ChunkSlot slot, long index)
    {
        if (_aes is null)
        {
            throw new ObjectDisposedException(nameof(DecryptedReadStream));
        }

        var cipherLength = _chunkCipherLengths[index];
        var staging = ArrayPool<byte>.Shared.Rent(cipherLength);
        try
        {
            _source.Position = _chunkOffsets[index];
            ReadExactly(
                _source,
                staging.AsSpan(0, cipherLength),
                "Encrypted container chunk is truncated.");

            Span<byte> computedHash = stackalloc byte[ChunkedCryptoOptions.ManifestHashSize];
            SHA256.HashData(staging.AsSpan(0, cipherLength), computedHash);

            var expectedHash = _chunkHashes.AsSpan(
                (int)index * ChunkedCryptoOptions.ManifestHashSize,
                ChunkedCryptoOptions.ManifestHashSize);

            if (!CryptographicOperations.FixedTimeEquals(computedHash, expectedHash))
            {
                throw new IOException(
                    $"Encrypted container chunk {index} failed its integrity check; " +
                    "the file is damaged or its chunks were reordered.");
            }

            var plaintextLength = cipherLength - ChunkedCryptoOptions.TagSize;
            var buffer = slot.Buffer ??= new byte[ChunkedCryptoOptions.ChunkSize];

            Span<byte> nonce = stackalloc byte[ChunkedCryptoOptions.NonceSize];
            BuildNonce((ulong)index, nonce);

            Span<byte> aad = stackalloc byte[ChunkedCryptoOptions.HeaderSize + 8];
            _header.AsSpan().CopyTo(aad);
            BinaryPrimitives.WriteUInt64BigEndian(aad[ChunkedCryptoOptions.HeaderSize..], (ulong)index);

            try
            {
                _aes.Decrypt(
                    nonce,
                    staging.AsSpan(0, plaintextLength),
                    staging.AsSpan(plaintextLength, ChunkedCryptoOptions.TagSize),
                    buffer.AsSpan(0, plaintextLength),
                    aad);
            }
            catch (CryptographicException ex)
            {
                throw new IOException(
                    $"Encrypted container chunk {index} failed authentication; " +
                    "the file is damaged or the DEK is wrong.",
                    ex);
            }

            slot.Index = index;
            slot.Length = plaintextLength;
            slot.LastUse = ++_useCounter;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(staging);
        }
    }

    private void BuildNonce(ulong counter, Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination[..4], _noncePrefix);
        BinaryPrimitives.WriteUInt64BigEndian(destination[4..], counter);
    }

    private void ClearCache()
    {
        foreach (var slot in _slots)
        {
            if (slot.Buffer is not null)
            {
                CryptographicOperations.ZeroMemory(slot.Buffer);
                slot.Buffer = null;
            }

            slot.Index = -1;
            slot.Length = 0;
            slot.LastUse = 0;
        }
    }

    private void ThrowIfLockedOrDisposed()
    {
        if (_disposed || _locked)
        {
            throw new ObjectDisposedException(nameof(DecryptedReadStream));
        }
    }

    private static void ReadExactly(Stream source, Span<byte> buffer, string message)
    {
        try
        {
            source.ReadExactly(buffer);
        }
        catch (EndOfStreamException ex)
        {
            throw new IOException(message, ex);
        }
    }

    private sealed class ChunkSlot
    {
        public long Index = -1;
        public byte[]? Buffer;
        public int Length;
        public long LastUse;
    }
}
