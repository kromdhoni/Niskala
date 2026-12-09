using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Spike.Core;
using Spike.LibVlcHost;
using Spike.MediaFoundation;

namespace SpikeRunner;

public sealed record MediaEntry(
    string Key,
    string PlainPath,
    string ContainerPath,
    string CanaryHex,
    string VaultId,
    string ObjectId,
    string DekHex,
    long PlainBytes,
    long ContainerBytes,
    string PlainSha256);

public sealed record MediaManifest(Dictionary<string, MediaEntry> Items);

/// <summary>
/// Prepares (idempotently) the spike media set: a large AVI, a small AVI, and a
/// phone-profile MP4 (H.264+AAC), each encrypted into a chunked container. The
/// plaintext stays inside the media directory and is excluded from scans.
/// </summary>
public static class MediaPrep
{
    public const int AskUserExitCode = 3;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static MediaManifest Prepare(string mediaDir, long largeBytes, TextWriter log)
    {
        Directory.CreateDirectory(mediaDir);
        var manifest = Load(mediaDir);

        // Entries persisted from an earlier (pre-canary) prep run may lack a
        // canary hex; the scanner refuses an empty one, so backfill a fresh
        // pattern. Scan results for such entries honestly report "not found".
        foreach (var key in manifest.Items.Keys.Where(k => string.IsNullOrEmpty(manifest.Items[k].CanaryHex)).ToList())
        {
            var old = manifest.Items[key];
            manifest.Items[key] = old with { CanaryHex = Convert.ToHexString(Canary.CreatePattern()) };
        }

        EnsureAvi(manifest, mediaDir, "small", 320, 240, 10, 512 * 1024, log);
        EnsurePhoneMp4(manifest, mediaDir, log);
        EnsureAvi(manifest, mediaDir, "large", 640, 360, 10, largeBytes, log);

        Save(mediaDir, manifest);
        return manifest;
    }

    public static MediaManifest Load(string mediaDir)
    {
        var path = Path.Combine(mediaDir, "media-manifest.json");
        if (!File.Exists(path))
        {
            return new MediaManifest(new Dictionary<string, MediaEntry>(StringComparer.OrdinalIgnoreCase));
        }

        var loaded = JsonSerializer.Deserialize<MediaManifest>(File.ReadAllText(path));
        if (loaded?.Items is null)
        {
            // Foreign/older manifest shape: start over (containers are re-encrypted
            // from the plaintext files that already exist).
            return new MediaManifest(new Dictionary<string, MediaEntry>(StringComparer.OrdinalIgnoreCase));
        }

        // Entries persisted from an earlier (pre-canary) prep run may lack a
        // canary hex; the scanner refuses an empty one, so backfill a fresh
        // pattern. Scan results for such entries honestly report "not found".
        foreach (var key in loaded.Items.Keys.Where(k => string.IsNullOrEmpty(loaded.Items[k].CanaryHex)).ToList())
        {
            var old = loaded.Items[key];
            loaded.Items[key] = old with { CanaryHex = Convert.ToHexString(Canary.CreatePattern()) };
        }

        return loaded;
    }

