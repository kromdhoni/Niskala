using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Desktop.Logging;
using Niskala.Media.Streaming;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel pemutar video via LibVLC over stream terdekripsi. Pemain dibuat
/// di thread latar (ekstraksi runtime + inisialisasi native) agar UI tidak
/// membeku, lalu <c>Play(hwnd)</c> dijalankan di thread pemanggil.
/// </summary>
public sealed partial class VideoPlayerViewModel : ObservableObject, IDisposable
{
    private const string PreparingMessage = "Menyiapkan pemutar video…";
    private const string PlayingMessage = "Memutar...";
    private const string PausedMessage = "Dijeda.";
    private const string RuntimeUnavailableMessage =
        "Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi.";
    private const string FormatFailedMessage =
        "Video tidak dapat diputar. Format mungkin tidak didukung atau berkas rusak.";

    private readonly Func<string, IVlcMediaPlayer> _playerFactory;

    private IVlcMediaPlayer? _player;
    private int _generation;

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
    private bool _isPaused;

    [ObservableProperty]
    private TimeSpan _position;

    public string PauseLabel => IsPaused ? "Lanjut" : "Jeda";

    public string PositionText
    {
        get
        {
            var total = Position < TimeSpan.Zero ? TimeSpan.Zero : Position;
            return total.TotalHours >= 1
                ? $"{(int)total.TotalHours}:{total.Minutes:00}:{total.Seconds:00}"
                : $"{total.Minutes}:{total.Seconds:00}";
        }
    }

    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PauseLabel));

    partial void OnPositionChanged(TimeSpan value) => OnPropertyChanged(nameof(PositionText));

    public async Task PlayAsync(string objectId, IntPtr hwnd)
    {
        ObjectId = objectId;
        StatusMessage = PreparingMessage;
        IsPlaying = false;
        IsPaused = false;
        Position = TimeSpan.Zero;

        var generation = Interlocked.Increment(ref _generation);
        ReleaseCurrentPlayer();

        try
        {
            // Ekstraksi arsip + inisialisasi native boleh memakan waktu pada
            // pemutaran pertama; jangan jalankan di UI thread.
            var player = await Task.Run(() => _playerFactory(objectId)).ConfigureAwait(true);

            if (generation != Volatile.Read(ref _generation))
            {
                // Jendela sudah ditutup / pemutaran lain dimulai saat persiapan.
                player.Dispose();
                return;
            }

            _player = player;
            player.PlaybackStarted += OnPlaybackStarted;
            player.PlaybackStopped += OnPlaybackStopped;

            player.Play(hwnd);
            IsPlaying = true;
            StatusMessage = PlayingMessage;
        }
        catch (LibVlcRuntimeException error)
        {
            SafeLog.LogFailure("Menyiapkan pemutar video", error);
            Fail(RuntimeUnavailableMessage);
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Memutar video", error);
            Fail(FormatFailedMessage);
        }
    }

    [RelayCommand]
    public void TogglePause()
    {
        if (_player is null)
        {
            return;
        }

        if (IsPaused)
        {
            _player.Resume();
            IsPaused = false;
            StatusMessage = PlayingMessage;
        }
        else
        {
            _player.Pause();
            IsPaused = true;
            StatusMessage = PausedMessage;
        }
    }

    public void RefreshPosition()
    {
        if (_player is null)
        {
            return;
        }

        var position = _player.Position;
        Position = position < TimeSpan.Zero ? TimeSpan.Zero : position;
    }

    /// <summary>
    /// Hentikan dan buang pemutar. Dipanggil saat jendela ditutup, vault
    /// dikunci, atau pemutaran baru dimulai.
    /// </summary>
    [RelayCommand]
    public void StopAndRelease()
    {
        Interlocked.Increment(ref _generation);
        ReleaseCurrentPlayer();
        IsPlaying = false;
        IsPaused = false;
        Position = TimeSpan.Zero;
        StatusMessage = null;
    }

    public void Dispose() => StopAndRelease();

    private void Fail(string message)
    {
        ReleaseCurrentPlayer();
        IsPlaying = false;
        IsPaused = false;
        StatusMessage = message;
    }

    private void ReleaseCurrentPlayer()
    {
        var player = _player;
        _player = null;
        if (player is null)
        {
            return;
        }

        player.PlaybackStarted -= OnPlaybackStarted;
        player.PlaybackStopped -= OnPlaybackStopped;

        try
        {
            player.Stop();
        }
        catch
        {
            // Best-effort: pemutar sedang dibuang.
        }

        player.Dispose();
    }

    private void OnPlaybackStarted(object? sender, EventArgs e)
    {
        IsPlaying = true;
        IsPaused = false;
        StatusMessage = PlayingMessage;
    }

    private void OnPlaybackStopped(object? sender, EventArgs e)
    {
        IsPlaying = false;
        IsPaused = false;
        StatusMessage = "Pemutaran selesai.";
    }
}
