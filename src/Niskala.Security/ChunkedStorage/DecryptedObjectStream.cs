using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Niskala.Security.ChunkedStorage;

/// <summary>
/// Stream terdekripsi yang dapat di-search atas objek chunked terenkripsi.
/// Hanya mendekripsi chunk yang dibaca (read-ahead terbatas, LRU 2 chunk),
/// tidak memuat seluruh objek ke RAM. Memvalidasi manifest dan autentikasi
/// GCM setiap chunk saat dibaca.
/// </summary>
public sealed class DecryptedObjectStream : Stream
{
    private const int MaxCacheChunks = 2;

    private readonly Stream _encryptedSource;
    private readonly byte[] _dek;
    private readonly Guid _objectId;
    private byte[] _header = Array.Empty<byte>();
    private uint _noncePrefix;
    private ulong _totalChunks;
    private long _plaintextLength;
    private readonly ulong[] _chunkCipherLengths;

    private readonly object _gate = new();
    private readonly Dictionary<ulong, byte[]> _chunkCache = new();
    private readonly LinkedList<ulong> _cacheOrder = new();

    private long _position;
    private bool _disposed;
    private bool _locked;

    public DecryptedObjectStream(Stream encryptedSource, byte[] dek, Guid objectId)
    {
        _encryptedSource = encryptedSource ?? throw new ArgumentNullException(nameof(encryptedSource));
        _dek = dek ?? throw new ArgumentNullException(nameof(dek));
        _objectId = objectId;

        if (!_encryptedSource.CanRead || !_encryptedSource.CanSeek)
        {
            throw new ArgumentException("Stream terenkripsi harus dapat dibaca dan di-search.", nameof(encryptedSource));
        }

        if (dek.Length != 32)
        {
            throw new ArgumentException("DEK harus 32 byte.", nameof(dek));
        }

        ReadAndValidateHeader(objectId);
        _chunkCipherLengths = ReadManifestCipherLengths();
    }

    public override bool CanRead => !_locked;
    public override bool CanSeek => !_locked;
    public override bool CanWrite => false;

    public override long Length => _plaintextLength;

