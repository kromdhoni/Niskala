using System.Runtime.InteropServices;
using Spike.Core;

namespace Spike.MediaFoundation;

/// <summary>
/// Plays a <see cref="DecryptedReadStream"/> through Media Foundation: the
/// decrypted bytes are served by the <see cref="DecryptedByteStream"/> COM
/// object to the MF source resolver, and playback runs on MFPlay with an HWND
/// video window. No plaintext file is ever created.
/// </summary>
/// <remarks>
/// Play flow (per the MFPlay tutorial): MFPCreateMediaPlayer(hwnd, callback) →
/// MFCreateSourceResolver.CreateObjectFromByteStream(IUnknown of the byte
/// stream) → CreateMediaItemFromObject(fSync = TRUE) → SetMediaItem → on the
/// MFP_EVENT_TYPE_MEDIAITEM_SET event, Play() → on the PLAY event,
/// <see cref="PlaybackStarted"/> fires. Events arrive on the window's thread
/// while the app pumps messages. After <see cref="DecryptedReadStream.Lock"/>,
/// the byte stream stops serving, the pipeline fails, and
/// <see cref="PlaybackStopped"/> fires.
///
/// The IMFPMediaPlayerCallback is also a hand-built COM object (same raw
/// vtable approach as <see cref="DecryptedByteStream"/>): the CLR COM-Callable
/// Wrapper advertises IProvideClassInfo, whose GetClassInfo fails on .NET with
/// HRESULT 0x80131165 when native COM infrastructure touches it.
/// </remarks>
public sealed class MfStreamPlayer : IDisposable
{
    // The source resolver shortlists byte-stream handlers by URL extension;
    // the fake scheme keeps playback fully in-memory, while the .mp4 extension
    // routes resolution to the MPEG-4 byte stream handler.
    private const string PlaybackUrl = "spike://niskala/test.mp4";

    private readonly DecryptedReadStream _stream;
    private readonly DecryptedByteStream _byteStream;
    private readonly EventHandler _streamLockedHandler;
    private readonly MfPlayCallback _callback;

    private IntPtr _player;      // IMFPMediaPlayer* (owned)
    private IntPtr _mediaItem;   // IMFPMediaItem* (owned while queued)
    private readonly object _gate = new();
    private bool _startedRaised;
    private bool _stoppedRaised;
    private bool _disposed;

    public MfStreamPlayer(DecryptedReadStream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _byteStream = new DecryptedByteStream(stream);
        _streamLockedHandler = OnStreamLocked;
        stream.Locked += _streamLockedHandler;
        _callback = new MfPlayCallback(HandleEvent);
    }

    public event Action? PlaybackStarted;

    /// <summary>Raised once per play on stop, end-of-stream, or playback error.</summary>
    public event Action? PlaybackStopped;

    public TimeSpan Position
    {
        get
        {
            var player = Volatile.Read(ref _player);
            if (player == IntPtr.Zero)
            {
                return TimeSpan.Zero;
            }

            try
            {
                var getPosition = ComVtable.GetMethod<MediaPlayerGetPositionDelegate>(player, 8);
                var positionType = MfGuids.PositionType100Ns;
                PropVariant value = default;
                var hr = getPosition(player, ref positionType, ref value);
                if (Hresult.Failed(hr) || value.ValueType != MfConstants.VariantTypeI8)
                {
                    return TimeSpan.Zero;
                }

                var ticks = value.AsInt64 / 10; // 100 ns units → ticks
                return ticks > 0 ? TimeSpan.FromTicks(ticks) : TimeSpan.Zero;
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
            var player = Volatile.Read(ref _player);
            if (player == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                var getState = ComVtable.GetMethod<MediaPlayerGetStateDelegate>(player, 13);
                if (Hresult.Failed(getState(player, out var state)))
                {
                    return false;
                }

                return state == MfConstants.MediaPlayerStatePlaying;
            }
            catch
            {
                return false;
            }
        }
    }

    public void Play(IntPtr hwnd)
    {
        MediaFoundationInit.EnsureStarted();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _startedRaised = false;
            _stoppedRaised = false;
        }

        EnsurePlayer(hwnd);

        // The source resolver shortlists byte-stream handlers from the
        // byte stream's MF_BYTESTREAM_ORIGIN_NAME; give it our playback URL
        // (with a media extension) so resolution finds the right handler.
        _byteStream.SetOriginName(PlaybackUrl);

        ResolveMediaSourceAndQueue();
    }

