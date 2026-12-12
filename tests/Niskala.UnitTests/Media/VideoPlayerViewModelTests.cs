using System;
using Niskala.Desktop.ViewModels;
using Niskala.Media.Streaming;

namespace Niskala.UnitTests.Media;

/// <summary>
/// Uji copy pemulihan saat runtime LibVLC belum siap: pengguna melihat
/// langkah perbaikan, bukan exception mentah.
/// </summary>
public sealed class VideoPlayerViewModelTests
{
    [Fact]
    public void Play_WhenRuntimeUnavailable_ShowsRecoveryMessageAndDoesNotPlay()
    {
        var viewModel = new VideoPlayerViewModel(
            _ => throw new LibVlcRuntimeException("runtime tidak tersedia"));

        viewModel.Play("obj-1", IntPtr.Zero);

        Assert.Equal(
            "Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi.",
            viewModel.StatusMessage);
        Assert.False(viewModel.IsPlaying);
    }
}
