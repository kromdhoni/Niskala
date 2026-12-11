using Niskala.Storage.ObjectStorage;

namespace Niskala.Media.Streaming;

/// <summary>
/// Layanan streaming media: membuka stream terdekripsi dari objek
/// tersimpan (Phase 2 ObjectStorageService) tanpa menulis plaintext
/// ke disk (PRD §6.4, §7.2).
/// </summary>
public sealed class MediaStreamingService : IDisposable
{
    private readonly ObjectStorageService? _storage;
    private bool _disposed;

    public MediaStreamingService(ObjectStorageService? storage)
    {
        _storage = storage;
    }

    /// <summary>
    /// Buka stream terdekripsi untuk objek. Pemanggil bertanggung jawab
    /// membuang stream setelah selesai.
    /// </summary>
    public Stream OpenStream(string objectId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_storage is null)
        {
            throw new InvalidOperationException("Vault belum siap.");
        }

        return _storage.OpenObject(objectId);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }
}