    private static void Save(string mediaDir, MediaManifest manifest)
    {
        var path = Path.Combine(mediaDir, "media-manifest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonOptions));
    }

    private static void EnsureAvi(
        MediaManifest manifest, string mediaDir, string key, int width, int height, int fps, long targetBytes, TextWriter log)
    {
        if (manifest.Items.ContainsKey(key) && File.Exists(manifest.Items[key].ContainerPath))
        {
            log.WriteLine("[prep] " + key + " container exists, reusing");
            return;
        }

        var aviPath = Path.Combine(mediaDir, key + ".avi");
        var canaryHex = ExistingCanary(manifest, key);
        if (!File.Exists(aviPath))
        {
            log.WriteLine("[prep] generating " + key + ".avi (" + targetBytes / (1024 * 1024) + " MiB)...");
            var canary = Canary.CreatePattern();
            var media = new AviMjpegGenerator().Generate(aviPath, width, height, fps, targetBytes, canary);
            canaryHex = Convert.ToHexString(canary);
            log.WriteLine("[prep] " + key + ".avi: " + media.SizeBytes + " bytes, " + media.FrameCount + " frames");
        }

        EncryptEntry(manifest, mediaDir, key, aviPath, canaryHex, log);
    }

    private static string ExistingCanary(MediaManifest manifest, string key)
    {
        return manifest.Items.TryGetValue(key, out var entry) ? entry.CanaryHex : string.Empty;
    }

    private static void EnsurePhoneMp4(MediaManifest manifest, string mediaDir, TextWriter log)
    {
        var existing = ExistingCanary(manifest, "phone-mp4");
        if (manifest.Items.ContainsKey("phone-mp4") && File.Exists(manifest.Items["phone-mp4"].ContainerPath))
        {
            log.WriteLine("[prep] phone-mp4 container exists, reusing");
            return;
        }

        var smallAvi = Path.Combine(mediaDir, "small.avi");
        if (!File.Exists(smallAvi))
        {
            throw new InvalidOperationException("small.avi must exist before transcoding the phone MP4.");
        }

        var mp4Path = Path.Combine(mediaDir, "phone.mp4");
        if (!File.Exists(mp4Path))
        {
            log.WriteLine("[prep] transcoding phone.mp4 (LibVLC first, Sink Writer fallback)...");
            var ok = VlcTranscoder.TryTranscode(smallAvi, mp4Path, out var error);
            if (!ok)
            {
                log.WriteLine("[prep] LibVLC transcode failed: " + error);
                ok = SinkWriterEncoder.TryEncodeMp4H264Aac(smallAvi, mp4Path, out error);
                if (!ok)
                {
                    log.WriteLine("[prep] Sink Writer transcode failed: " + error);
                    log.WriteLine("ASK USER: no available H.264 encoder produced the phone-profile MP4.");
                    Environment.Exit(AskUserExitCode);
                }
            }
        }

        EncryptEntry(manifest, mediaDir, "phone-mp4", mp4Path, existing, log);
    }

    private static void EncryptEntry(
        MediaManifest manifest, string mediaDir, string key, string plainPath, string existingCanary, TextWriter log)
    {
        var containerPath = Path.Combine(mediaDir, key + ".container");
        log.WriteLine("[prep] encrypting " + key + " ...");

        var (identity, dek) = ChunkedEncryptor.CreateIdentity();
        using (var plaintext = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var destination = new FileStream(containerPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            ChunkedEncryptor.Encrypt(plaintext, destination, dek, identity);
        }

        // Recover the canary from the plaintext (COM segment / JUNK) is not
        // trivial; keep a fresh record instead — scans seed it from the manifest.
        var canaryHex = FindCanaryHex(plainPath) ?? string.Empty;

        manifest.Items[key] = new MediaEntry(
            key,
            plainPath,
            containerPath,
            canaryHex,
            identity.VaultId.ToString("D"),
            identity.ObjectId.ToString("D"),
            Convert.ToHexString(dek),
            new FileInfo(plainPath).Length,
            new FileInfo(containerPath).Length,
            Sha256(plainPath));

        log.WriteLine("[prep] " + key + ".container: " + manifest.Items[key].ContainerBytes + " bytes");
    }

    private static string? FindCanaryHex(string aviPath)
    {
        // The generator plants the canary in JUNK chunks; read the first 8 MiB
        // and locate a 64-byte high-entropy segment following a 'JUNK' tag.
        using var stream = new FileStream(aviPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[8];
        var position = 0L;
        var length = stream.Length;
        var buffer = new byte[256];

        while (position + 12 < Math.Min(length, 256L * 1024 * 1024))
        {
            stream.Position = position;
            if (stream.Read(header) != 8)
            {
                break;
            }

            var chunkSize = BitConverter.ToUInt32(header.Slice(4));
            if (header[0] == (byte)'J' && header[1] == (byte)'U' && header[2] == (byte)'N' && header[3] == (byte)'K' && chunkSize >= 64)
            {
                if (stream.Read(buffer, 0, 64) == 64)
                {
                    return Convert.ToHexString(buffer, 0, 64);
                }
            }

            position += 8 + chunkSize + (chunkSize & 1);
        }

        return null;
    }

    private static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