    public void Pause()
    {
        var player = Volatile.Read(ref _player);
        if (player == IntPtr.Zero)
        {
            return;
        }

        try
        {
            ComVtable.GetMethod<MediaPlayerPlayDelegate>(player, 4)(player);
        }
        catch
        {
            // Playback control on a dead pipeline is a no-op for the spike.
        }
    }

    public void Resume()
    {
        var player = Volatile.Read(ref _player);
        if (player == IntPtr.Zero)
        {
            return;
        }

        try
        {
            ComVtable.GetMethod<MediaPlayerPlayDelegate>(player, 3)(player);
        }
        catch
        {
        }
    }

    public void Stop()
    {
        var player = Volatile.Read(ref _player);
        if (player == IntPtr.Zero)
        {
            return;
        }

        try
        {
            ComVtable.GetMethod<MediaPlayerPlayDelegate>(player, 5)(player);
        }
        catch
        {
        }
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
        }

        _stream.Locked -= _streamLockedHandler;

        var player = Interlocked.Exchange(ref _player, IntPtr.Zero);
        var item = Interlocked.Exchange(ref _mediaItem, IntPtr.Zero);

        if (player != IntPtr.Zero)
        {
            try
            {
                // IMFPMediaPlayer::Shutdown is vtable slot 38.
                ComVtable.GetMethod<MediaSourceShutdownDelegate>(player, 38)(player);
            }
            catch
            {
            }
        }

        ComVtable.Release(ref item);
        ComVtable.Release(ref player);
        _callback.Dispose();

