using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Spike.Core;

namespace SpikeRunner;

public sealed class RunResult
{
    public RunResult(
        string framework,
        string scenario,
        DateTime startedUtc,
        DateTime finishedUtc,
        int exitCode,
        List<string> findings,
        List<double> memorySamplesMb,
        List<string> notes)
    {
        Framework = framework;
        Scenario = scenario;
        StartedUtc = startedUtc;
        FinishedUtc = finishedUtc;
        ExitCode = exitCode;
        Findings = findings;
        MemorySamplesMb = memorySamplesMb;
        Notes = notes;
    }

    public string Framework { get; set; }
    public string Scenario { get; set; }
    public DateTime StartedUtc { get; set; }
    public DateTime FinishedUtc { get; set; }
    public int ExitCode { get; set; }
    public List<string> Findings { get; set; }
    public List<double> MemorySamplesMb { get; set; }
    public List<string> Notes { get; set; }
}

/// <summary>
/// Implements scenarios S1..S10 (spec §5) and writes the evidence bundle for
/// each run: result.json, scan.json, run.log, plus snapshot/diff of watched
/// roots and live watcher events.
/// </summary>
public static class ScenarioMatrix
{
    public static readonly IReadOnlyList<string> AllScenarios =
        ["S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "S9", "S10"];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static RunResult Execute(
        string framework,
        string scenario,
        MediaManifest media,
        string artifactsDir,
        string leakTempRoot,
        TextWriter log)
    {
        Directory.CreateDirectory(artifactsDir);
        var startedUtc = DateTime.UtcNow;
        var result = new RunResult(framework, scenario, startedUtc, startedUtc, 0, [], [], []);

        var watchRoot = Path.Combine(artifactsDir, "watch");
        Directory.CreateDirectory(watchRoot);
        var before = DirSnapshotter.Snapshot(watchRoot);

        using (var watcher = new WatcherSession(
                   [new ScanRoot(ScanRootKind.FileSystem, watchRoot)],
                   []))
        {
            try
            {
                RunScenario(framework, scenario, media, artifactsDir, watchRoot, leakTempRoot, result, log);
                result.ExitCode = 0;
            }
            catch (Exception error)
            {
                result.ExitCode = 4;
                result.Notes.Add("exception: " + error.GetType().Name + " " + Sanitize(error.Message, media, watchRoot, leakTempRoot));
                log.WriteLine("[scenario] exception: " + error);
            }

            result.Notes.AddRange(watcher.Events.Take(20));
        }

        result.FinishedUtc = DateTime.UtcNow;
        var after = DirSnapshotter.Snapshot(watchRoot);
        foreach (var finding in DirDiff.Compare(before, after, watchRoot))
        {
            result.Findings.Add("watch-diff: " + finding.Kind + " " + finding.Detail);
        }

        var scan = new LeakScanner(
            ScanRoots.Default(Path.GetDirectoryName(media.Items["small"].PlainPath) ?? mediaDir(media)),
            Convert.FromHexString(media.Items["small"].CanaryHex),
            Path.GetFileName(media.Items["small"].PlainPath),
            [mediaDir(media)]).Scan();
        foreach (var finding in scan.Findings)
        {
            result.Findings.Add("scan: " + finding.Kind + " " + Sanitize(finding.Detail, media, watchRoot, leakTempRoot));
        }

        File.WriteAllText(Path.Combine(artifactsDir, "result.json"), JsonSerializer.Serialize(result, JsonOptions));
        File.WriteAllText(Path.Combine(artifactsDir, "scan.json"), JsonSerializer.Serialize(scan, JsonOptions));
        return result;
    }

    private static string mediaDir(MediaManifest media) => Path.GetDirectoryName(media.Items["small"].PlainPath)!;

