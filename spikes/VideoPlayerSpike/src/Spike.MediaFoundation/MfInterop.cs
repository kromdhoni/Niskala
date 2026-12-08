using System.Runtime.InteropServices;

namespace Spike.MediaFoundation;

/// <summary>
/// HRESULT values used by the Media Foundation bridge.
/// </summary>
internal static class Hresult
{
    public const int SOk = 0;
    public const int ENotImpl = unchecked((int)0x80004001);
    public const int ENoInterface = unchecked((int)0x80004002);
    public const int EPointer = unchecked((int)0x80004003);
    public const int EFail = unchecked((int)0x80004005);
    public const int EAccessDenied = unchecked((int)0x80070005);
    public const int EInvalidArg = unchecked((int)0x80070057);

    public static bool Failed(int hr) => hr < 0;

    public static string Format(int hr) => $"0x{hr:X8}";
}

/// <summary>
/// Media Foundation GUID constants, transcribed from the Windows SDK headers
/// (mfapi.h / mfidl.h / mfobjects.h / mfreadwrite.h, SDK 10.0.14393).
/// </summary>
internal static class MfGuids
{
    // Media type keys.
    public static readonly Guid MajorType = new(0x48eba18e, 0xf8c9, 0x4687, 0xbf, 0x11, 0x0a, 0x74, 0xc9, 0xf9, 0x6a, 0x8f);   // MF_MT_MAJOR_TYPE
    public static readonly Guid SubType = new(0xf7e34c9a, 0x42e8, 0x4714, 0xb7, 0x4b, 0xcb, 0x29, 0xd7, 0x2c, 0x35, 0xe5);      // MF_MT_SUBTYPE
    public static readonly Guid AllSamplesIndependent = new(0xc9173739, 0x5e56, 0x461c, 0xb7, 0x13, 0x46, 0xfb, 0x99, 0x5c, 0xb9, 0x5f);
    public static readonly Guid FrameSize = new(0x1652c33d, 0xd6b2, 0x4012, 0xb8, 0x34, 0x72, 0x03, 0x08, 0x49, 0xa3, 0x7d);    // MF_MT_FRAME_SIZE
    public static readonly Guid FrameRate = new(0xc459a2e8, 0x3d2c, 0x4e44, 0xb1, 0x32, 0xfe, 0xe5, 0x15, 0x6c, 0x7b, 0xb0);    // MF_MT_FRAME_RATE
    public static readonly Guid InterlaceMode = new(0xe2724bb8, 0xe676, 0x4806, 0xb4, 0xb2, 0xa8, 0xd6, 0xef, 0xb4, 0x4c, 0xcd); // MF_MT_INTERLACE_MODE
    public static readonly Guid AvgBitRate = new(0x20332624, 0xfb0d, 0x4d9e, 0xbd, 0x0d, 0xcb, 0xf6, 0x78, 0x6c, 0x10, 0x2e);   // MF_MT_AVG_BITRATE
    public static readonly Guid PixelAspectRatio = new(0xc6376a1e, 0x8d0a, 0x4027, 0xbe, 0x45, 0x6d, 0x9a, 0x0a, 0xd3, 0x9b, 0xb6);
    public static readonly Guid AudioNumChannels = new(0x37e48bf5, 0x645e, 0x4c5b, 0x89, 0xde, 0xad, 0xa9, 0xe2, 0x9b, 0x69, 0x6a);
    public static readonly Guid AudioSamplesPerSecond = new(0x5faeeae7, 0x0290, 0x4c31, 0x9e, 0x8a, 0xc5, 0x34, 0xf6, 0x8d, 0x9d, 0xba);
    public static readonly Guid AudioBitsPerSample = new(0xf2deb57f, 0x40fa, 0x4764, 0xaa, 0x33, 0xed, 0x4f, 0x2d, 0x1f, 0xf6, 0x69);
    public static readonly Guid AudioBlockAlignment = new(0x322de230, 0x9eeb, 0x43bd, 0xab, 0x7a, 0xff, 0x41, 0x22, 0x51, 0x54, 0x1d);
    public static readonly Guid AudioAvgBytesPerSecond = new(0x1aab75c8, 0xcfef, 0x451c, 0xab, 0x95, 0xac, 0x03, 0x4b, 0x8e, 0x17, 0x31);
    public static readonly Guid FixedSizeSamples = new(0xb8ebefaf, 0xb718, 0x4e04, 0xb0, 0xa9, 0x11, 0x67, 0x75, 0xe3, 0x32, 0x1b);
    public static readonly Guid SampleSize = new(0xdad3ab78, 0x1990, 0x408b, 0xbc, 0xe2, 0xeb, 0xa6, 0x73, 0xda, 0xcc, 0x10);