        ((IDisposable)_byteStream).Dispose();
    }

    private void EnsurePlayer(IntPtr hwnd)
    {
        var existing = Volatile.Read(ref _player);
        if (existing != IntPtr.Zero)
        {
            return;
        }

        var callbackPointer = _callback.Pointer;
        try
        {
            var hr = MfNative.MFPCreateMediaPlayer(
                IntPtr.Zero,
                0, // fStartPlayback = FALSE; we start from the MEDIAITEM_SET event
                0, // MFP_OPTION_NONE: events on the window thread
                callbackPointer,
                hwnd,
                out var player);

            if (Hresult.Failed(hr))
            {
                throw new InvalidOperationException(
                    $"MFPCreateMediaPlayer failed with HRESULT {Hresult.Format(hr)}.");
            }

            Volatile.Write(ref _player, player);
        }
        finally
        {
            ComVtable.Release(ref callbackPointer);
        }
    }

    private void ResolveMediaSourceAndQueue()
    {
        var resolver = IntPtr.Zero;
        try
        {
            var hr = MfNative.MFCreateSourceResolver(out resolver);
            if (Hresult.Failed(hr))
            {
                throw new InvalidOperationException(
                    $"MFCreateSourceResolver failed with HRESULT {Hresult.Format(hr)}.");
            }

            var byteStreamUnknown = _byteStream.Unknown;
            try
            {
                var createFromByteStream = ComVtable.GetMethod<CreateObjectFromByteStreamDelegate>(resolver, 4);
                hr = createFromByteStream(
                    resolver,
                    byteStreamUnknown,
                    PlaybackUrl,
                    MfConstants.ResolutionMediaSource
                        | MfConstants.ResolutionContentDoesNotHaveToMatchExtensionOrMimeType,
                    IntPtr.Zero,
                    out _,
                    out var sourceUnknown);

                if (Hresult.Failed(hr))
                {
                    throw new InvalidOperationException(
                        $"SourceResolver.CreateObjectFromByteStream failed with HRESULT {Hresult.Format(hr)} " +
                        "(no media source could consume the encrypted byte stream).");
                }

                try
                {
                    QueueItemForPlayback(sourceUnknown);
                }
                finally
                {
                    ComVtable.Release(ref sourceUnknown);
                }
            }
            finally
            {
                ComVtable.Release(ref byteStreamUnknown);
            }
        }
        finally
        {
            ComVtable.Release(ref resolver);
        }
    }

    private void QueueItemForPlayback(IntPtr sourceUnknown)
    {
        var player = Volatile.Read(ref _player);
        if (player == IntPtr.Zero)
        {
            return;
        }

        var createItem = ComVtable.GetMethod<MediaPlayerCreateMediaItemFromObjectDelegate>(player, 15);
        var hr = createItem(player, sourceUnknown, 1 /* fSync = TRUE */, IntPtr.Zero, out var mediaItem);
        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"IMFPMediaPlayer.CreateMediaItemFromObject failed with HRESULT {Hresult.Format(hr)}.");
        }

        ComVtable.Release(ref _mediaItem);
        _mediaItem = mediaItem;

        var setItem = ComVtable.GetMethod<MediaPlayerSetMediaItemDelegate>(player, 16);
        hr = setItem(player, mediaItem);
        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"IMFPMediaPlayer.SetMediaItem failed with HRESULT {Hresult.Format(hr)}.");
        }
    }

    private void HandleEvent(MfpEventHeader header)
    {
        switch (header.EventType)
        {
            case MfConstants.EventTypeMediaItemSet when header.HrEvent >= 0:
                // The item is ready; MFPlay requires an explicit Play() call.
                Resume();
                break;

            case MfConstants.EventTypePlay when header.HrEvent >= 0:
                RaiseStartedOnce();
                break;

            case MfConstants.EventTypeStop:
            case MfConstants.EventTypePlaybackEnded:
            case MfConstants.EventTypeError:
                RaiseStoppedOnce();
                break;
        }
    }

    private void OnStreamLocked(object? sender, EventArgs args)
    {
        // The decrypted stream was revoked: stop serving and stop playback.
        // Stop() from here is best-effort; the failing byte stream also makes
        // the pipeline error out, which raises PlaybackStopped.
        try
        {
            Stop();
        }
        catch
        {
        }
    }

    private void RaiseStartedOnce()
    {
        lock (_gate)
        {
            if (_startedRaised)
            {
                return;
            }

            _startedRaised = true;
        }

        PlaybackStarted?.Invoke();
    }

    private void RaiseStoppedOnce()
    {
        lock (_gate)
        {
            if (_stoppedRaised)
            {
                return;
            }

            _stoppedRaised = true;
        }

        PlaybackStopped?.Invoke();
    }

    /// <summary>
    /// Hand-built IMFPMediaPlayerCallback COM object (mfplay.h). Vtable:
    /// QueryInterface, AddRef, Release, OnMediaPlayerEvent. QI answers only
    /// IUnknown and IMFPMediaPlayerCallback; MFPlay invokes OnMediaPlayerEvent
    /// on the window's thread (MFP_OPTION_NONE was used at creation).
    /// </summary>
    private sealed class MfPlayCallback : IDisposable
    {
        private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000000");
        private static readonly Guid IidCallback = new("766C8FFB-5FDB-4fea-A28D-B912996F51BD");

        private const int SlotQueryInterface = 0;
        private const int SlotAddRef = 1;
        private const int SlotRelease = 2;
        private const int SlotOnMediaPlayerEvent = 3;
        private const int SlotCount = 4;

        private readonly Action<MfpEventHeader> _onEvent;
        private IntPtr _comObject;
        private IntPtr _vtable;
        private GCHandle _holderHandle;
        private Holder? _holder;
        private bool _disposed;

        public MfPlayCallback(Action<MfpEventHeader> onEvent)
        {
            _onEvent = onEvent ?? throw new ArgumentNullException(nameof(onEvent));
            BuildComObject();
        }

        /// <summary>IUnknown* with one reference; the caller must release it.</summary>
        public IntPtr Pointer
        {
            get
            {
                var obj = Volatile.Read(ref _comObject);
                if (obj == IntPtr.Zero)
                {
                    throw new ObjectDisposedException(nameof(MfPlayCallback));
                }

                AddRefInternal();
                return obj;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ReleaseInternal();
        }

        private void BuildComObject()
        {
            var thunks = new object[SlotCount];
            var vtable = Marshal.AllocHGlobal(SlotCount * IntPtr.Size);

            thunks[SlotQueryInterface] = new ComQueryInterface(QueryInterfaceThunk);
            thunks[SlotAddRef] = new ComAddRefRelease(AddRefThunk);
            thunks[SlotRelease] = new ComAddRefRelease(ReleaseThunk);
            thunks[SlotOnMediaPlayerEvent] = new ComOnMediaPlayerEvent(OnMediaPlayerEventThunk);

            for (var slot = 0; slot < SlotCount; slot++)
            {
                Marshal.WriteIntPtr(vtable, slot * IntPtr.Size,
                    Marshal.GetFunctionPointerForDelegate(thunks[slot]));
            }

            _holder = new Holder { Owner = this, Thunks = thunks, RefCount = 1 };
            _holderHandle = GCHandle.Alloc(_holder);
            _vtable = vtable;

            _comObject = Marshal.AllocHGlobal(2 * IntPtr.Size);
            Marshal.WriteIntPtr(_comObject, 0, vtable);
            Marshal.WriteIntPtr(_comObject, IntPtr.Size, GCHandle.ToIntPtr(_holderHandle));
        }

        private static Holder HolderFrom(IntPtr self)
        {
            var state = Marshal.ReadIntPtr(self, IntPtr.Size);
            return (Holder)GCHandle.FromIntPtr(state).Target!;
        }

        private void AddRefInternal()
        {
            if (_holder is not null)
            {
                Interlocked.Increment(ref _holder.RefCount);
            }
        }

        private void ReleaseInternal()
        {
            var holder = _holder;
            if (holder is null)
            {
                return;
            }

            if (Interlocked.Decrement(ref holder.RefCount) != 0)
            {
                return;
            }

            var obj = Interlocked.Exchange(ref _comObject, IntPtr.Zero);
            var vtable = Interlocked.Exchange(ref _vtable, IntPtr.Zero);
            if (vtable != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(vtable);
            }

            if (obj != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(obj);
            }

            _holder = null;
            if (_holderHandle.IsAllocated)
            {
                _holderHandle.Free();
            }
        }

        private static int QueryInterfaceThunk(IntPtr self, ref Guid iid, out IntPtr ppv)
        {
            ppv = IntPtr.Zero;
            try
            {
                if (iid == IidIUnknown || iid == IidCallback)
                {
                    ppv = self;
                    HolderFrom(self).Owner.AddRefInternal();
                    return Hresult.SOk;
                }

                return Hresult.ENoInterface;
            }
            catch
            {
                return Hresult.EFail;
            }
        }

        private static uint AddRefThunk(IntPtr self)
        {
            try
            {
                var holder = HolderFrom(self);
                return (uint)Interlocked.Increment(ref holder.RefCount);
            }
            catch
            {
                return 0;
            }
        }

        private static uint ReleaseThunk(IntPtr self)
        {
            try
            {
                var holder = HolderFrom(self);
                var remaining = Interlocked.Decrement(ref holder.RefCount);
                if (remaining == 0)
                {
                    holder.Owner.ReleaseInternal();
                }

                return (uint)remaining;
            }
            catch
            {
                return 0;
            }
        }

        private static void OnMediaPlayerEventThunk(IntPtr self, IntPtr eventHeader)
        {
            try
            {
                if (eventHeader == IntPtr.Zero)
                {
                    return;
                }

                var header = Marshal.PtrToStructure<MfpEventHeader>(eventHeader);
                HolderFrom(self).Owner._onEvent(header);
            }
            catch
            {
                // Never let exceptions escape into native MFPlay.
            }
        }

        private sealed class Holder
        {
            public MfPlayCallback Owner = null!;
            public object[] Thunks = null!;
            public int RefCount;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ComQueryInterface(IntPtr self, ref Guid iid, out IntPtr ppv);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint ComAddRefRelease(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ComOnMediaPlayerEvent(IntPtr self, IntPtr eventHeader);
    }
}
