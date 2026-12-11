using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using Niskala.Desktop.ViewModels;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;
using Xunit;

namespace Niskala.UnitTests;

/// <summary>
/// Thumbnail gallery: gambar nyata yang tersimpan di vault harus tampil
/// sebagai thumbnail kecil di grid (bukan placeholder), dengan batas
/// ukuran sumber agar dekripsi tidak membengkak di memori.
/// </summary>
public sealed class GalleryThumbnailTests : IDisposable
{
    private readonly string _root;
    private readonly SqliteDbConnectionFactory _dbFactory;
    private readonly VaultDbContext _dbContext;
    private readonly EncryptedObjectStore _metadataStore;
    private readonly SecureBuffer _vmk;
    private readonly ObjectStorageService _storage;

    public GalleryThumbnailTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-thumbtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        var dbPath = Path.Combine(_root, "database", "vault.db");
        _dbFactory = new SqliteDbConnectionFactory(dbPath);
        _dbContext = new VaultDbContext(_dbFactory);
        _metadataStore = new EncryptedObjectStore(_dbFactory, new AesGcmCryptoService(), CreateVmk());
        _vmk = CreateVmk();
        var crypto = new AesGcmCryptoService();
        var keyManager = new VaultKeyManager(new Argon2KeyDerivation(), crypto);
        _storage = new ObjectStorageService(
            Path.Combine(_root, "objects"), _metadataStore, keyManager, _vmk, _dbFactory, crypto);
    }

    public void Dispose()
    {
        _storage.Dispose();
        _vmk.Dispose();
        _dbContext.Dispose();
        _dbFactory.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static SecureBuffer CreateVmk() =>
        SecureBuffer.From(RandomNumberGenerator.GetBytes(32));

    private static byte[] MakePngBytes(int width = 800, int height = 600)
    {
        using var bmp = new Bitmap(width, height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.SteelBlue);
            using var brush = new SolidBrush(Color.Orange);
            g.FillEllipse(brush, 100, 100, 300, 200);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    [Fact]
    public void LoadItems_PopulatesThumbnail_ForStoredImage()
    {
        var png = MakePngBytes();
        using var source = new MemoryStream(png);
        _storage.StoreObject(source, "Foto", "uji.png", "image/png", png.Length, Guid.NewGuid());

        var viewModel = new GalleryViewModel(_storage);
        viewModel.LoadItems();

        var item = Assert.Single(viewModel.Items);
        Assert.NotNull(item.ThumbnailBytes);

        var decoded = new BitmapImage();
        decoded.BeginInit();
        decoded.StreamSource = new MemoryStream(item.ThumbnailBytes!);
        decoded.EndInit();
        Assert.True(decoded.PixelWidth <= 320, $"lebar thumbnail {decoded.PixelWidth} melebihi 320px");
    }

    [Fact]
    public void CreateThumbnailBytes_ReturnsNull_ForOversizedDeclaredSize()
    {
        var png = MakePngBytes(64, 64);
        using var source = new MemoryStream(png);

        var result = GalleryViewModel.CreateThumbnailBytes(source, declaredSizeBytes: 64L * 1024 * 1024);

        Assert.Null(result);
    }

    [Fact]
    public void CreateThumbnailBytes_ReturnsNull_ForInvalidImageData()
    {
        using var source = new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        var result = GalleryViewModel.CreateThumbnailBytes(source, declaredSizeBytes: 8);

        Assert.Null(result);
    }
}
