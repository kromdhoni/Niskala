using System;
using System.IO;
using System.IO.Compression;
using LibVLCSharp.Shared;

namespace Niskala.Media.Streaming;

/// <summary>
/// Kegagalan menyiapkan runtime LibVLC. Pesan aman ditampilkan ke pengguna;
/// detail teknis hanya boleh masuk log lewat <c>SafeLog</c> (tipe exception).
/// </summary>
public sealed class LibVlcRuntimeException : Exception
{
    public LibVlcRuntimeException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Menyiapkan LibVLC dari satu arsip (<c>libvlc.zip</c>) yang dikirim bersama
/// aplikasi. Arsip diekstrak sekali ke folder runtime pengguna, sehingga MSI
/// tidak perlu menyalin ratusan plugin satu per satu. Video tetap diputar
/// in-process dari stream terdekripsi; arsip hanya berisi biner LibVLC.
/// </summary>
public static class LibVlcRuntime
{
    private const string ArchiveFileName = "libvlc.zip";
    private const string MarkerFileName = ".ready";
    private const string RuntimeFolderName = "win-x64";
    private const string MissingArchiveMessage =
        "Paket pemutar video tidak ditemukan. Jalankan ulang installer Niskala.";
    private const string SetupFailedMessage =
        "Pemutar video tidak dapat disiapkan. Periksa ruang disk dan izin folder data, lalu jalankan ulang installer Niskala.";
    private const string InvalidArchiveMessage =
        "Paket pemutar video tidak valid atau rusak. Jalankan ulang installer Niskala.";

    private static readonly object Gate = new();
    private static bool _initialized;

    /// <summary>
    /// Ekstrak arsip bila perlu lalu inisialisasi LibVLC sekali per proses.
    /// Mengembalikan folder yang berisi <c>libvlc.dll</c>.
    /// </summary>
    public static string EnsureInitialized()
    {
        var runtimeDirectory = EnsureExtracted(
            Path.Combine(AppContext.BaseDirectory, ArchiveFileName),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NiskalaData",
                "runtime",
                "libvlc"));

        lock (Gate)
        {
            if (_initialized)
            {
                return runtimeDirectory;
            }

            try
            {
                Core.Initialize(runtimeDirectory);
                _initialized = true;
            }
            catch (Exception error)
            {
                throw new LibVlcRuntimeException(
                    "Pemutar video tidak dapat disiapkan. Jalankan ulang installer Niskala, lalu coba lagi.",
                    error);
            }
        }

        return runtimeDirectory;
    }

    /// <summary>
    /// Ekstrak <paramref name="archivePath"/> ke <paramref name="targetDirectory"/>
    /// bila belum ada atau arsipnya berubah. Idempoten dan aman terhadap zip-slip.
    /// </summary>
    public static string EnsureExtracted(string archivePath, string targetDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);
        targetDirectory = Path.TrimEndingDirectorySeparator(targetDirectory);

        lock (Gate)
        {
            // Staging yatim dari proses yang mati saat ekstraksi dibersihkan
            // saat pemanggilan berikutnya. Hanya folder tua yang disentuh agar
            // staging proses lain yang sedang berjalan tidak terhapus.
            SweepStaleStaging(targetDirectory);

            var archive = new FileInfo(archivePath);
            var runtimeDirectory = Path.Combine(targetDirectory, RuntimeFolderName);
            var runtimeDll = Path.Combine(runtimeDirectory, "libvlc.dll");
            var markerPath = Path.Combine(targetDirectory, MarkerFileName);

            // Runtime yang sudah lengkap tetap dipakai walau arsipnya hilang
            // (mis. dikarantina antivirus): marker ditulis terakhir setelah
            // ekstraksi sukses, jadi keberadaannya bukti runtime utuh.
            if (!archive.Exists)
            {
                if (File.Exists(runtimeDll) && MarkerExists(markerPath))
                {
                    return runtimeDirectory;
                }

                throw new LibVlcRuntimeException(MissingArchiveMessage);
            }

            var stamp = $"{archive.Length}:{archive.LastWriteTimeUtc.Ticks}";
            if (File.Exists(runtimeDll) && MarkerMatches(markerPath, stamp))
            {
                return runtimeDirectory;
            }

            if (File.Exists(targetDirectory))
            {
                throw new LibVlcRuntimeException(SetupFailedMessage);
            }

            var parent = Path.GetDirectoryName(Path.GetFullPath(targetDirectory));
            if (string.IsNullOrEmpty(parent))
            {
                throw new LibVlcRuntimeException(SetupFailedMessage);
            }

            var staging = targetDirectory + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(parent);
                Directory.CreateDirectory(staging);
                ExtractSafely(archivePath, staging);

                if (!File.Exists(Path.Combine(staging, RuntimeFolderName, "libvlc.dll")))
                {
                    throw new LibVlcRuntimeException(InvalidArchiveMessage);
                }

                if (Directory.Exists(targetDirectory))
                {
                    Directory.Delete(targetDirectory, recursive: true);
                }

                Directory.Move(staging, targetDirectory);
                File.WriteAllText(markerPath, stamp);
            }
            catch (InvalidDataException)
            {
                throw new LibVlcRuntimeException(InvalidArchiveMessage);
            }
            catch (Exception error) when (error is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                throw new LibVlcRuntimeException(SetupFailedMessage, error);
            }
            finally
            {
                TryDeleteDirectory(staging);
            }

            return runtimeDirectory;
        }
    }

    private static void ExtractSafely(string archivePath, string destination)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var entry in archive.Entries)
        {
            var fullPath = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new LibVlcRuntimeException(InvalidArchiveMessage);
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(fullPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            entry.ExtractToFile(fullPath, overwrite: true);
        }
    }

    private static bool MarkerMatches(string markerPath, string stamp)
    {
        try
        {
            return File.Exists(markerPath) && File.ReadAllText(markerPath) == stamp;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool MarkerExists(string markerPath)
    {
        try
        {
            return File.Exists(markerPath) && new FileInfo(markerPath).Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void SweepStaleStaging(string targetDirectory)
    {
        try
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(targetDirectory));
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            {
                return;
            }

            var prefix = Path.GetFileName(targetDirectory) + ".tmp-";
            var cutoff = DateTime.UtcNow.AddHours(-1);
            foreach (var stale in Directory.EnumerateDirectories(parent, prefix + "*"))
            {
                if (Directory.GetLastWriteTimeUtc(stale) < cutoff)
                {
                    TryDeleteDirectory(stale);
                }
            }
        }
        catch (IOException)
        {
            // Best-effort: pembersihan tidak boleh menggagalkan pemutaran.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Pembersihan best-effort: staging yang tertinggal akan dicoba lagi
            // pada pemanggilan berikutnya dan tidak pernah dipakai sebagai runtime.
        }
    }
}
