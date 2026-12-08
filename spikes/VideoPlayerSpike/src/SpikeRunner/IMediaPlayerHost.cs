namespace SpikeRunner;

/// <summary>
/// Framework-agnostic player surface used by the scenario matrix. Adapters wrap
/// the LibVLC and Media Foundation hosts so scenarios are framework-agnostic.
/// </summary>
public interface IMediaPlayerHost : IDisposable
{
    event Action? PlaybackStarted;
    event Action? PlaybackStopped;

    TimeSpan Position { get; }
    bool IsPlaying { get; }

    void Play(IntPtr hwnd);
    void Pause();
    void Resume();
    void Stop();
}

/// <summary>Framework identifiers used across the matrix and artifacts.</summary>
public static class Frameworks
{
    public const string LibVlc = "A";
    public const string MediaFoundation = "B";

    public static IReadOnlyList<string> ParseList(string csv) => csv
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(f => f.ToUpperInvariant())
        .Distinct()
        .ToList();
}
