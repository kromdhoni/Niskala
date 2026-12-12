using System;
using LibVLCSharp.Shared;
using Niskala.Security.ChunkedStorage;

namespace Niskala.Media.Streaming;

/// <summary>
/// Antarmuka pemutar video via LibVLC, agar ViewModel dapat diuji tanpa native.
/// </summary>
public interface IVlcMediaPlayer
{
    event EventHandler? PlaybackStarted;
    event EventHandler? PlaybackStopped;
    TimeSpan Position { get; }
    bool IsPlaying { get; }
    bool IsLocked { get; }
    void Play(IntPtr hwnd);
    void Pause();
    void Resume();
    void Stop();
    void Lock();
    void Dispose();
}

/// <summary>
/// Pemutar video via LibVLC over <see cref="DecryptedObjectStream"/> (Jalur A,
/// disetujui spike Task 5). Tidak ada file plaintext yang dibuat di disk.
/// </summary>
public sealed class VlcMediaPlayer : IVlcMediaPlayer, IDisposable
{
    private const string VideoTitleOption = "--no-video-title-show";
    private const string NoMetadataNetworkOption = "--no-metadata-network-access";
    private const string NoSubtitleAutodetectOption = "--no-sub-autodetect-file";

    private static readonly object SharedGate = new();
    private static LibVLC? _sharedLibVlc;

    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private readonly LibVlcStreamAdapter _adapter;
    private readonly object _gate = new();

    private LibVLCSharp.Shared.Media? _media;
    private bool _disposed;
    private bool _sessionActive;
    private bool _startedRaised;
    private bool _stoppedRaised;

    public VlcMediaPlayer(DecryptedObjectStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // Runtime native disiapkan dari libvlc.zip (sekali per proses) sebelum
        // LibVLCSharp membuat instance. Instance LibVLC dipakai bersama semua
        // pemutar agar inisialisasi plugin tidak diulang tiap video.
        _libVlc = GetSharedLibVlc();
        _adapter = new LibVlcStreamAdapter(stream);
        _mediaPlayer = new MediaPlayer(_libVlc);

        _mediaPlayer.Playing += OnPlaying;
        _mediaPlayer.Stopped += OnStopped;
        _mediaPlayer.EncounteredError += OnEncounteredError;
        _mediaPlayer.EndReached += OnEndReached;
    }

    /// <summary>
    /// Lepas instance LibVLC bersama. Dipanggil saat aplikasi berakhir; pemutar
    /// baru boleh dibuat lagi setelahnya (runtime tetap di disk).
    /// </summary>
    public static void Shutdown()
    {
        lock (SharedGate)
        {
            _sharedLibVlc?.Dispose();
            _sharedLibVlc = null;
        }
    }

    private static LibVLC GetSharedLibVlc()
    {
        lock (SharedGate)
        {
            if (_sharedLibVlc is not null)
            {
                return _sharedLibVlc;
            }

            LibVlcRuntime.EnsureInitialized();

            // Metadata/cover art tidak boleh menghubungi internet, dan VLC
            // tidak boleh membuka file subtitle di disk berdasarkan isi media.
            _sharedLibVlc = new LibVLC(
                VideoTitleOption,
                NoMetadataNetworkOption,
                NoSubtitleAutodetectOption);
            return _sharedLibVlc;
        }
    }

    public event EventHandler? PlaybackStarted;
    public event EventHandler? PlaybackStopped;

    public TimeSpan Position
    {
        get
        {
            if (_disposed)
            {
                return TimeSpan.Zero;
            }
            try
            {
                var ms = _mediaPlayer.Time;
                return ms > 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }
    }

    public bool IsPlaying
    {
        get
        {
            if (_disposed)
            {
                return false;
            }
            try
            {
                return _mediaPlayer.IsPlaying;
            }
            catch
            {
                return false;
            }
        }
    }

    public void Play(IntPtr hwnd)
    {
        LibVLCSharp.Shared.Media media;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessionActive)
            {
                return;
            }

            _media?.Dispose();
            _media = null;

            _media = new LibVLCSharp.Shared.Media(_libVlc, _adapter);
            _mediaPlayer.Hwnd = hwnd;

            _startedRaised = false;
            _stoppedRaised = false;
            _sessionActive = true;
            media = _media;
        }

        try
        {
            var started = _mediaPlayer.Play(media);
            if (!started)
            {
                RaisePlaybackStopped();
            }
        }
        catch
        {
            RaisePlaybackStopped();
            throw;
        }
    }

    public void Pause()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            if (_mediaPlayer.IsPlaying)
            {
                _mediaPlayer.SetPause(true);
            }
        }
        catch { /* best-effort */ }
    }

    public void Resume()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            _mediaPlayer.SetPause(false);
        }
        catch { /* best-effort */ }
    }

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            _mediaPlayer.Stop();
        }
        catch { /* best-effort */ }
        RaisePlaybackStopped();
    }

    /// <summary>
    /// Kunci stream secara permanen. Setelah ini, pemutaran berhenti.
    /// </summary>
    public void Lock()
    {
        _adapter.MarkLocked();
        Stop();
    }

    public bool IsLocked => _adapter.IsLocked;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        try { _mediaPlayer.Stop(); } catch { }
        _mediaPlayer.Playing -= OnPlaying;
        _mediaPlayer.Stopped -= OnStopped;
        _mediaPlayer.EncounteredError -= OnEncounteredError;
        _mediaPlayer.EndReached -= OnEndReached;

        _mediaPlayer.Dispose();
        _media?.Dispose();
        _adapter.Dispose();
    }

    private void OnPlaying(object? sender, EventArgs e) => RaisePlaybackStarted();
    private void OnStopped(object? sender, EventArgs e) => RaisePlaybackStopped();
    private void OnEncounteredError(object? sender, EventArgs e) => RaisePlaybackStopped();
    private void OnEndReached(object? sender, EventArgs e) => RaisePlaybackStopped();

    private void RaisePlaybackStarted()
    {
        lock (_gate)
        {
            if (_disposed || !_sessionActive || _startedRaised)
            {
                return;
            }
            _startedRaised = true;
        }
        PlaybackStarted?.Invoke(this, EventArgs.Empty);
    }

    private void RaisePlaybackStopped()
    {
        lock (_gate)
        {
            if (_disposed || !_sessionActive || _stoppedRaised)
            {
                return;
            }
            _stoppedRaised = true;
            _sessionActive = false;
        }
        PlaybackStopped?.Invoke(this, EventArgs.Empty);
    }
}
