using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Spike.Core;
using Spike.LibVlcHost;
using Xunit.Abstractions;

namespace Spike.Tests;

[Trait("Category", "Integration")]
public sealed class VlcIntegrationTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _root;

    public VlcIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        _root = Path.Combine(
            Path.GetTempPath(),
            "niskala-vlc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void Transcode_SmallAvi_ProducesMp4()
    {
        AssertNativeVlc();

        var prepDirectory = Path.Combine(_root, "prep");
        Directory.CreateDirectory(prepDirectory);

        var aviPath = Path.Combine(prepDirectory, "small.avi");
        var media = new AviMjpegGenerator().Generate(
            aviPath, 320, 240, 10, 512 * 1024, Canary.CreatePattern());
        _output.WriteLine(
            "source: {0} bytes, {1} frames, {2}x{3}@{4}",
            media.SizeBytes, media.FrameCount, media.Width, media.Height, media.Fps);

        var mp4Path = Path.Combine(_root, "transcoded.mp4");
        var stopwatch = Stopwatch.StartNew();
        var succeeded = VlcTranscoder.TryTranscode(aviPath, mp4Path, out var error);
        stopwatch.Stop();
        _output.WriteLine(
            "TryTranscode={0} in {1} ms; error='{2}'",
            succeeded, stopwatch.ElapsedMilliseconds, error);

        Assert.True(succeeded, error);
        var output = new FileInfo(mp4Path);
        Assert.True(output.Exists, "The transcoder reported success but produced no file.");
        Assert.True(output.Length > 0, "The transcoded MP4 is empty.");

        var head = new byte[12];
        using (var stream = new FileStream(mp4Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stream.ReadExactly(head);
        }

        _output.WriteLine("MP4 head: {0}", Convert.ToHexString(head));
        Assert.Equal("ftyp"u8.ToArray(), head[4..8].ToArray());
    }

    [Fact]
    public void Player_PlaysEncryptedAvi_NoPlaintextFileCreated()
    {
        AssertNativeVlc();

        var prepDirectory = Path.Combine(_root, "prep");
        var playDirectory = Path.Combine(_root, "play");
        Directory.CreateDirectory(prepDirectory);
        Directory.CreateDirectory(playDirectory);

        var canary = Canary.CreatePattern();
        var aviPath = Path.Combine(prepDirectory, "sample.avi");
        var media = new AviMjpegGenerator().Generate(
            aviPath, 640, 360, 10, 1536 * 1024, canary);
        _output.WriteLine(
            "source: {0} bytes, {1} frames, {2}x{3}@{4}",
            media.SizeBytes, media.FrameCount, media.Width, media.Height, media.Fps);

        var (identity, dek) = ChunkedEncryptor.CreateIdentity();
        var encryptedPath = Path.Combine(playDirectory, "sample.container");
        using (var plaintext = new FileStream(aviPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var destination = new FileStream(
            encryptedPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            ChunkedEncryptor.Encrypt(plaintext, destination, dek, identity);
        }

        _output.WriteLine(
            "encrypted container: {0} bytes; playback dir holds only the container",
            new FileInfo(encryptedPath).Length);

        var before = DirSnapshotter.Snapshot(playDirectory);

        using var stream = ChunkedEncryptor.OpenRead(encryptedPath, dek);
        using var player = new VlcStreamPlayer(stream);
        using var window = new TestWindow(320, 240);

        var started = new ManualResetEventSlim(false);
        var stopped = new ManualResetEventSlim(false);
        var clock = Stopwatch.StartNew();
        var startedCount = 0;
        var stoppedCount = 0;
        long startedAtMilliseconds = -1;
        long stoppedAtMilliseconds = -1;

        player.PlaybackStarted += () =>
        {
            startedAtMilliseconds = clock.ElapsedMilliseconds;
            Interlocked.Increment(ref startedCount);
            started.Set();
        };
        player.PlaybackStopped += () =>
        {
            stoppedAtMilliseconds = clock.ElapsedMilliseconds;
            Interlocked.Increment(ref stoppedCount);
            stopped.Set();
        };

        player.Play(window.Handle);

        var didStart = WaitWithPump(started, TimeSpan.FromSeconds(10));
        _output.WriteLine(
            "PlaybackStarted={0} at {1} ms; position={2}; IsPlaying={3}",
            didStart, startedAtMilliseconds, player.Position, player.IsPlaying);
        Assert.True(didStart, "PlaybackStarted did not fire within 10 s.");

        var positionAtStart = player.Position;
        PumpFor(TimeSpan.FromSeconds(5));
        var positionAfterFiveSeconds = player.Position;
        _output.WriteLine(
            "position {0} -> {1} after 5 s (delta {2})",
            positionAtStart, positionAfterFiveSeconds, positionAfterFiveSeconds - positionAtStart);

        Assert.True(
            positionAfterFiveSeconds - positionAtStart >= TimeSpan.FromSeconds(1),
            "MediaPlayer.Time did not advance by at least 1 s in 5 s.");

        var lockStopwatch = Stopwatch.StartNew();
        stream.Lock();
        var didStop = stopped.Wait(TimeSpan.FromSeconds(5));
        lockStopwatch.Stop();
        _output.WriteLine(
            "stream.Lock() returned in {0} ms; PlaybackStopped={1} at {2} ms; IsPlaying={3}",
            lockStopwatch.ElapsedMilliseconds, didStop, stoppedAtMilliseconds, player.IsPlaying);

        Assert.True(didStop, "PlaybackStopped did not fire within 5 s of DecryptedReadStream.Lock().");
        Assert.True(
            lockStopwatch.Elapsed <= TimeSpan.FromSeconds(5),
            "Lock() took longer than 5 s to stop playback.");
        Assert.Equal(1, Volatile.Read(ref startedCount));
        Assert.Equal(1, Volatile.Read(ref stoppedCount));
        Assert.False(player.IsPlaying);

        player.Dispose();

        var after = DirSnapshotter.Snapshot(playDirectory);
        var changes = DirDiff.Compare(before, after, playDirectory);
        Assert.Empty(changes);

        var scan = new LeakScanner(
            new[] { new ScanRoot(ScanRootKind.FileSystem, playDirectory) },
            canary,
            Path.GetFileName(aviPath),
            Array.Empty<string>()).Scan();
        foreach (var finding in scan.Findings)
        {
            _output.WriteLine("unexpected scan finding: {0} {1} {2}", finding.Root, finding.Kind, finding.Detail);
        }

        Assert.Empty(scan.Findings);

        var files = Directory.GetFiles(playDirectory, "*", SearchOption.AllDirectories);
        Assert.Single(files);
        Assert.Equal(encryptedPath, files[0], ignoreCase: true);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of the test directory.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of the test directory.
        }
    }

    private static void AssertNativeVlc()
    {
        if (!VlcNative.TryEnsureInitialized(out var error))
        {
            throw new InvalidOperationException(
                "Native libVLC is unavailable, so integration playback cannot run: " + error);
        }
    }

    private static bool WaitWithPump(ManualResetEventSlim signal, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (signal.Wait(25))
            {
                PumpMessages();
                return true;
            }

            PumpMessages();
        }

        return signal.IsSet;
    }

    private static void PumpFor(TimeSpan duration)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < duration)
        {
            PumpMessages();
            Thread.Sleep(15);
        }
    }

    private static void PumpMessages()
    {
        while (TestWindow.PeekMessage(out var message, IntPtr.Zero, 0, 0, TestWindow.PmRemove))
        {
            TestWindow.TranslateMessage(ref message);
            TestWindow.DispatchMessage(ref message);
        }
    }

    private sealed class TestWindow : IDisposable
    {
        public const uint PmRemove = 0x0001;

        private const uint WsOverlappedWindow = 0x00CF0000;
        private const uint WsVisible = 0x10000000;
        private const int SwShow = 5;

        private readonly string _className;
        private readonly IntPtr _instance;
        private readonly WndProc _wndProc;
        private readonly ushort _classAtom;
        private bool _disposed;

        public TestWindow(int width, int height)
        {
            _wndProc = DefWindowProc;
            _className = "NiskalaVlcSpike." + Guid.NewGuid().ToString("N");
            _instance = GetModuleHandle(null);

            var windowClass = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                style = 3, // CS_HREDRAW | CS_VREDRAW
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = _instance,
                lpszClassName = _className,
            };

            _classAtom = RegisterClassEx(ref windowClass);
            if (_classAtom == 0)
            {
                throw new InvalidOperationException(
                    "RegisterClassEx failed with Win32 error " + Marshal.GetLastWin32Error() + ".");
            }

            Handle = CreateWindowEx(
                0,
                _className,
                "NISKALA VLC spike",
                WsOverlappedWindow | WsVisible,
                0,
                0,
                width,
                height,
                IntPtr.Zero,
                IntPtr.Zero,
                _instance,
                IntPtr.Zero);

            if (Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    "CreateWindowEx failed with Win32 error " + Marshal.GetLastWin32Error() + ".");
            }

            ShowWindow(Handle, SwShow);
            UpdateWindow(Handle);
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
        }

        public static bool PeekMessage(
            out Msg message,
            IntPtr window,
            uint filterMin,
            uint filterMax,
            uint remove)
            => PeekMessageNative(out message, window, filterMin, filterMax, remove);

        public static bool TranslateMessage(ref Msg message) => TranslateMessageNative(ref message);

        public static IntPtr DispatchMessage(ref Msg message) => DispatchMessageNative(ref message);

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

        [StructLayout(LayoutKind.Sequential)]
        public struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "RegisterClassExW")]
        private static extern ushort RegisterClassEx(ref WndClassEx windowClass);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "UnregisterClassW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterClass(string className, IntPtr instance);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
        private static extern IntPtr CreateWindowEx(
            uint extendedStyle,
            string className,
            string windowName,
            uint style,
            int x,
            int y,
            int width,
            int height,
            IntPtr parent,
            IntPtr menu,
            IntPtr instance,
            IntPtr parameter);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateWindow(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
        private static extern IntPtr GetModuleHandle(string? moduleName);

        [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessageNative(
            out Msg message,
            IntPtr window,
            uint filterMin,
            uint filterMax,
            uint remove);

        [DllImport("user32.dll", EntryPoint = "TranslateMessage")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TranslateMessageNative(ref Msg message);

        [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
        private static extern IntPtr DispatchMessageNative(ref Msg message);
    }
}
