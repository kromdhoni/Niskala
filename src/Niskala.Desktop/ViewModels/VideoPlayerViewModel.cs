using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Desktop.Logging;
using Niskala.Media.Streaming;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel pemutar video via LibVLC over stream terdekripsi. Pemain dibuat
/// per-putar (setiap objek memiliki stream sendiri).
/// </summary>
public sealed partial class VideoPlayerViewModel : ObservableObject, IDisposable
{
    private readonly Func<string, IVlcMediaPlayer> _playerFactory;
    private IVlcMediaPlayer? _player;

    public VideoPlayerViewModel(Func<string, IVlcMediaPlayer> playerFactory)
    {
        _playerFactory = playerFactory ?? throw new ArgumentNullException(nameof(playerFactory));
    }

    [ObservableProperty]
    private string? _objectId;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private TimeSpan _position;

    public void Play(string objectId, IntPtr hwnd)
    {
        ObjectId = objectId;
        StatusMessage = null;

        try
        {
            // Buat pemutar baru per objek (stream baru dari objek terenkripsi).
            _player?.Dispose();
            _player = _playerFactory(objectId);

            _player.PlaybackStarted += OnPlaybackStarted;
            _player.PlaybackStopped += OnPlaybackStopped;

            _player.Play(hwnd);
            IsPlaying = true;
        }
        catch (LibVlcRuntimeException error)
        {
            SafeLog.LogFailure("Menyiapkan pemutar video", error);
            _player?.Dispose();
            _player = null;
            IsPlaying = false;
            StatusMessage = "Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi.";
        }
    }

    public void Pause() => _player?.Pause();
    public void Resume() => _player?.Resume();
    public void Stop() => _player?.Stop();
    public void Lock() => _player?.Lock();

    private void OnPlaybackStarted(object? sender, EventArgs e)
    {
        IsPlaying = true;
        StatusMessage = "Memutar...";
    }

    private void OnPlaybackStopped(object? sender, EventArgs e)
    {
        IsPlaying = false;
        StatusMessage = "Pemutaran selesai.";
    }

    public void Dispose()
    {
        _player?.Dispose();
    }
}