    public static string Sanitize(string text, MediaManifest media, string watchRoot, string leakTempRoot)
    {
        // Spike-internal roots are allowed to appear, but redacted to a token;
        // any other %TEMP% path (user paths outside the spike) is reduced too.
        var allowed = new List<string> { watchRoot, leakTempRoot, mediaDir(media), AppContext.BaseDirectory };
        foreach (var path in allowed.Where(p => !string.IsNullOrEmpty(p)))
        {
            text = text.Replace(path, "<spike-root>", StringComparison.OrdinalIgnoreCase);
        }

        return text.Replace(Path.GetTempPath(), "<user-temp>", StringComparison.OrdinalIgnoreCase);
    }

    private static void RunScenario(
        string framework,
        string scenario,
        MediaManifest media,
        string artifactsDir,
        string watchRoot,
        string leakTempRoot,
        RunResult result,
        TextWriter log)
    {
        switch (scenario.ToUpperInvariant())
        {
            case "S1": ColdStart(framework, media, result, log); break;
            case "S2": PlayPauseStop(framework, media, result, log); break;
            case "S3": RandomSeek(media, result, log); break;
            case "S4": LargeFile(framework, media, result, log); break;
            case "S5": LockMidPlayback(framework, media, result, log); break;
            case "S6": TamperedByte(media, result, log); break;
            case "S7": StructuredCorruption(media, watchRoot, result, log); break;
            case "S8": FormatProbe(media, result, log); break;
            case "S9": Throughput(media, result, log); break;
            case "S10": ControlLeak(media, leakTempRoot, result, log); break;
            default: throw new ArgumentException("Unknown scenario " + scenario);
        }
    }

    // ---- S1: cold start ----
    private static void ColdStart(string framework, MediaManifest media, RunResult result, TextWriter log)
    {
        PlayFor(framework, media.Items["small"].ContainerPath, TimeSpan.FromSeconds(3), result, log);
    }

    // ---- S2: play/pause/stop ×3 ----
    private static void PlayPauseStop(string framework, MediaManifest media, RunResult result, TextWriter log)
    {
        using var stream = ChunkedEncryptor.OpenRead(media.Items["small"].ContainerPath, Dek(media, "small"));
        using var host = MediaPlayerHostFactory.Create(framework, stream);
        using var window = new Win32Window(320, 240);

        var stoppedCount = 0;
        host.PlaybackStopped += () => Interlocked.Increment(ref stoppedCount);
        host.Play(window.Handle);

        for (var cycle = 1; cycle <= 3; cycle++)
        {
            Thread.Sleep(900);
            host.Pause();
            Thread.Sleep(400);
            host.Resume();
            result.Notes.Add($"S2 cycle {cycle}: position={host.Position.TotalSeconds:F2}s");
        }

        host.Stop();
        Thread.Sleep(500);
        result.Notes.Add($"S2 stoppedCount={stoppedCount} (expected >= 1)");
    }

    // ---- S3: random seek ×20 across the large container ----
    private static void RandomSeek(MediaManifest media, RunResult result, TextWriter log)
    {
        using var stream = ChunkedEncryptor.OpenRead(media.Items["large"].ContainerPath, Dek(media, "large"));
        var random = new Random(20261208);
        var buffer = new byte[64 * 1024];
        var stopwatch = Stopwatch.StartNew();

        for (var probe = 0; probe < 20; probe++)
        {
            var position = random.NextInt64(0, stream.Length - buffer.Length);
            stream.Position = position;
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            result.Notes.Add($"S3 seek {position} read {read} bytes in {stopwatch.Elapsed.TotalMilliseconds:F0}ms cumulative");
            if (read < buffer.Length)
            {
                result.Findings.Add("S3 short read at " + position);
            }
        }

        stopwatch.Stop();
        result.Notes.Add($"S3 total {stopwatch.Elapsed.TotalMilliseconds:F0}ms for 20 seeks");
    }

