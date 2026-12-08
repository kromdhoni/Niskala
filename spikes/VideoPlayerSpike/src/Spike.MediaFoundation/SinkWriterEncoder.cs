using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Spike.Core;

namespace Spike.MediaFoundation;

/// <summary>
/// Encodes an AVI/MJPEG file into an H.264 + AAC MP4 container using the Media
/// Foundation Sink Writer. Video frames are decoded with
/// <see cref="JpegBitmapDecoder"/>, converted to NV12 with a BT.601
/// limited-range approximation, and fed to the MF H.264 encoder; audio is a
/// synthesized 16-bit PCM 44100 Hz mono sine tone fed to the MF AAC encoder.
/// </summary>
public static class SinkWriterEncoder
{
    private const int VideoBitRate = 2_000_000;
    private const int AudioBitRate = 96_000;
    private const int AudioSamplesPerSecond = 44_100;
    private const int AudioChannels = 1;
    private const int AudioBitsPerSample = 16;
    private const double SineFrequency = 440.0;
    private const int AudioChunkSamples = 4096;

    /// <summary>
    /// Attempts the transcode. On failure returns false with a sanitized error
    /// description (exception types and HRESULTs only — never input paths, key
    /// material, or canary bytes).
    /// </summary>
    public static bool TryEncodeMp4H264Aac(string inputAviPath, string outputMp4Path, out string error)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputAviPath);
        ArgumentException.ThrowIfNullOrEmpty(outputMp4Path);

        error = string.Empty;

        AviMjpegReader reader;
        try
        {
            reader = new AviMjpegReader(inputAviPath);
        }
        catch (Exception ex)
        {
            error = $"Input could not be parsed as AVI/MJPEG: {ex.GetType().Name}";
            return false;
        }

        try
        {
            Encode(reader, outputMp4Path);
            return true;
        }
        catch (Exception ex)
        {
            error = Describe(ex);
            try
            {
                File.Delete(outputMp4Path);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the failed output.
            }
            catch (UnauthorizedAccessException)
            {
            }

            return false;
        }
    }

    private static void Encode(AviMjpegReader reader, string outputMp4Path)
    {
        MediaFoundationInit.EnsureStarted();

        var width = reader.Width;
        var height = reader.Height;
        if ((width & 1) != 0 || (height & 1) != 0)
        {
            throw new NotSupportedException(
                "The NV12 conversion requires even frame dimensions.");
        }

        var attributes = IntPtr.Zero;
        var writer = IntPtr.Zero;
        var videoOutputType = IntPtr.Zero;
        var videoInputType = IntPtr.Zero;
        var audioOutputType = IntPtr.Zero;
        var audioInputType = IntPtr.Zero;
        uint videoStream = unchecked(0xFFFFFFFF);
        uint audioStream = unchecked(0xFFFFFFFF);

        try
        {
            var hr = MfNative.MFCreateAttributes(out attributes, 1);
            ThrowOnError(hr, "MFCreateAttributes");

            SetGuid(attributes, MfGuids.TranscodeContainerType, MfGuids.TranscodeContainerTypeMpeg4);

            hr = MfNative.MFCreateSinkWriterFromURL(outputMp4Path, IntPtr.Zero, attributes, out writer);
            ThrowOnError(hr, "MFCreateSinkWriterFromURL");

            // ---- video stream: NV12 in, H.264 out ----
            MfNative.MFCreateMediaType(out videoOutputType);
            SetGuid(videoOutputType, MfGuids.MajorType, MfGuids.MediaTypeVideo);
            SetGuid(videoOutputType, MfGuids.SubType, MfGuids.VideoFormatH264);
            SetUint64(videoOutputType, MfGuids.FrameSize, Pack64(width, height));
            SetUint64(videoOutputType, MfGuids.FrameRate, Pack64(reader.Fps, 1));
            SetUint64(videoOutputType, MfGuids.PixelAspectRatio, Pack64(1, 1));
            SetUint32(videoOutputType, MfGuids.InterlaceMode, MfConstants.VideoInterlaceProgressive);
            SetUint32(videoOutputType, MfGuids.AvgBitRate, VideoBitRate);

            var addStream = ComVtable.GetMethod<SinkWriterAddStreamDelegate>(writer, 3);
            ThrowOnError(addStream(writer, videoOutputType, out videoStream), "SinkWriter.AddStream(video)");

            MfNative.MFCreateMediaType(out videoInputType);
            SetGuid(videoInputType, MfGuids.MajorType, MfGuids.MediaTypeVideo);
            SetGuid(videoInputType, MfGuids.SubType, MfGuids.VideoFormatNv12);
            SetUint64(videoInputType, MfGuids.FrameSize, Pack64(width, height));
            SetUint64(videoInputType, MfGuids.FrameRate, Pack64(reader.Fps, 1));
            SetUint32(videoInputType, MfGuids.InterlaceMode, MfConstants.VideoInterlaceProgressive);
            SetUint32(videoInputType, MfGuids.AllSamplesIndependent, 1);

            var setInput = ComVtable.GetMethod<SinkWriterSetInputMediaTypeDelegate>(writer, 4);
            ThrowOnError(setInput(writer, videoStream, videoInputType, IntPtr.Zero), "SinkWriter.SetInputMediaType(video)");

            // ---- audio stream: PCM sine in, AAC out ----
            MfNative.MFCreateMediaType(out audioOutputType);
            SetGuid(audioOutputType, MfGuids.MajorType, MfGuids.MediaTypeAudio);
            SetGuid(audioOutputType, MfGuids.SubType, MfGuids.AudioFormatAac);
            SetUint32(audioOutputType, MfGuids.AudioSamplesPerSecond, AudioSamplesPerSecond);
            SetUint32(audioOutputType, MfGuids.AudioNumChannels, AudioChannels);
            SetUint32(audioOutputType, MfGuids.AudioBitsPerSample, AudioBitsPerSample);
            SetUint32(audioOutputType, MfGuids.AudioAvgBytesPerSecond, AudioBitRate / 8);

            ThrowOnError(addStream(writer, audioOutputType, out audioStream), "SinkWriter.AddStream(audio)");

            MfNative.MFCreateMediaType(out audioInputType);
            SetGuid(audioInputType, MfGuids.MajorType, MfGuids.MediaTypeAudio);
            SetGuid(audioInputType, MfGuids.SubType, MfGuids.AudioFormatPcm);
            SetUint32(audioInputType, MfGuids.AudioSamplesPerSecond, AudioSamplesPerSecond);
            SetUint32(audioInputType, MfGuids.AudioNumChannels, AudioChannels);
            SetUint32(audioInputType, MfGuids.AudioBitsPerSample, AudioBitsPerSample);
            SetUint32(audioInputType, MfGuids.AudioBlockAlignment, AudioChannels * AudioBitsPerSample / 8);
            SetUint32(audioInputType, MfGuids.AudioAvgBytesPerSecond, AudioSamplesPerSecond * AudioChannels * AudioBitsPerSample / 8);
            SetUint32(audioInputType, MfGuids.AllSamplesIndependent, 1);
            SetUint32(audioInputType, MfGuids.FixedSizeSamples, 1);
            SetUint32(audioInputType, MfGuids.SampleSize, AudioChannels * AudioBitsPerSample / 8);

            ThrowOnError(setInput(writer, audioStream, audioInputType, IntPtr.Zero), "SinkWriter.SetInputMediaType(audio)");

            var beginWriting = ComVtable.GetMethod<SinkWriterBeginWritingDelegate>(writer, 5);
            ThrowOnError(beginWriting(writer), "SinkWriter.BeginWriting");

            WriteVideoFrames(reader, writer, videoStream, width, height);
            WriteAudioTrack(reader, writer, audioStream);

            var endOfSegment = ComVtable.GetMethod<SinkWriterNotifyEndOfSegmentDelegate>(writer, 9);
            endOfSegment(writer, videoStream);
            endOfSegment(writer, audioStream);

            var finalize = ComVtable.GetMethod<SinkWriterFinalizeDelegate>(writer, 11);
            ThrowOnError(finalize(writer), "SinkWriter.Finalize");
        }
        finally
        {
            ComVtable.Release(ref audioInputType);
            ComVtable.Release(ref audioOutputType);
            ComVtable.Release(ref videoInputType);
            ComVtable.Release(ref videoOutputType);
            ComVtable.Release(ref writer);
            ComVtable.Release(ref attributes);
        }
    }

    private static void WriteVideoFrames(
        AviMjpegReader reader,
        IntPtr writer,
        uint streamIndex,
        int width,
        int height)
    {
        var writeSample = ComVtable.GetMethod<SinkWriterWriteSampleDelegate>(writer, 6);
        var frameDuration = 10_000_000L / reader.Fps;

        for (var frame = 0; frame < reader.FrameCount; frame++)
        {
            var jpeg = reader.ReadFrameJpeg(frame);
            var nv12 = DecodeToNv12(jpeg, width, height);

            var sample = IntPtr.Zero;
            var buffer = IntPtr.Zero;
            try
            {
                MfNative.MFCreateSample(out sample);
                MfNative.MFCreateMemoryBuffer((uint)nv12.Length, out buffer);

                var lockBuffer = ComVtable.GetMethod<MediaBufferLockDelegate>(buffer, 3);
                var unlockBuffer = ComVtable.GetMethod<MediaBufferUnlockDelegate>(buffer, 4);
                var setCurrentLength = ComVtable.GetMethod<MediaBufferSetCurrentLengthDelegate>(buffer, 6);

                ThrowOnError(lockBuffer(buffer, out var destination, out _, out _), "MediaBuffer.Lock");
                Marshal.Copy(nv12, 0, destination, nv12.Length);
                ThrowOnError(unlockBuffer(buffer), "MediaBuffer.Unlock");
                ThrowOnError(setCurrentLength(buffer, (uint)nv12.Length), "MediaBuffer.SetCurrentLength");

                var addBuffer = ComVtable.GetMethod<SampleAddBufferDelegate>(sample, 42);
                var setSampleTime = ComVtable.GetMethod<SampleSetSampleTimeDelegate>(sample, 36);
                var setSampleDuration = ComVtable.GetMethod<SampleSetSampleDurationDelegate>(sample, 38);

                ThrowOnError(addBuffer(sample, buffer), "Sample.AddBuffer");
                ThrowOnError(setSampleTime(sample, frame * frameDuration), "Sample.SetSampleTime");
                ThrowOnError(setSampleDuration(sample, frameDuration), "Sample.SetSampleDuration");

                ThrowOnError(writeSample(writer, streamIndex, sample), "SinkWriter.WriteSample(video)");
            }
            finally
            {
                ComVtable.Release(ref buffer);
                ComVtable.Release(ref sample);
            }
        }
    }

    private static void WriteAudioTrack(AviMjpegReader reader, IntPtr writer, uint streamIndex)
    {
        var writeSample = ComVtable.GetMethod<SinkWriterWriteSampleDelegate>(writer, 6);

        var totalSamples = (long)reader.FrameCount * AudioSamplesPerSecond / reader.Fps;
        var bytesPerSample = AudioChannels * AudioBitsPerSample / 8;
        var blockAlign = AudioChannels * bytesPerSample;

        var generated = 0L;
        var chunk = new byte[AudioChunkSamples * bytesPerSample];

        while (generated < totalSamples)
        {
            var count = (int)Math.Min(AudioChunkSamples, totalSamples - generated);
            for (var i = 0; i < count; i++)
            {
                var value = (short)Math.Round(
                    Math.Sin(2.0 * Math.PI * SineFrequency * (generated + i) / AudioSamplesPerSecond)
                    * 0.3 * short.MaxValue);
                var offset = i * bytesPerSample;
                chunk[offset] = (byte)(value & 0xFF);
                chunk[offset + 1] = (byte)((value >> 8) & 0xFF);
            }

            var byteLength = count * blockAlign;
            var sample = IntPtr.Zero;
            var buffer = IntPtr.Zero;
            try
            {
                MfNative.MFCreateSample(out sample);
                MfNative.MFCreateMemoryBuffer((uint)byteLength, out buffer);

                var lockBuffer = ComVtable.GetMethod<MediaBufferLockDelegate>(buffer, 3);
                var unlockBuffer = ComVtable.GetMethod<MediaBufferUnlockDelegate>(buffer, 4);
                var setCurrentLength = ComVtable.GetMethod<MediaBufferSetCurrentLengthDelegate>(buffer, 6);

                ThrowOnError(lockBuffer(buffer, out var destination, out _, out _), "MediaBuffer.Lock");
                Marshal.Copy(chunk, 0, destination, byteLength);
                ThrowOnError(unlockBuffer(buffer), "MediaBuffer.Unlock");
                ThrowOnError(setCurrentLength(buffer, (uint)byteLength), "MediaBuffer.SetCurrentLength");

                var addBuffer = ComVtable.GetMethod<SampleAddBufferDelegate>(sample, 42);
                var setSampleTime = ComVtable.GetMethod<SampleSetSampleTimeDelegate>(sample, 36);
                var setSampleDuration = ComVtable.GetMethod<SampleSetSampleDurationDelegate>(sample, 38);

                var time100ns = generated * 10_000_000L / AudioSamplesPerSecond;
                var duration100ns = count * 10_000_000L / AudioSamplesPerSecond;

                ThrowOnError(addBuffer(sample, buffer), "Sample.AddBuffer");
                ThrowOnError(setSampleTime(sample, time100ns), "Sample.SetSampleTime");
                ThrowOnError(setSampleDuration(sample, duration100ns), "Sample.SetSampleDuration");

                ThrowOnError(writeSample(writer, streamIndex, sample), "SinkWriter.WriteSample(audio)");
            }
            finally
            {
                ComVtable.Release(ref buffer);
                ComVtable.Release(ref sample);
            }

            generated += count;
        }
    }

    /// <summary>
    /// Decodes one JPEG frame to packed NV12 (BT.601 limited-range integer
    /// approximation; chroma subsampled 2x2).
    /// </summary>
    private static byte[] DecodeToNv12(byte[] jpeg, int width, int height)
    {
        using var source = new MemoryStream(jpeg);
        var decoder = new JpegBitmapDecoder(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];

        if (frame.PixelWidth != width || frame.PixelHeight != height)
        {
            throw new IOException(
                "AVI frame dimensions do not match the AVI header metadata.");
        }

        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
        var bgra = new byte[width * height * 4];
        converted.CopyPixels(bgra, width * 4, 0);

        var nv12 = new byte[width * height * 3 / 2];
        var yPlane = 0;
        var uvPlane = width * height;

        for (var y = 0; y < height; y++)
        {
            var rowStart = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var p = rowStart + x * 4;
                var b = bgra[p];
                var g = bgra[p + 1];
                var r = bgra[p + 2];

                var luma = ((66 * r + 129 * g + 25 * b + 128) >> 8) + 16;
                nv12[yPlane + y * width + x] = (byte)Math.Clamp(luma, 0, 255);

                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var chromaU = ((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128;
                    var chromaV = ((112 * r - 94 * g - 18 * b + 128) >> 8) + 128;
                    var uvIndex = uvPlane + (y / 2) * width + x;
                    nv12[uvIndex] = (byte)Math.Clamp(chromaU, 0, 255);
                    nv12[uvIndex + 1] = (byte)Math.Clamp(chromaV, 0, 255);
                }
            }
        }

        return nv12;
    }

    private static void SetGuid(IntPtr attributes, in Guid key, in Guid value)
    {
        var setGuid = ComVtable.GetMethod<AttributesSetGuidDelegate>(attributes, 24);
        var k = key;
        var v = value;
        ThrowOnError(setGuid(attributes, ref k, ref v), "Attributes.SetGUID");
    }

    private static void SetUint32(IntPtr attributes, in Guid key, uint value)
    {
        var setUint32 = ComVtable.GetMethod<AttributesSetUint32Delegate>(attributes, 21);
        var k = key;
        ThrowOnError(setUint32(attributes, ref k, value), "Attributes.SetUINT32");
    }

    private static void SetUint64(IntPtr attributes, in Guid key, ulong value)
    {
        var setUint64 = ComVtable.GetMethod<AttributesSetUint64Delegate>(attributes, 22);
        var k = key;
        ThrowOnError(setUint64(attributes, ref k, value), "Attributes.SetUINT64");
    }

    private static ulong Pack64(int high, int low)
        => ((ulong)(uint)high << 32) | (uint)low;

    private static void ThrowOnError(int hr, string operation)
    {
        if (Hresult.Failed(hr))
        {
            throw new InvalidOperationException(
                $"{operation} failed with HRESULT {Hresult.Format(hr)}.");
        }
    }

    private static string Describe(Exception exception)
    {
        if (exception is InvalidOperationException && exception.Message.Contains("HRESULT", StringComparison.Ordinal))
        {
            return exception.Message;
        }

        return $"MF encode failed: {exception.GetType().Name}";
    }
}
