using LibVLCSharp.Shared;
using Spike.Core;

namespace Spike.LibVlcHost;

/// <summary>
/// Plays a <see cref="DecryptedReadStream"/> through libVLC media callbacks, so
/// decrypted bytes go straight from the crypto stream to the demuxer and never
/// touch a plaintext file.
/// </summary>
/// <remarks>
/// The callback media has no file extension or MRL, therefore the AVI demuxer is
/// selected explicitly with <c>:demux=avi</c> (the spike only feeds AVI/MJPEG in
/// this path). Playback events are raised on libVLC's threads.
/// </remarks>
public sealed class VlcStreamPlayer : IDisposable
{
    private const string PlaybackMediaOption = ":demux=avi";

    private readonly DecryptedReadStream _stream;
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private readonly VlcCallbackBridge _bridge;
    private readonly object _gate = new();
    private readonly EventHandler _streamLockedHandler;

    private Media? _media;
    private bool _disposed;
    private bool _sessionActive;
    private bool _startedRaised;
    private bool _stoppedRaised;

    public VlcStreamPlayer(DecryptedReadStream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _streamLockedHandler = OnStreamLocked;

        VlcNative.EnsureInitialized();

        LibVLC? libVlc = null;
        VlcCallbackBridge? bridge = null;
        MediaPlayer? mediaPlayer = null;

        try
        {
            libVlc = new LibVLC("--no-video-title-show");
            bridge = new VlcCallbackBridge(stream);
            mediaPlayer = new MediaPlayer(libVlc);

            mediaPlayer.Playing += OnPlaying;
            mediaPlayer.Stopped += OnStopped;
            mediaPlayer.EncounteredError += OnEncounteredError;
            mediaPlayer.EndReached += OnEndReached;

            stream.Locked += _streamLockedHandler;
        }
        catch
        {
            stream.Locked -= _streamLockedHandler;
            mediaPlayer?.Dispose();
            bridge?.Dispose();
            libVlc?.Dispose();
            throw;
        }

        _libVlc = libVlc!;
        _bridge = bridge!;
        _mediaPlayer = mediaPlayer!;
    }

    public event Action? PlaybackStarted;

    /// <summary>Raised once per play on stop, end-of-stream, or playback error.</summary>
    public event Action? PlaybackStopped;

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
                var milliseconds = _mediaPlayer.Time;
                return milliseconds > 0
                    ? TimeSpan.FromMilliseconds(milliseconds)
                    : TimeSpan.Zero;
            }
            catch (Exception)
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
            catch (Exception)
            {
                return false;
            }
        }
    }

    public void Play(IntPtr hwnd)
    {
        Media media;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_sessionActive)
            {
                return;
            }

            _media?.Dispose();
            _media = null;

            media = new Media(_libVlc, _bridge, PlaybackMediaOption);
            _media = media;
            _mediaPlayer.Hwnd = hwnd;

            _startedRaised = false;
            _stoppedRaised = false;
            _sessionActive = true;
        }

        bool started;
        try
        {
            started = _mediaPlayer.Play(media);
        }
        catch (Exception exception)
        {
            RaisePlaybackStopped();
            throw new InvalidOperationException("libVLC could not start playback.", exception);
        }

        if (!started)
        {
            RaisePlaybackStopped();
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
        catch (Exception)
        {
            // Pause is best-effort; a concurrent stop may invalidate the player.
        }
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
        catch (Exception)
        {
            // Resume is best-effort; a concurrent stop may invalidate the player.
        }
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
        catch (Exception)
        {
            // Stop is safe when idle and must never throw to the caller.
        }

        RaisePlaybackStopped();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _sessionActive = false;
        }

        _stream.Locked -= _streamLockedHandler;

        _mediaPlayer.Playing -= OnPlaying;
        _mediaPlayer.Stopped -= OnStopped;
        _mediaPlayer.EncounteredError -= OnEncounteredError;
        _mediaPlayer.EndReached -= OnEndReached;

        try
        {
            _mediaPlayer.Stop();
        }
        catch (Exception)
        {
            // Disposal continues even if native playback is already gone.
        }

        _mediaPlayer.Dispose();
        _media?.Dispose();
        _media = null;

        // The bridge only owns its adapter state; the caller's stream is never
        // disposed here.
        _bridge.Dispose();
        _libVlc.Dispose();

        GC.SuppressFinalize(this);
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

        PlaybackStarted?.Invoke();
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

        PlaybackStopped?.Invoke();
    }

    private void OnStreamLocked(object? sender, EventArgs e)
    {
        _bridge.MarkLocked();
        Stop();
    }
}
