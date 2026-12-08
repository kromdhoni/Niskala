using LibVLCSharp.Shared;
using Spike.Core;
using Spike.LibVlcHost;
using Spike.MediaFoundation;

namespace SpikeRunner;

/// <summary>Framework A: wraps the LibVLC callbacks player.</summary>
public sealed class VlcHostAdapter : IMediaPlayerHost
{
    private readonly VlcStreamPlayer _player;

    public VlcHostAdapter(DecryptedReadStream stream)
    {
        _player = new VlcStreamPlayer(stream);
        _player.PlaybackStarted += () => PlaybackStarted?.Invoke();
        _player.PlaybackStopped += () => PlaybackStopped?.Invoke();
    }

    public event Action? PlaybackStarted;
    public event Action? PlaybackStopped;

    public TimeSpan Position => _player.Position;
    public bool IsPlaying => _player.IsPlaying;

    public void Play(IntPtr hwnd) => _player.Play(hwnd);
    public void Pause() => _player.Pause();
    public void Resume() => _player.Resume();
    public void Stop() => _player.Stop();

    public void Dispose() => _player.Dispose();
}

/// <summary>Framework B: wraps the Media Foundation (MFPlay) player.</summary>
public sealed class MfHostAdapter : IMediaPlayerHost
{
    private readonly MfStreamPlayer _player;

    public MfHostAdapter(DecryptedReadStream stream)
    {
        _player = new MfStreamPlayer(stream);
        _player.PlaybackStarted += () => PlaybackStarted?.Invoke();
        _player.PlaybackStopped += () => PlaybackStopped?.Invoke();
    }

    public event Action? PlaybackStarted;
    public event Action? PlaybackStopped;

    public TimeSpan Position => _player.Position;
    public bool IsPlaying => _player.IsPlaying;

    public void Play(IntPtr hwnd) => _player.Play(hwnd);
    public void Pause() => _player.Pause();
    public void Resume() => _player.Resume();
    public void Stop() => _player.Stop();

    public void Dispose() => _player.Dispose();
}

/// <summary>Creates the host adapter for a framework identifier.</summary>
public static class MediaPlayerHostFactory
{
    public static IMediaPlayerHost Create(string framework, DecryptedReadStream stream) => framework switch
    {
        Frameworks.LibVlc => new VlcHostAdapter(stream),
        Frameworks.MediaFoundation => new MfHostAdapter(stream),
        _ => throw new ArgumentException("Unknown framework '" + framework + "'.", nameof(framework)),
    };
}