    // Major types.
    public static readonly Guid MediaTypeVideo = new(0x73646976, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71); // 'vids'
    public static readonly Guid MediaTypeAudio = new(0x73647561, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71); // 'auds'

    // Subtypes. FOURCC-derived GUIDs use the little-endian DWORD of the tag
    // bytes: 'NV12' → bytes 4E 56 31 32 → 0x3231564E; 'H264' → 0x34363248.
    public static readonly Guid VideoFormatNv12 = new(0x3231564e, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71); // 'NV12'
    public static readonly Guid VideoFormatH264 = new(0x34363248, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71); // 'H264'
    public static readonly Guid AudioFormatPcm = new(0x00000001, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);  // WAVE_FORMAT_PCM
    public static readonly Guid AudioFormatAac = new(0x00001610, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);  // WAVE_FORMAT_MPEG_HEAAC (MFAudioFormat_AAC)

    // Transcoding.
    public static readonly Guid TranscodeContainerType = new(0x150ff23f, 0x4abc, 0x478b, 0xac, 0x4f, 0xe1, 0x91, 0x6f, 0xba, 0x1c, 0xca); // MF_TRANSCODE_CONTAINERTYPE
    public static readonly Guid TranscodeContainerTypeMpeg4 = new(0xdc6cd05d, 0xb9d0, 0x40ef, 0xbd, 0x35, 0xfa, 0x62, 0x2c, 0x1a, 0xb2, 0x8a); // MFTranscodeContainerType_MPEG4

    // MFT_TRANSFORM_CLSID_Attribute (mftransform.h).
    public static readonly Guid TransformClsidAttribute = new(0x6821c42b, 0x65a4, 0x4e82, 0x99, 0xbc, 0x9a, 0x88, 0x20, 0x5e, 0xcd, 0xc);

    // MF_TRANSFORM_FLAGS_Attribute (mftransform.h).
    public static readonly Guid TransformFlagsAttribute = new(0x9359bb7e, 0x6275, 0x46c4, 0xa0, 0x25, 0x1c, 0x01, 0xe4, 0x5f, 0x1a, 0x86);

    // MFT_INPUT_TYPES_Attributes / MFT_OUTPUT_TYPES_Attributes (mftransform.h).
    public static readonly Guid InputTypesAttribute = new(0x4276c9b1, 0x759d, 0x4bf3, 0x9c, 0xd0, 0x0d, 0x72, 0x3d, 0x13, 0x8f, 0x96);
    public static readonly Guid OutputTypesAttribute = new(0x8eae8cf3, 0xa44f, 0x4306, 0xba, 0x5c, 0xbf, 0x5d, 0xda, 0x24, 0x28, 0x18);

    /// <summary>MFP_POSITIONTYPE_100NS is GUID_NULL (mfplay.h).</summary>
    public static readonly Guid PositionType100Ns = Guid.Empty;
}

/// <summary>
/// Numeric constants from the MF headers.
/// </summary>
internal static class MfConstants
{
    public const uint MfVersion = (0x0002u << 16) | 0x0070u;   // MF_VERSION
    public const uint MfStartupLite = 0x1;                     // MFSTARTUP_LITE
    public const uint CoInitMultithreaded = 0x0;               // COINIT_MULTITHREADED

    // MF_RESOLUTION_* (mfidl.h).
    public const uint ResolutionMediaSource = 0x1;
    public const uint ResolutionContentDoesNotHaveToMatchExtensionOrMimeType = 0x10;

    // MFBYTESTREAM_SEEK_ORIGIN (mfobjects.h).
    public const uint StreamSeekBegin = 0;
    public const uint StreamSeekCurrent = 1;

    // MFP_MEDIAPLAYER_STATE (mfplay.h).
    public const int MediaPlayerStatePlaying = 0x2;