    // ---- S4: large file playback + memory sampling ----
    private static void LargeFile(string framework, MediaManifest media, RunResult result, TextWriter log)
    {
        using var stream = ChunkedEncryptor.OpenRead(media.Items["large"].ContainerPath, Dek(media, "large"));
        using var host = MediaPlayerHostFactory.Create(framework, stream);
        using var window = new Win32Window(640, 360);

        var process = Process.GetCurrentProcess();
        var stopped = new ManualResetEventSlim(false);
        host.PlaybackStopped += () => stopped.Set();
        host.Play(window.Handle);

        for (var sample = 0; sample < 20; sample++)
        {
            process.Refresh();
            result.MemorySamplesMb.Add(process.PrivateMemorySize64 / (1024.0 * 1024.0));
            Thread.Sleep(500);
        }

        host.Stop();
        var peak = result.MemorySamplesMb.Count > 0 ? result.MemorySamplesMb.Max() : 0;
        result.Notes.Add($"S4 peak private memory {peak:F1} MB (target buffer < 32 MiB — reported, not hard-fail)");
    }

    // ---- S5: Lock() at second 2, stop must follow within 5 s ----
    private static void LockMidPlayback(string framework, MediaManifest media, RunResult result, TextWriter log)
    {
        var stream = ChunkedEncryptor.OpenRead(media.Items["small"].ContainerPath, Dek(media, "small"));
        using var host = MediaPlayerHostFactory.Create(framework, stream);
        using var window = new Win32Window(320, 240);

        var stoppedAt = -1L;
        var clock = Stopwatch.StartNew();
        var stopped = new ManualResetEventSlim(false);
        host.PlaybackStopped += () => { stoppedAt = clock.ElapsedMilliseconds; stopped.Set(); };

        host.Play(window.Handle);
        Thread.Sleep(2000);

        var lockStopwatch = Stopwatch.StartNew();
        stream.Lock();
        var didStop = stopped.Wait(TimeSpan.FromSeconds(5));
        lockStopwatch.Stop();

        result.Notes.Add($"S5 PlaybackStopped={didStop} at {stoppedAt} ms; Lock() returned in {lockStopwatch.ElapsedMilliseconds} ms");
        if (!didStop || lockStopwatch.Elapsed > TimeSpan.FromSeconds(5))
        {
            result.Findings.Add("S5 playback did not stop within 5 s of Lock()");
        }

        host.Dispose();
        stream.Dispose();
    }

