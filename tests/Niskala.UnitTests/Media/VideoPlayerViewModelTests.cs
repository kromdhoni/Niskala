using System;
using System.Threading.Tasks;
using Niskala.Desktop.ViewModels;
using Niskala.Media.Streaming;

namespace Niskala.UnitTests.Media;

/// <summary>
/// Uji ViewModel pemutar video: status persiapan/putar, jeda, stop, posisi,
/// serta kegagalan runtime yang harus tampil sebagai langkah pemulihan —
/// bukan exception mentah.
/// </summary>
public sealed class VideoPlayerViewModelTests
{
    [Fact]
    public async Task PlayAsync_WhenRuntimeUnavailable_ShowsRecoveryMessageAndDoesNotPlay()
    {
        var viewModel = new VideoPlayerViewModel(
            _ => throw new LibVlcRuntimeException("runtime tidak tersedia"));

        await viewModel.PlayAsync("obj-1", IntPtr.Zero);

        Assert.Equal(
            "Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi.",
            viewModel.StatusMessage);
        Assert.False(viewModel.IsPlaying);
    }

    [Fact]
    public async Task PlayAsync_WhenPlaybackStarts_MarksPlayingAndPassesWindowHandle()
    {
        var player = new FakePlayer();
        var viewModel = CreateViewModel(player);
        var hwnd = new IntPtr(1234);

        await viewModel.PlayAsync("obj-1", hwnd);

        Assert.Equal(1, player.PlayCalls);
        Assert.Equal(hwnd, player.LastHwnd);
        Assert.True(viewModel.IsPlaying);
        Assert.Equal("Memutar...", viewModel.StatusMessage);
    }

    [Fact]
    public async Task PlayAsync_WhenPlayThrowsGenericError_ShowsFormatMessage()
    {
        var player = new FakePlayer { OnPlay = () => throw new InvalidOperationException("codec") };
        var viewModel = CreateViewModel(player);

        await viewModel.PlayAsync("obj-1", IntPtr.Zero);

        Assert.Equal(
            "Video tidak dapat diputar. Format mungkin tidak didukung atau berkas rusak.",
            viewModel.StatusMessage);
        Assert.False(viewModel.IsPlaying);
        Assert.True(player.Disposed);
    }

    [Fact]
    public async Task PlayAsync_SecondCall_DisposesPreviousPlayer()
    {
        var first = new FakePlayer();
        var second = new FakePlayer();
        var players = new Queue<FakePlayer>(new[] { first, second });
        var viewModel = new VideoPlayerViewModel(_ => players.Dequeue());

        await viewModel.PlayAsync("obj-1", IntPtr.Zero);
        await viewModel.PlayAsync("obj-2", IntPtr.Zero);

        Assert.True(first.Disposed);
        Assert.False(second.Disposed);
    }

    [Fact]
    public async Task TogglePause_FirstCallPausesSecondResumes()
    {
        var player = new FakePlayer();
        var viewModel = CreateViewModel(player);
        await viewModel.PlayAsync("obj-1", IntPtr.Zero);

        viewModel.TogglePause();

        Assert.Equal(1, player.PauseCalls);
        Assert.True(viewModel.IsPaused);
        Assert.Equal("Lanjut", viewModel.PauseLabel);
        Assert.Equal("Dijeda.", viewModel.StatusMessage);

        viewModel.TogglePause();

        Assert.Equal(1, player.ResumeCalls);
        Assert.False(viewModel.IsPaused);
        Assert.Equal("Jeda", viewModel.PauseLabel);
        Assert.Equal("Memutar...", viewModel.StatusMessage);
    }

    [Fact]
    public async Task StopAndRelease_DisposesPlayerAndResetsState()
    {
        var player = new FakePlayer();
        var viewModel = CreateViewModel(player);
        await viewModel.PlayAsync("obj-1", IntPtr.Zero);

        viewModel.StopAndRelease();

        Assert.True(player.Disposed);
        Assert.False(viewModel.IsPlaying);
        Assert.False(viewModel.IsPaused);
        Assert.Equal(TimeSpan.Zero, viewModel.Position);
        Assert.Null(viewModel.StatusMessage);
    }

    [Fact]
    public async Task RefreshPosition_UpdatesPositionText()
    {
        var player = new FakePlayer();
        var viewModel = CreateViewModel(player);
        await viewModel.PlayAsync("obj-1", IntPtr.Zero);

        player.Position = TimeSpan.FromSeconds(75);
        viewModel.RefreshPosition();
        Assert.Equal("1:15", viewModel.PositionText);

        player.Position = TimeSpan.FromSeconds(3725);
        viewModel.RefreshPosition();
        Assert.Equal("1:02:05", viewModel.PositionText);
    }

    [Fact]
    public async Task PlayAsync_StoppedDuringPreparation_DisposesLatePlayerAndDoesNotPlay()
    {
        var gate = new TaskCompletionSource<IVlcMediaPlayer>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new FakePlayer();
        var viewModel = new VideoPlayerViewModel(_ => gate.Task.GetAwaiter().GetResult());

        var playTask = viewModel.PlayAsync("obj-1", IntPtr.Zero);
        Assert.Equal("Menyiapkan pemutar video…", viewModel.StatusMessage);

        viewModel.StopAndRelease();
        gate.SetResult(late);
        await playTask;

        Assert.True(late.Disposed);
        Assert.Equal(0, late.PlayCalls);
        Assert.False(viewModel.IsPlaying);
    }

    private static VideoPlayerViewModel CreateViewModel(FakePlayer player)
        => new(_ => player);

    private sealed class FakePlayer : IVlcMediaPlayer
    {
        public event EventHandler? PlaybackStarted;
        public event EventHandler? PlaybackStopped;

        public Action? OnPlay { get; init; }
        public TimeSpan Position { get; set; }
        public bool IsPlaying { get; private set; }
        public bool IsLocked { get; private set; }
        public IntPtr LastHwnd { get; private set; }
        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public int StopCalls { get; private set; }
        public bool Disposed { get; private set; }

        public void Play(IntPtr hwnd)
        {
            PlayCalls++;
            LastHwnd = hwnd;
            OnPlay?.Invoke();
            IsPlaying = true;
            PlaybackStarted?.Invoke(this, EventArgs.Empty);
        }

        public void Pause() => PauseCalls++;

        public void Resume() => ResumeCalls++;

        public void Stop()
        {
            StopCalls++;
            IsPlaying = false;
            PlaybackStopped?.Invoke(this, EventArgs.Empty);
        }

        public void Lock() => IsLocked = true;

        public void Dispose() => Disposed = true;
    }
}
