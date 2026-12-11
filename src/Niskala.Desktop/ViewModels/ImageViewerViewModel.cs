using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Media.Streaming;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel penampil gambar: membuka gambar terenkripsi dari objek dan
/// menampilkannya sebagai BitmapImage (decrypted ke buffer memori, tidak ada
/// file plaintext di disk).
/// </summary>
public sealed partial class ImageViewerViewModel : ObservableObject
{
    private readonly MediaStreamingService _streaming;

    public ImageViewerViewModel(MediaStreamingService streaming)
    {
        _streaming = streaming ?? throw new ArgumentNullException(nameof(streaming));
    }

    [ObservableProperty]
    private BitmapImage? _image;

    [ObservableProperty]
    private string? _objectId;

    [ObservableProperty]
    private string? _statusMessage;

    [RelayCommand]
    private async Task OpenAsync(string objectId)
    {
        ObjectId = objectId;
        StatusMessage = null;
        Image = null;

        try
        {
            using var stream = _streaming.OpenStream(objectId);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();

            Image = bitmap;
            StatusMessage = "Gambar dimuat.";
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal memuat gambar. File mungkin rusak atau bukan gambar yang valid.";
        }
    }
}