    // ---- S6: one flipped ciphertext byte ----
    private static void TamperedByte(MediaManifest media, RunResult result, TextWriter log)
    {
        var tampered = Path.Combine(Path.GetTempPath(), "niskala-spike-s6.bin");
        try
        {
            FlipOneByte(media.Items["small"].ContainerPath, tampered);
            try
            {
                using var stream = ChunkedEncryptor.OpenRead(tampered, Dek(media, "small"));
                var buffer = new byte[1024];
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                }

                result.Findings.Add("S6 tampered container streamed without authentication failure");
            }
            catch (IOException error)
            {
                result.Notes.Add("S6 IOException handled, process alive: " + error.GetType().Name);
            }
        }
        finally
        {
            TryDelete(tampered);
        }
    }

    // ---- S7: 10 structured corruptions, new DEK per variant ----
    private static void StructuredCorruption(MediaManifest media, string watchRoot, RunResult result, TextWriter log)
    {
        var plainBytes = File.ReadAllBytes(media.Items["small"].PlainPath);
        var survived = 0;

        for (var variant = 0; variant < 10; variant++)
        {
            var corrupt = (byte[])plainBytes.Clone();
            var label = Corrupt(ref corrupt, variant);
            var corruptPath = Path.Combine(watchRoot, "s7-" + variant + ".avi");
            File.WriteAllBytes(corruptPath, corrupt);

            var (identity, dek) = ChunkedEncryptor.CreateIdentity();
            var containerPath = Path.Combine(watchRoot, "s7-" + variant + ".container");
            using (var plaintext = new MemoryStream(corrupt))
            using (var destination = new FileStream(containerPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ChunkedEncryptor.Encrypt(plaintext, destination, dek, identity);
            }

            try
            {
                using var stream = ChunkedEncryptor.OpenRead(containerPath, dek);
                var buffer = new byte[64 * 1024];
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                }

                survived++;
                result.Notes.Add($"S7 variant {variant} ({label}): no crash observed (streamed/EOF)");
            }
            catch (IOException error)
            {
                survived++;
                result.Notes.Add($"S7 variant {variant} ({label}): IOException handled, process alive ({error.GetType().Name})");
            }
            finally
            {
                TryDelete(containerPath);
                TryDelete(corruptPath);
            }
        }

        // Report language is deliberately non-claiming (spec §5/§9).
        result.Notes.Add($"S7: no crash observed under {survived}/10 structured corruptions — not proof of robustness");
    }

    private static string Corrupt(ref byte[] data, int variant)
    {
        switch (variant)
        {
            case 0: data[8] ^= 0xFF; return "truncated-magic";
            case 1: Array.Resize(ref data, (int)(data.Length * 0.9)); return "truncated-tail";
            case 2: Array.Resize(ref data, 4); return "truncated-header";
            case 3: data[^1] ^= 0xFF; return "corrupt-idx1-last-byte";
            case 4: data[^100] ^= 0xFF; return "corrupt-idx1-entry";
            case 5: data[200] ^= 0xFF; return "corrupt-hdrl";
            case 6: data[2048] ^= 0xFF; return "corrupt-movi-start";
            case 7: data[data.Length / 2] ^= 0xFF; return "corrupt-movi-middle";
            case 8: new Random(7).NextBytes(data.AsSpan(data.Length / 4, 4096)); return "random-payload-quarter";
            default: new Random(9).NextBytes(data.AsSpan(data.Length / 2, 4096)); return "random-payload-half";
        }
    }

    // ---- S8: format probe ----
    private static void FormatProbe(MediaManifest media, RunResult result, TextWriter log)
    {
        // MP4 H.264+AAC resolves.
        using (var mp4 = ChunkedEncryptor.OpenRead(media.Items["phone-mp4"].ContainerPath, Dek(media, "phone-mp4")))
        {
            var head = new byte[12];
            var read = mp4.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            var ftyp = head[4..8];
            result.Notes.Add($"S8 phone-mp4 head: {Convert.ToHexString(ftyp)} ({read} bytes)");
            if (ftyp[0] != (byte)'f')
            {
                result.Findings.Add("S8 phone-mp4 missing ftyp");
            }
        }

        // AVI MJPEG resolves.
        using (var avi = ChunkedEncryptor.OpenRead(media.Items["small"].ContainerPath, Dek(media, "small")))
        {
            var head = new byte[12];
            _ = avi.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            result.Notes.Add("S8 small-avi head: " + System.Text.Encoding.ASCII.GetString(head, 0, 4));
        }

        // Corrupt MP4 must fail cleanly.
        var broken = Path.Combine(Path.GetTempPath(), "niskala-spike-s8.mp4.container");
        try
        {
            FlipOneByte(media.Items["phone-mp4"].ContainerPath, broken);
            try
            {
                using var stream = ChunkedEncryptor.OpenRead(broken, Dek(media, "phone-mp4"));
                var buffer = new byte[1024];
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                }

                result.Findings.Add("S8 corrupt mp4 streamed without authentication failure");
            }
            catch (IOException error)
            {
                result.Notes.Add("S8 corrupt mp4 rejected: " + error.GetType().Name);
            }
        }
        finally
        {
            TryDelete(broken);
        }
    }

    // ---- S9: sequential decryption throughput ----
    private static void Throughput(MediaManifest media, RunResult result, TextWriter log)
    {
        using var stream = ChunkedEncryptor.OpenRead(media.Items["large"].ContainerPath, Dek(media, "large"));
        var buffer = new byte[4 * 1024 * 1024];
        var stopwatch = Stopwatch.StartNew();
        long total = 0;

        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
        }

        stopwatch.Stop();
        var mbps = total / (1024.0 * 1024.0) / stopwatch.Elapsed.TotalSeconds;
        result.Notes.Add($"S9 throughput {mbps:F1} MB/s over {total / (1024.0 * 1024.0):F0} MiB in {stopwatch.Elapsed.TotalSeconds:F1}s");
    }

    // ---- S10: control leak — the scanner MUST find a planted canary ----
    private static void ControlLeak(MediaManifest media, string leakTempRoot, RunResult result, TextWriter log)
    {
        Directory.CreateDirectory(leakTempRoot);
        var canary = Convert.FromHexString(media.Items["small"].CanaryHex);
        var controlPath = Path.Combine(leakTempRoot, "niskala-spike-control-leak.bin");
        try
        {
            File.WriteAllBytes(controlPath, canary);

            var scan = new LeakScanner(
                [new ScanRoot(ScanRootKind.FileSystem, leakTempRoot)],
                canary,
                "niskala-spike-control-leak.bin",
                []).Scan();

            var found = scan.Findings.Any(f => f.Kind == "Canary");
            result.Notes.Add("S10 control-leak findings: " + scan.Findings.Length);
            if (!found)
            {
                result.Findings.Add("S10 control leak was NOT detected — scanner credibility failed");
            }
        }
        finally
        {
            TryDelete(controlPath);
        }
    }

    // ---- player helper with evidence ----
    private static void PlayFor(
        string framework, string containerPath, TimeSpan duration, RunResult result, TextWriter log)
    {
        var manifest = MediaPrep.Load(Path.GetDirectoryName(containerPath)!);
        var key = Path.GetFileNameWithoutExtension(containerPath);
        var dek = Convert.FromHexString(manifest.Items[key].DekHex);

        var stream = ChunkedEncryptor.OpenRead(containerPath, dek);
        var host = MediaPlayerHostFactory.Create(framework, stream);
        var window = new Win32Window(320, 240);

        var started = new ManualResetEventSlim(false);
        var clock = Stopwatch.StartNew();
        host.PlaybackStarted += () =>
        {
            result.Notes.Add($"PlaybackStarted at {clock.ElapsedMilliseconds} ms");
            started.Set();
        };

        host.Play(window.Handle);
        var didStart = started.Wait(TimeSpan.FromSeconds(10));
        result.Notes.Add($"PlaybackStarted={didStart}; position after play={host.Position.TotalSeconds:F2}s");

        Thread.Sleep(duration);
        var positionAtEnd = host.Position;
        host.Stop();
        result.Notes.Add($"position at stop: {positionAtEnd.TotalSeconds:F2}s");

        window.Dispose();
        host.Dispose();
        stream.Dispose();
    }

    private static byte[] Dek(MediaManifest media, string key)
        => Convert.FromHexString(media.Items[key].DekHex);

    private static void FlipOneByte(string source, string destination)
    {
        var bytes = File.ReadAllBytes(source);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(destination, bytes);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Minimal visible Win32 window for player scenarios.</summary>
    internal sealed class Win32Window : IDisposable
    {
        private const uint WsOverlappedWindow = 0x00CF0000;
        private const uint WsVisible = 0x10000000;

        private readonly string _className;
        private readonly IntPtr _instance;
        private readonly WndProc _wndProc;
        private readonly ushort _classAtom;
        private bool _disposed;

        public Win32Window(int width, int height)
        {
            _wndProc = DefWindowProc;
            _className = "NiskalaSpikeRunner." + Guid.NewGuid().ToString("N");
            _instance = GetModuleHandle(null);

            var windowClass = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                style = 3,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = _instance,
                lpszClassName = _className,
            };

            _classAtom = RegisterClassEx(ref windowClass);
            Handle = CreateWindowEx(0, _className, "NISKALA spike", WsOverlappedWindow | WsVisible,
                0, 0, width, height, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        }

        public IntPtr Handle { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (Handle != IntPtr.Zero)
            {
                DestroyWindow(Handle);
            }

            if (_classAtom != 0)
            {
                UnregisterClass(_className, _instance);
            }

            GC.SuppressFinalize(this);
        }

        private delegate IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassEx
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string? lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassEx(ref WndClassEx windowClass);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterClass(string className, IntPtr instance);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName,
            uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? moduleName);
    }
}