    // MFP_EVENT_TYPE (mfplay.h).
    public const int EventTypePlay = 0;
    public const int EventTypeStop = 2;
    public const int EventTypeMediaItemSet = 6;
    public const int EventTypeError = 10;
    public const int EventTypePlaybackEnded = 11;

    // MFVideoInterlace_Progressive (mfapi.h).
    public const uint VideoInterlaceProgressive = 2;

    public const ushort VariantTypeI8 = 20; // VT_I8
}

/// <summary>
/// Manual vtable dispatch helper. All consumed MF interfaces are invoked
/// through delegates read directly from the COM vtable, so no COM typelib or
/// interop assembly is required.
/// </summary>
internal static class ComVtable
{
    public static T GetMethod<T>(IntPtr unknown, int slot) where T : notnull
    {
        var vtable = Marshal.ReadIntPtr(unknown);
        var method = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(method);
    }

    public static void Release(ref IntPtr pointer)
    {
        var p = pointer;
        pointer = IntPtr.Zero;
        if (p != IntPtr.Zero)
        {
            Marshal.Release(p);
        }
    }
}

/// <summary>
/// A 24-byte PROPVARIANT (x64) — sufficient for VT_I8 values returned by
/// MFPlay's GetPosition/GetDuration with MFP_POSITIONTYPE_100NS.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort ValueType;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public IntPtr Value0;
    public IntPtr Value1;

    public long AsInt64 => (long)Value0;
}

/// <summary>
/// MFP_EVENT_HEADER (mfplay.h). MFPlay passes a pointer to this struct (or a
/// struct that begins with it) to IMFPMediaPlayerCallback::OnMediaPlayerEvent.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MfpEventHeader
{
    public int EventType;        // MFP_EVENT_TYPE
    public int HrEvent;          // HRESULT
    public IntPtr MediaPlayer;   // IMFPMediaPlayer* (borrowed, do not release)
    public int State;            // MFP_MEDIAPLAYER_STATE
    public IntPtr PropertyStore; // IPropertyStore* (borrowed, do not release)
}

#pragma warning disable SA1201 // delegate declarations grouped by interface below

// --- IMFSourceResolver (mfidl.h): own methods start after IUnknown.
// Slot 3 CreateObjectFromURL, slot 4 CreateObjectFromByteStream.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int CreateObjectFromByteStreamDelegate(
    IntPtr self,
    IntPtr byteStream,
    [MarshalAs(UnmanagedType.LPWStr)] string url,
    uint flags,
    IntPtr props,
    out int objectType,
    out IntPtr unknownObject);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int CreateObjectFromUrlDelegate(
    IntPtr self,
    [MarshalAs(UnmanagedType.LPWStr)] string url,
    uint flags,
    IntPtr props,
    out int objectType,
    out IntPtr unknownObject);

// --- IMFPMediaPlayer (mfplay.h). Absolute slots = 3 + own index:
// 3 Play, 4 Pause, 5 Stop, 8 GetPosition, 13 GetState,
// 15 CreateMediaItemFromObject, 16 SetMediaItem, 38 Shutdown.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaPlayerPlayDelegate(IntPtr self);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaPlayerGetPositionDelegate(IntPtr self, ref Guid positionType, ref PropVariant value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaPlayerGetStateDelegate(IntPtr self, out int state);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaPlayerCreateMediaItemFromObjectDelegate(
    IntPtr self,
    IntPtr unknownObject,
    int fSync,
    IntPtr userData,
    out IntPtr mediaItem);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaPlayerSetMediaItemDelegate(IntPtr self, IntPtr mediaItem);

// --- IMFMediaSource (mfidl.h) after IMFMediaEventGenerator:
// 7 GetCharacteristics, 8 CreatePresentationDescriptor, 12 Shutdown.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaSourceCreatePresentationDescriptorDelegate(IntPtr self, out IntPtr descriptor);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaSourceShutdownDelegate(IntPtr self);

// --- IMFPresentationDescriptor (mfidl.h) after IMFAttributes (30 methods):
// slot 33 GetStreamDescriptorCount.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int PresentationDescriptorGetStreamDescriptorCountDelegate(IntPtr self, out uint count);

