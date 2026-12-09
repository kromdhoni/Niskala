using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using Niskala.Media.Media;
using Niskala.Media.Streaming;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;

namespace Niskala.UnitTests.Media;

/// <summary>
/// Uji MediaStreamingService dan ThumbnailService: stream terdekripsi,
/// metadata, dan thumbnail tanpa plaintext di disk.
/// </summary>
public sealed class MediaStreamingServiceTests : IDisposable
{
    private readonly string _root;
    private readonly SqliteDbConnectionFactory _dbFactory;
    private readonly VaultDbContext _dbContext;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly SecureBuffer _vmk;
    private readonly VaultKeyManager _keyManager;
    private readonly ObjectStorageService _storage;
    private readonly MediaStreamingService _streaming;

    public MediaStreamingServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        var dbPath = Path.Combine(_root, "database", "vault.db");
        _dbFactory = new SqliteDbConnectionFactory(dbPath);
        _dbContext = new VaultDbContext(_dbFactory);
        _metadataStore = new EncryptedObjectStore(_dbFactory, new AesGcmCryptoService(), CreateVmK());
        _vmk = CreateVmK();
        _keyManager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());

        var objectsRoot = Path.Combine(_root, "objects");
        _storage = new ObjectStorageService(objectsRoot, _metadataStore, _keyManager, _vmk, _dbFactory,
            new AesGcmCryptoService());
        _streaming = new MediaStreamingService(_storage);
    }

    public void Dispose()
    {
        _streaming.Dispose();
        _storage.Dispose();
        _vmk.Dispose();
        _dbContext.Dispose();
        _dbFactory.Dispose();

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static SecureBuffer CreateVmK()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return SecureBuffer.From(bytes);
    }

    private ObjectRecord StoreObject(byte[] content, string name, string contentType)
    {
        using var contentStream = new MemoryStream(content);
        return _storage.StoreObject(
            contentStream,
            "Test",
            name,
            contentType,
            content.Length,
            Guid.Parse("00000000-0000-0000-0000-000000000001"));
    }

    [Fact]
    public void MediaStreamingService_OpenStream_ReturnsDecryptedStream()
    {
        var plaintext = RandomNumberGenerator.GetBytes(5 * 1024 * 1024); // 5 MB
        var record = StoreObject(plaintext, "video.mp4", "video/mp4");

        using var stream = _streaming.OpenStream(record.ObjectId);
        var readBack = new byte[plaintext.Length];
        var totalRead = 0;
        while (totalRead < readBack.Length)
        {
            var n = stream.Read(readBack, totalRead, readBack.Length - totalRead);
            if (n == 0)
            {
                break;
            }
            totalRead += n;
        }

        Assert.Equal(plaintext, readBack);
    }

    [Fact]
    public void MediaStreamingService_GetMetadata_ReturnsMediaItem()
    {
        var plaintext = RandomNumberGenerator.GetBytes(1024);
        var record = StoreObject(plaintext, "foto.jpg", "image/jpeg");

        var metadata = _metadataStore.Get(record.ObjectId);
        Assert.NotNull(metadata);
        Assert.Equal(record.ObjectId, metadata.ObjectId);
        Assert.Equal("foto.jpg", metadata.Name);
        Assert.Equal("image/jpeg", metadata.ContentType);
        Assert.Equal(plaintext.Length, metadata.SizeBytes);
    }

    [Fact]
    public void ThumbnailService_GenerateThumbnail_ReturnsPng()
    {
        // Buat gambar JPEG sederhana di memori.
        using var sourceImage = new Bitmap(200, 100);
        using var graphics = Graphics.FromImage(sourceImage);
        graphics.FillRectangle(Brushes.Blue, 0, 0, 200, 100);

        using var ms = new MemoryStream();
        sourceImage.Save(ms, ImageFormat.Jpeg);
        ms.Position = 0;

        using var thumbnailService = new ThumbnailService(200, 80);
        var thumbnailBytes = thumbnailService.GenerateThumbnail(ms);

        Assert.NotNull(thumbnailBytes);
        Assert.True(thumbnailBytes.Length > 0);

        // Verifikasi bahwa hasilnya adalah PNG (magic bytes).
        Assert.Equal(0x89, thumbnailBytes[0]);
        Assert.Equal((byte)'P', thumbnailBytes[1]);
        Assert.Equal((byte)'N', thumbnailBytes[2]);
        Assert.Equal((byte)'G', thumbnailBytes[3]);
    }

    [Fact]
    public void ThumbnailService_DoesNotWriteDisk()
    {
        var filesBefore = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length;

        using var sourceImage = new Bitmap(100, 100);
        using var ms = new MemoryStream();
        sourceImage.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        using var thumbnailService = new ThumbnailService(50, 80);
        _ = thumbnailService.GenerateThumbnail(ms);

        var filesAfter = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length;
        Assert.Equal(filesBefore, filesAfter);
    }

    [Fact]
    public void MediaStreamingService_OpenStream_Seekable()
    {
        var plaintext = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        var record = StoreObject(plaintext, "seek.bin", "application/octet-stream");

        using var stream = _streaming.OpenStream(record.ObjectId);
        Assert.True(stream.CanSeek);

        // Seek ke tengah dan baca.
        stream.Position = 128;
        var buffer = new byte[64];
        var read = stream.Read(buffer, 0, 64);
        Assert.Equal(64, read);
        Assert.Equal(plaintext.Skip(128).Take(64).ToArray(), buffer);

        // Kembali ke awal.
        stream.Position = 0;
        buffer = new byte[4];
        read = stream.Read(buffer, 0, 4);
        Assert.Equal(4, read);
        Assert.Equal(plaintext.Take(4).ToArray(), buffer);
    }
}