    public override long Position
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_locked)
            {
                throw new ObjectDisposedException(nameof(DecryptedObjectStream), "Stream telah dikunci.");
            }

            return _position;
        }
        set => Seek(value, SeekOrigin.Begin);
    }

    public override void Flush() => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_locked)
        {
            throw new ObjectDisposedException(nameof(DecryptedObjectStream), "Stream telah dikunci.");
        }

        if (buffer == null)
        {
            throw new ArgumentNullException(nameof(buffer));
        }

        if (offset < 0 || count < 0 || offset + count > buffer.Length)
        {
            throw new ArgumentOutOfRangeException();
        }

        if (_position >= _plaintextLength)
        {
            return 0;
        }

        var totalRead = 0;
        var remaining = count;

        while (remaining > 0 && _position < _plaintextLength)
        {
            var chunkIndex = (ulong)(_position / ChunkSize);
            var chunkOffset = (int)(_position % ChunkSize);
            var chunkData = GetChunk(chunkIndex);
            var availableInChunk = chunkData.Length - chunkOffset;
            var toRead = (int)Math.Min(remaining, availableInChunk);

            Buffer.BlockCopy(chunkData, chunkOffset, buffer, offset + totalRead, toRead);

            _position += toRead;
            totalRead += toRead;
            remaining -= toRead;
        }

        return totalRead;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_locked)
        {
            throw new ObjectDisposedException(nameof(DecryptedObjectStream), "Stream telah dikunci.");
        }

        long newPosition = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _plaintextLength + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };

        if (newPosition < 0 || newPosition > _plaintextLength)
        {
            throw new IOException("Posisi seek di luar rentang.");
        }

        _position = newPosition;
        return _position;
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>
    /// Kunci stream secara permanen. Setelah ini, semua operasi Read/Seek/
    /// Length/Position melempar ObjectDisposedException.
    /// </summary>
    public void Lock()
    {
        lock (_gate)
        {
            if (_locked)
            {
                return;
            }

            _locked = true;
            _chunkCache.Clear();
            _cacheOrder.Clear();
        }
    }

    public bool IsLocked => _locked;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _locked = true;
            _chunkCache.Clear();
            _cacheOrder.Clear();
        }

        _disposed = true;
        base.Dispose(disposing);
    }

    private const int HeaderSize = 66;
    private const int ChunkSize = 4 * 1024 * 1024;
    private const int NonceSize = 12;
    private const int NoncePrefixSize = 4;
    private const int TagSize = 16;

    private void ReadAndValidateHeader(Guid expectedObjectId)
    {
        _encryptedSource.Position = 0;
        _header = new byte[HeaderSize];
        _encryptedSource.ReadExactly(_header, 0, HeaderSize);

        var magic = Encoding.UTF8.GetBytes("NISKOBJ1");
        if (!_header.AsSpan(0, 8).SequenceEqual(magic))
        {
            throw new InvalidDataException("Magic objek tidak valid.");
        }

        var version = BinaryPrimitives.ReadUInt16BigEndian(_header.AsSpan(8, 2));
        if (version != 1)
        {
            throw new InvalidDataException($"Versi objek tidak didukung: {version}.");
        }

        var chunkSize = BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(10, 4));
        if (chunkSize != ChunkSize)
        {
            throw new InvalidDataException("Ukuran chunk tidak didukung.");
        }

        _noncePrefix = BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(46, 4));
        _totalChunks = BinaryPrimitives.ReadUInt64BigEndian(_header.AsSpan(50, 8));
        _plaintextLength = (long)BinaryPrimitives.ReadUInt64BigEndian(_header.AsSpan(58, 8));

        var objectIdInHeader = new Guid(_header.AsSpan(30, 16));
        if (objectIdInHeader != expectedObjectId)
        {
            throw new InvalidDataException("Object ID di header tidak cocok.");
        }
    }

    private ulong[] ReadManifestCipherLengths()
    {
        var fileLength = _encryptedSource.Length;

        // Di akhir file: [manifestEncrypted][manifestLen(4)][manifestNonce(12)]
        _encryptedSource.Position = fileLength - NonceSize;
        var manifestNonce = new byte[NonceSize];
        _encryptedSource.ReadExactly(manifestNonce, 0, NonceSize);

        var manifestCounter = BinaryPrimitives.ReadUInt64BigEndian(manifestNonce.AsSpan(4));
        if (manifestCounter != _totalChunks)
        {
            throw new InvalidDataException("Counter manifest tidak cocok dengan header.");
        }

        _encryptedSource.Position = fileLength - NonceSize - 4;
        var manifestLenBytes = new byte[4];
        _encryptedSource.ReadExactly(manifestLenBytes, 0, 4);
        var manifestLen = BinaryPrimitives.ReadUInt32BigEndian(manifestLenBytes);

        _encryptedSource.Position = fileLength - NonceSize - 4 - manifestLen;
        var manifestEncrypted = new byte[manifestLen];
        _encryptedSource.ReadExactly(manifestEncrypted, 0, manifestEncrypted.Length);

        var aad = new byte[HeaderSize + 8];
        _header.CopyTo(aad, 0);
        aad.AsSpan(HeaderSize, 8).Fill(0xFF);

        using var crypto = new AesGcm(_dek, TagSize);
        var manifestCiphertext = new byte[manifestEncrypted.Length - TagSize];
        var manifestTag = new byte[TagSize];
        Buffer.BlockCopy(manifestEncrypted, 0, manifestCiphertext, 0, manifestCiphertext.Length);
        Buffer.BlockCopy(manifestEncrypted, manifestCiphertext.Length, manifestTag, 0, TagSize);
        var manifestBody = new byte[manifestCiphertext.Length];
        crypto.Decrypt(manifestNonce, manifestCiphertext, manifestTag, manifestBody, aad);

        var count = BinaryPrimitives.ReadUInt32BigEndian(manifestBody.AsSpan(0, 4));
        if (count != _totalChunks)
        {
            throw new InvalidDataException("Jumlah chunk manifest tidak cocok dengan header.");
        }

        var cipherLengths = new ulong[count];
        var offset = 4;
        for (var i = 0UL; i < count; i++)
        {
            cipherLengths[i] = BinaryPrimitives.ReadUInt64BigEndian(manifestBody.AsSpan((int)offset, 8));
            offset += 8 + 32; // skip hash
        }

        return cipherLengths;
    }

    private byte[] GetChunk(ulong chunkIndex)
    {
        lock (_gate)
        {
            if (_locked)
            {
                throw new ObjectDisposedException(nameof(DecryptedObjectStream), "Stream telah dikunci.");
            }

            if (_chunkCache.TryGetValue(chunkIndex, out var cached))
            {
                _cacheOrder.Remove(chunkIndex);
                _cacheOrder.AddLast(chunkIndex);
                return cached;
            }

            var decrypted = DecryptChunk(chunkIndex);

            if (_chunkCache.Count >= MaxCacheChunks)
            {
                var evict = _cacheOrder.First!.Value;
                _cacheOrder.RemoveFirst();
                _chunkCache.Remove(evict);
            }

            _chunkCache[chunkIndex] = decrypted;
            _cacheOrder.AddLast(chunkIndex);
            return decrypted;
        }
    }

    private byte[] DecryptChunk(ulong chunkIndex)
    {
        // Hitung offset ciphertext chunk di file terenkripsi.
        long fileOffset = HeaderSize;
        for (var i = 0UL; i < chunkIndex; i++)
        {
            fileOffset += (long)_chunkCipherLengths[i];
        }

        _encryptedSource.Position = fileOffset;
        var ciphertextWithTag = new byte[_chunkCipherLengths[chunkIndex]];
        _encryptedSource.ReadExactly(ciphertextWithTag, 0, ciphertextWithTag.Length);

        var nonce = new byte[NonceSize];
        var prefixBytes = GetUInt32BytesBigEndian(_noncePrefix);
        prefixBytes.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), chunkIndex);

        var aad = new byte[HeaderSize + 8];
        _header.CopyTo(aad, 0);
        BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(HeaderSize, 8), chunkIndex);

        using var crypto = new AesGcm(_dek, TagSize);
        var ciphertext = new byte[ciphertextWithTag.Length - TagSize];
        var tagFromFile = new byte[TagSize];
        Buffer.BlockCopy(ciphertextWithTag, 0, ciphertext, 0, ciphertext.Length);
        Buffer.BlockCopy(ciphertextWithTag, ciphertext.Length, tagFromFile, 0, TagSize);
        var plaintext = new byte[ciphertext.Length];
        crypto.Decrypt(nonce, ciphertext, tagFromFile, plaintext, aad);
        return plaintext;
    }

    private static byte[] GetUInt32BytesBigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