// --- IMFSinkWriter (mfreadwrite.h): own methods after IUnknown.
// 3 AddStream, 4 SetInputMediaType, 5 BeginWriting, 6 WriteSample,
// 9 NotifyEndOfSegment, 11 Finalize.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterAddStreamDelegate(IntPtr self, IntPtr targetType, out uint streamIndex);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterSetInputMediaTypeDelegate(
    IntPtr self,
    uint streamIndex,
    IntPtr inputType,
    IntPtr encodingParameters);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterBeginWritingDelegate(IntPtr self);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterWriteSampleDelegate(IntPtr self, uint streamIndex, IntPtr sample);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterNotifyEndOfSegmentDelegate(IntPtr self, uint streamIndex);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SinkWriterFinalizeDelegate(IntPtr self);

// --- IMFAttributes (mfobjects.h): own methods after IUnknown.
// 18 SetUINT32 (slot 21), 19 SetUINT64 (slot 22), 21 SetGUID (slot 24).
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesSetUint32Delegate(IntPtr self, ref Guid key, uint value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesSetUint64Delegate(IntPtr self, ref Guid key, ulong value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesSetGuidDelegate(IntPtr self, ref Guid key, ref Guid value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesGetGuidDelegate(IntPtr self, ref Guid key, out Guid value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesGetUint32Delegate(IntPtr self, ref Guid key, out uint value);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesGetBlobSizeDelegate(IntPtr self, ref Guid key, out uint blobSize);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int AttributesGetBlobDelegate(IntPtr self, ref Guid key, byte[] buffer, uint bufferSize, IntPtr blobSizeOut);

// --- IProvideClassInfo (unknwn.h): GetClassInfo is vtable slot 3.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int GetClassInfoDelegate(IntPtr self, out IntPtr typeInfo);

// --- IMFByteStream::GetCapabilities is vtable slot 3.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int GetCapabilitiesDelegate(IntPtr self, out uint capabilities);

// --- IMFAsyncCallback::Invoke is vtable slot 4.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int InvokeDelegate(IntPtr self, IntPtr asyncResult);

// --- IMFSample (mfobjects.h) after IMFAttributes (30 methods):
// 3 SetSampleTime (slot 36), 5 SetSampleDuration (slot 38),
// 8 ConvertToContiguousBuffer (slot 41), 9 AddBuffer (slot 42).
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SampleSetSampleTimeDelegate(IntPtr self, long time100ns);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SampleSetSampleDurationDelegate(IntPtr self, long duration100ns);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int SampleAddBufferDelegate(IntPtr self, IntPtr buffer);

// --- IMFMediaBuffer (mfobjects.h): own methods after IUnknown.
// 0 Lock, 1 Unlock, 3 SetCurrentLength.
[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaBufferLockDelegate(IntPtr self, out IntPtr data, out uint maxSize, out uint currentSize);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaBufferUnlockDelegate(IntPtr self);

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate int MediaBufferSetCurrentLengthDelegate(IntPtr self, uint currentLength);

#pragma warning restore SA1201

/// <summary>
/// Flat Win32/Media Foundation entry points. No native third-party packages.
/// </summary>
internal static class MfNative
{
    [DllImport("ole32.dll")]
    internal static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("mfplat.dll")]
    internal static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll")]
    internal static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateSourceResolver(out IntPtr resolver);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateMediaType(out IntPtr mediaType);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateAsyncResult(
        IntPtr unkObject,
        IntPtr callback,        // IMFAsyncCallback*
        IntPtr unkState,
        out IntPtr asyncResult);

    [DllImport("mfplat.dll", CharSet = CharSet.Unicode)]
    internal static extern int MFCreateFile(
        uint accessMode,
        uint openMode,
        uint fileFlags,
        string fileUrl,
        out IntPtr byteStream);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    internal static extern int MFCreateSourceReaderFromByteStream(
        IntPtr byteStream,
        IntPtr attributes,
        out IntPtr sourceReader);

    [DllImport("mfplay.dll")]
    internal static extern int MFPCreateMediaPlayer(
        IntPtr url,                 // LPCWSTR, may be null
        int startPlayback,          // BOOL
        uint creationOptions,       // MFP_CREATION_OPTIONS
        IntPtr callback,            // IMFPMediaPlayerCallback*
        IntPtr hwnd,                // HWND
        out IntPtr mediaPlayer);    // IMFPMediaPlayer**

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    internal static extern int MFCreateSinkWriterFromURL(
        string outputUrl,
        IntPtr byteStream,
        IntPtr attributes,
        out IntPtr sinkWriter);

    [DllImport("mfplat.dll")]
    internal static extern int MFTEnumEx(
        Guid category,
        uint flags,
        ref MftRegisterTypeInfo inputType,
        ref MftRegisterTypeInfo outputType,
        out IntPtr activateArray,   // IMFActivate**[]
        out uint activateCount);

    [DllImport("mfplat.dll", EntryPoint = "MFTEnumEx")]
    internal static extern int MFTEnumExNoFilter(
        Guid category,
        uint flags,
        IntPtr inputType,
        IntPtr outputType,
        out IntPtr activateArray,   // IMFActivate**[]
        out uint activateCount);

    [DllImport("ole32.dll")]
    internal static extern void CoTaskMemFree(IntPtr pv);
}

/// <summary>MFT_REGISTER_TYPE_INFO (mfapi.h).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MftRegisterTypeInfo
{
    public Guid MajorType;
    public Guid SubType;

    public MftRegisterTypeInfo(Guid majorType, Guid subType)
    {
        MajorType = majorType;
        SubType = subType;
    }
}

/// <summary>
/// Small read-only probes used by integration smoke checks: resolve a media
/// file and count its presentation streams.
/// </summary>
internal static class MfProbe
{
    // MFT_CATEGORY_VIDEO_ENCODER and MFT_ENUM_FLAG_ALL (mfapi.h).
    internal static readonly Guid CategoryVideoEncoder =
        new(0xf79eac7d, 0xe545, 0x4387, 0xbd, 0xee, 0xd6, 0x47, 0xd7, 0xbd, 0xe4, 0x2a);
    private const uint MftEnumFlagAll = 0x3F;

    /// <summary>MFT_CATEGORY_VIDEO_DECODER.</summary>
    internal static readonly Guid CategoryVideoDecoder =
        new(0xd6c02d4b, 0x6833, 0x45b4, 0x97, 0x1a, 0x05, 0xa4, 0xb0, 0x4b, 0xab, 0x91);

    /// <summary>MFT_CATEGORY_AUDIO_ENCODER.</summary>
    internal static readonly Guid CategoryAudioEncoder =
        new(0x91c64bd0, 0xf91e, 0x4d8c, 0x92, 0x76, 0xdb, 0x24, 0x82, 0x79, 0xd9, 0x75);

    /// <summary>
    /// Counts the transforms registered for the given input/output type pair
    /// (diagnostics for encoder availability).
    /// </summary>
    internal static int CountTransforms(Guid majorType, Guid subTypeIn, Guid subTypeOut, Guid? category = null)
    {
        MediaFoundationInit.EnsureStarted();

        var input = new MftRegisterTypeInfo(majorType, subTypeIn);
        var output = new MftRegisterTypeInfo(majorType, subTypeOut);

        var hr = MfNative.MFTEnumEx(
            category ?? CategoryVideoEncoder,
            MftEnumFlagAll,
            ref input,
            ref output,
            out var activateArray,
            out var count);

        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"MFTEnumEx failed with HRESULT {Hresult.Format(hr)}.");
        }

        try
        {
            for (var i = 0; i < count; i++)
            {
                var activate = Marshal.ReadIntPtr(activateArray, i * IntPtr.Size);
                if (activate != IntPtr.Zero)
                {
                    ComVtable.Release(ref activate);
                }
            }
        }
        finally
        {
            MfNative.CoTaskMemFree(activateArray);
        }

        return (int)count;
    }

    /// <summary>
    /// Counts every transform in a category, without filtering by type.
    /// </summary>
    internal static int CountAllTransforms(Guid category)
        => ListTransformClsids(category).Length;

    /// <summary>
    /// Lists the CLSIDs of every transform in a category, without filtering by
    /// type.
    /// </summary>
    internal static Guid[] ListTransformClsids(Guid category)
    {
        MediaFoundationInit.EnsureStarted();

        var hr = MfNative.MFTEnumExNoFilter(
            category,
            MftEnumFlagAll,
            IntPtr.Zero,
            IntPtr.Zero,
            out var activateArray,
            out var count);

        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"MFTEnumEx failed with HRESULT {Hresult.Format(hr)}.");
        }

        var clsids = new List<Guid>((int)count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var activate = Marshal.ReadIntPtr(activateArray, i * IntPtr.Size);
                if (activate == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    // IMFActivate : IMFAttributes — GetGUID is attribute slot 7
                    // (GetItem 0, GetItemType 1, CompareItem 2, Compare 3,
                    // GetUINT32 4, GetUINT64 5, GetDouble 6, GetGUID 7).
                    var getGuid = ComVtable.GetMethod<AttributesGetGuidDelegate>(activate, 10);
                    var key = MfGuids.TransformClsidAttribute;
                    if (getGuid(activate, ref key, out var clsid) == 0)
                    {
                        clsids.Add(clsid);
                    }
                }
                finally
                {
                    ComVtable.Release(ref activate);
                }
            }
        }
        finally
        {
            MfNative.CoTaskMemFree(activateArray);
        }

        return clsids.ToArray();
    }

    /// <summary>
    /// Describes every transform in a category: CLSID, transform flags, and the
    /// count of registered input/output media types.
    /// </summary>
    internal static string[] DescribeTransforms(Guid category)
    {
        MediaFoundationInit.EnsureStarted();

        var hr = MfNative.MFTEnumExNoFilter(
            category,
            MftEnumFlagAll,
            IntPtr.Zero,
            IntPtr.Zero,
            out var activateArray,
            out var count);

        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"MFTEnumEx failed with HRESULT {Hresult.Format(hr)}.");
        }

        var descriptions = new List<string>((int)count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var activate = Marshal.ReadIntPtr(activateArray, i * IntPtr.Size);
                if (activate == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var getGuid = ComVtable.GetMethod<AttributesGetGuidDelegate>(activate, 10);
                    var getUint32 = ComVtable.GetMethod<AttributesGetUint32Delegate>(activate, 7);
                    var getBlobSize = ComVtable.GetMethod<AttributesGetBlobSizeDelegate>(activate, 14);

                    var clsidKey = MfGuids.TransformClsidAttribute;
                    var flagsKey = MfGuids.TransformFlagsAttribute;
                    var inputKey = MfGuids.InputTypesAttribute;
                    var outputKey = MfGuids.OutputTypesAttribute;

                    var clsid = getGuid(activate, ref clsidKey, out var clsidValue) == 0
                        ? clsidValue.ToString("B")
                        : "?";

                    var flags = getUint32(activate, ref flagsKey, out var flagsValue) == 0
                        ? $"0x{flagsValue:X}"
                        : "?";

                    var inputCount = getBlobSize(activate, ref inputKey, out var inBytes) == 0
                        ? (int)inBytes / 32
                        : -1;

                    var outputCount = getBlobSize(activate, ref outputKey, out var outBytes) == 0
                        ? (int)outBytes / 32
                        : -1;

                    descriptions.Add($"{clsid} flags={flags} inTypes={inputCount} outTypes={outputCount}");
                }
                finally
                {
                    ComVtable.Release(ref activate);
                }
            }
        }
        finally
        {
            MfNative.CoTaskMemFree(activateArray);
        }

        return descriptions.ToArray();
    }

    /// <summary>
    /// Reads the raw MFT_INPUT_TYPES/MFT_OUTPUT_TYPES attribute blobs of every
    /// transform in a category, as GUID strings.
    /// </summary>
    internal static string[] DumpTransformTypeBlobs(Guid category)
    {
        MediaFoundationInit.EnsureStarted();

        var hr = MfNative.MFTEnumExNoFilter(
            category,
            MftEnumFlagAll,
            IntPtr.Zero,
            IntPtr.Zero,
            out var activateArray,
            out var count);

        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"MFTEnumEx failed with HRESULT {Hresult.Format(hr)}.");
        }

        var results = new List<string>((int)count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var activate = Marshal.ReadIntPtr(activateArray, i * IntPtr.Size);
                if (activate == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var getGuid = ComVtable.GetMethod<AttributesGetGuidDelegate>(activate, 10);
                    var getBlob = ComVtable.GetMethod<AttributesGetBlobDelegate>(activate, 15);
                    var getBlobSize = ComVtable.GetMethod<AttributesGetBlobSizeDelegate>(activate, 14);

                    var clsidKey = MfGuids.TransformClsidAttribute;
                    var clsid = getGuid(activate, ref clsidKey, out var clsidValue) == 0
                        ? clsidValue.ToString("B")[..13]
                        : "????????";

                    var inputKey = MfGuids.InputTypesAttribute;
                    var outputKey = MfGuids.OutputTypesAttribute;

                    var inputText = "n/a";
                    if (getBlobSize(activate, ref inputKey, out var inBytes) == 0 && inBytes >= 32)
                    {
                        var blob = new byte[inBytes];
                        var blobKey = inputKey;
                        if (getBlob(activate, ref blobKey, blob, (uint)blob.Length, IntPtr.Zero) == 0)
                        {
                            var major1 = new Guid(blob.AsSpan(0, 16).ToArray());
                            var sub1 = new Guid(blob.AsSpan(16, 16).ToArray());
                            inputText = $"{major1.ToString("N")[..8]}/{sub1.ToString("N")[..8]}";
                        }
                    }

                    var outputText = "n/a";
                    if (getBlobSize(activate, ref outputKey, out var outBytes) == 0 && outBytes >= 32)
                    {
                        var blob = new byte[outBytes];
                        var blobKey = outputKey;
                        if (getBlob(activate, ref blobKey, blob, (uint)blob.Length, IntPtr.Zero) == 0)
                        {
                            var major1 = new Guid(blob.AsSpan(0, 16).ToArray());
                            var sub1 = new Guid(blob.AsSpan(16, 16).ToArray());
                            outputText = $"{major1.ToString("N")[..8]}/{sub1.ToString("N")[..8]}";
                        }
                    }

                    results.Add($"{clsid} IN[{inputText}] OUT[{outputText}]");
                }
                finally
                {
                    ComVtable.Release(ref activate);
                }
            }
        }
        finally
        {
            MfNative.CoTaskMemFree(activateArray);
        }

        return results.ToArray();
    }

    /// <summary>
    /// Resolves <paramref name="mediaPath"/> through the MF source resolver and
    /// returns the number of stream descriptors on its presentation descriptor.
    /// The media source is shut down before returning.
    /// </summary>
    internal static int ResolveStreamCount(string mediaPath)
    {
        MediaFoundationInit.EnsureStarted();

        var resolver = IntPtr.Zero;
        try
        {
            var hr = MfNative.MFCreateSourceResolver(out resolver);
            if (Hresult.Failed(hr))
            {
                throw new InvalidOperationException(
                    $"MFCreateSourceResolver failed with HRESULT {Hresult.Format(hr)}.");
            }

            var createFromUrl = ComVtable.GetMethod<CreateObjectFromUrlDelegate>(resolver, 3);
            hr = createFromUrl(
                resolver,
                mediaPath,
                MfConstants.ResolutionMediaSource
                    | MfConstants.ResolutionContentDoesNotHaveToMatchExtensionOrMimeType,
                IntPtr.Zero,
                out _,
                out var sourceUnknown);

            if (Hresult.Failed(hr))
            {
                throw new InvalidOperationException(
                    $"SourceResolver.CreateObjectFromURL failed with HRESULT {Hresult.Format(hr)}.");
            }

            try
            {
                var createDescriptor = ComVtable.GetMethod<MediaSourceCreatePresentationDescriptorDelegate>(sourceUnknown, 8);
                var descriptor = IntPtr.Zero;
                hr = createDescriptor(sourceUnknown, out var descriptorOut);
                descriptor = descriptorOut;
                if (Hresult.Failed(hr))
                {
                    throw new InvalidOperationException(
                        $"IMFMediaSource.CreatePresentationDescriptor failed with HRESULT {Hresult.Format(hr)}.");
                }

                try
                {
                    var countStreams = ComVtable.GetMethod<PresentationDescriptorGetStreamDescriptorCountDelegate>(descriptor, 33);
                    if (Hresult.Failed(countStreams(descriptor, out var count)))
                    {
                        throw new InvalidOperationException(
                            "IMFPresentationDescriptor.GetStreamDescriptorCount failed.");
                    }

                    return (int)count;
                }
                finally
                {
                    ComVtable.Release(ref descriptor);
                }
            }
            finally
            {
                var shutdown = ComVtable.GetMethod<MediaSourceShutdownDelegate>(sourceUnknown, 12);
                try
                {
                    shutdown(sourceUnknown);
                }
                catch
                {
                }

                ComVtable.Release(ref sourceUnknown);
            }
        }
        finally
        {
            ComVtable.Release(ref resolver);
        }
    }
}
