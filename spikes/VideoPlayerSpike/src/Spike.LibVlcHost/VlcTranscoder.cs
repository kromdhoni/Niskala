using System.IO;
using LibVLCSharp.Shared;

namespace Spike.LibVlcHost;

/// <summary>
/// Prepares a small MP4 by transcoding a plaintext AVI through libVLC's sout
/// chain. This is a media-preparation helper only (the spike explicitly allows a
/// plaintext source inside the media directory); encrypted playback never uses it.
/// </summary>
public static class VlcTranscoder
{
    private const int TimeoutSeconds = 120;

    // VideoLAN.LibVLC.Windows 3.0.21 ships an ffmpeg build without encoders
    // ("cannot find encoder H264"), so the only H.264 encoder in the package is
    // the 10-bit x264 plug-in. It requires an explicit high10/high422/high444
    // profile; high10 keeps 4:2:0 output and the mp4 muxer tags it as H.264.
    private const string TranscodeChain =
        "#transcode{vcodec=h264,venc=x26410b{profile=high10},vb=1500,acodec=mp4a,ab=128,channels=2,samplerate=44100}" +
        ":std{access=file,mux=mp4,dst=";

    /// <summary>
    /// Transcodes <paramref name="inputAviPath"/> to H.264/AAC MP4. Returns
    /// <c>false</c> and a short, path-free reason instead of throwing.
    /// </summary>
    public static bool TryTranscode(string inputAviPath, string outputMp4Path, out string error)
    {
        error = string.Empty;

        try
        {
            if (string.IsNullOrWhiteSpace(inputAviPath) || string.IsNullOrWhiteSpace(outputMp4Path))
            {
                error = "An input and output path are required.";
                return false;
            }

            if (!File.Exists(inputAviPath))
            {
                error = "The transcode input file was not found.";
                return false;
            }

            var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputMp4Path));
            if (!string.IsNullOrEmpty(outputDirectory) && !Directory.Exists(outputDirectory))
            {
                error = "The transcode output directory does not exist.";
                return false;
            }

            try
            {
                if (File.Exists(outputMp4Path))
                {
                    File.Delete(outputMp4Path);
                }
            }
            catch (Exception exception)
            {
                error = "The existing transcode output could not be replaced (" +
                    exception.GetType().Name + ").";
                return false;
            }

            VlcNative.EnsureInitialized();

            // The sout chain value runs to the closing brace, so an absolute path
            // containing spaces is valid without MRL quoting. Forward slashes keep
            // the option identical under Windows paths and file URIs.
            var destination = Path.GetFullPath(outputMp4Path).Replace('\\', '/');
            var sout = TranscodeChain + destination + "}";

            return RunTranscode(inputAviPath, sout, outputMp4Path, out error);
        }
        catch (Exception exception)
        {
            error = "The transcode failed (" + exception.GetType().Name + ").";
            return false;
        }
    }

    private static bool RunTranscode(
        string inputAviPath,
        string sout,
        string outputMp4Path,
        out string error)
    {
        error = string.Empty;
        string? playbackError = null;

        using var completed = new ManualResetEventSlim(false);

        void OnCompleted(object? sender, EventArgs e) => completed.Set();
        void OnEncounteredError(object? sender, EventArgs e)
        {
            playbackError = "libVLC reported an error while transcoding.";
            completed.Set();
        }

        using var libVlc = new LibVLC("--no-video-title-show");
        using var media = new Media(libVlc, inputAviPath);
        media.AddOption(":sout=" + sout);
        media.AddOption(":sout-keep");

        using var player = new MediaPlayer(libVlc);
        player.EndReached += OnCompleted;
        player.Stopped += OnCompleted;
        player.EncounteredError += OnEncounteredError;

        try
        {
            if (!player.Play(media))
            {
                error = "libVLC could not start transcoding.";
                return false;
            }

            if (!completed.Wait(TimeSpan.FromSeconds(TimeoutSeconds)))
            {
                error = "Transcoding timed out after " + TimeoutSeconds + " seconds.";
                return false;
            }
        }
        catch (Exception exception)
        {
            error = "The transcode failed (" + exception.GetType().Name + ").";
            return false;
        }
        finally
        {
            try
            {
                player.Stop();
            }
            catch (Exception)
            {
                // Finalizing an already-stopped transcode must not mask the result.
            }

            player.EndReached -= OnCompleted;
            player.Stopped -= OnCompleted;
            player.EncounteredError -= OnEncounteredError;
        }

        if (playbackError is not null)
        {
            error = playbackError;
            return false;
        }

        try
        {
            var output = new FileInfo(outputMp4Path);
            if (!output.Exists || output.Length < 12)
            {
                error = "The transcode produced no usable output file.";
                return false;
            }

            Span<byte> header = stackalloc byte[12];
            using (var stream = new FileStream(
                outputMp4Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Read(header) != header.Length)
                {
                    error = "The transcode produced a truncated MP4 file.";
                    return false;
                }
            }

            // The mp4 muxer writes an ftyp box first. Its absence means the sout
            // chain failed (for example, no encoder) even though libVLC reported
            // end-of-stream instead of an explicit error.
            if (header[4] != (byte)'f' || header[5] != (byte)'t' ||
                header[6] != (byte)'y' || header[7] != (byte)'p')
            {
                error = "The transcode produced an invalid MP4 container.";
                return false;
            }
        }
        catch (Exception exception)
        {
            error = "The transcode output could not be verified (" +
                exception.GetType().Name + ").";
            return false;
        }

        return true;
    }
}
