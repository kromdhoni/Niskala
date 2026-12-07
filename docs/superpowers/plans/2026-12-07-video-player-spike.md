# NISKALA Video Player Spike — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membuktikan dengan bukti terukur framework mana (LibVLCSharp vs Media Foundation) yang layak menjadi dasar `Niskala.Media`, dengan pemutaran atas stream terdekripsi AES-256-GCM dan tanpa plaintext bocor ke disk.

**Architecture:** Dua host player (A: LibVLCSharp callbacks; B: MF IMFByteStream kustom) memakai adapter stream terdekripsi yang sama (`DecryptedReadStream` atas kontainer chunked AES-256-GCM). `SpikeRunner` mengorkestrasi matriks 10 skenario sebagai child process, mengukur kebocoran via canary scan + diff direktori + registry, dan menghasilkan `docs/SPIKE_REPORT.md`.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), WPF assemblies (generator JPEG), LibVLCSharp 3.x + VideoLAN.LibVLC.Windows 3.x (NuGet), Media Foundation COM interop (bawaan OS), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-07-video-player-spike-design.md` (executor wajib membaca spec ini + `docs/PRD.md` §5.3/§6.6/§9.1 — plan berargumen dari spec).

## File Structure

```
spikes/VideoPlayerSpike/
  VideoPlayerSpike.sln
  src/Spike.Core/
    ChunkedCryptoOptions.cs        (konstanta format: magic, versi, chunk size, nonce)
    ChunkedEncryptor.cs            (enkripsi chunked + DekUsageGuard + OpenRead + CreateIdentity)
    DecryptedReadStream.cs         (Stream read-only seekable dengan read-ahead + Lock())
    Canary.cs                      (pola canary 64 byte per run)
    LeakScanner.cs                 (scan file: canary + signature; registry MRU)
    DirSnapshot.cs                 (snapshot + diff direktori)
    AviMjpegGenerator.cs           (generator AVI MJPEG via WPF; canary di 'JUNK' + JPEG COM)
    AviMjpegReader.cs              (parser AVI: idx1 → ekstrak frame JPEG)
  src/Spike.LibVlcHost/
    VlcStreamPlayer.cs             (Jalur A: media callbacks atas DecryptedReadStream)
    VlcTranscoder.cs               (prep MP4 attempt 1: transcode libVLC)
  src/Spike.MediaFoundation/
    MediaFoundationInit.cs
    DecryptedByteStream.cs         (Jalur B: CCW IMFByteStream atas DecryptedReadStream)
    MfStreamPlayer.cs              (Jalur B: Source Resolver + MFPlay)
    SinkWriterEncoder.cs           (prep MP4 attempt 2: H.264+AAC via Sink Writer)
  src/SpikeRunner/
    IMediaPlayerHost.cs            (abstraksi runner atas kedua host)
    MediaPlayerHostAdapters.cs
    MediaPrep.cs                   (prep media: generate + encrypt + manifest)
    ScenarioMatrix.cs              (S1–S10)
    Cli.cs                         (prep | matrix | run | report)
    ScanRoots.cs                   (akar scan bawaan + env override)
    Program.cs
  tests/Spike.Tests/               (xUnit; integrasi ditandai [Trait("Category","Integration")])
  artifacts/                       (report.json, log per skenario, diff; media uji di-gitignore)
docs/SPIKE_REPORT.md               (Task 8)
```

## Global Constraints

- .NET 10 (`net10.0-windows`), SDK dipasang **hanya** via `winget install Microsoft.DotNet.SDK.10` (persetujuan sudah diberikan, Opsi A). **Jangan** memasang .NET 11.
- Tidak ada klaim "build berhasil" sebelum `dotnet --list-sdks` menampilkan 10.x.
- AES-256-GCM; chunk **4 MiB**; DEK **32 byte acak per objek**; nonce **12 byte = prefix acak 4 byte ‖ counter 8 byte big-endian**; AAD mengikat **header penuh ‖ chunkIndex**; manifest akhir terautentikasi GCM (PRD §5.3, §9.1).
- Nonce/DEK tidak boleh dipakai ulang: `ChunkedEncryptor` menolak DEK yang fingerprint-nya sudah terpakai in-process; ulang setelah crash = objek baru + DEK baru.
- Buffer read-ahead default **8 MiB**; target penggunaan buffer < **32 MiB** (diukur dan dilaporkan, tidak hard-fail).
- Plaintext media hanya boleh ada di: direktori media uji (dikenali scanner via `NISKALA_SPIKE_MEDIA_DIR`, dikeluarkan dari scan dengan tercatat di `Exclusions`) dan file control-leak skenario S10. Folder lain yang terekan canary = temuan.
- Kode spike **tidak boleh** disalin ke pohon produksi `src/Niskala.*` tanpa evaluasi + persetujuan eksplisit.
- Perubahan sistem di luar repo hanya: instalasi SDK (disetujui), cache NuGet user, file di `%TEMP%`. Tanpa hak admin (ETW hanya bila user memimpin sesi elevated manual).
- Windows 11 mesin referensi ini saja; Windows 10 di luar cakupan.
- Anggaran Jalur B: wajib S1/S2/S5/S6/S8 (media kecil); S3/S4 opsional untuk B; fallback WinRT boleh; interop macet setelah **±2 percobaan fokus** → catat parsial jujur, rekomendasi tetap terbit.
- Rantai MP4 prep: transcode libVLC → Sink Writer (H.264+AAC) → **berhenti dan bertanya**; tanpa unduhan sampel.
- Log/artefak tidak memuat kunci, password, atau path user di luar direktori kerja spike.
- Commit kecil per langkah; pesan konvensional (`feat:`, `test:`, `chore:`, `docs:`).

## Review Focus

| # | Kegagalan yang paling menggigit | Perilaku yang wajar diharapkan | Test yang menahannya |
|---|---|---|---|
| 1 | DEK/nonce dipakai ulang saat re-enkripsi pasca-crash | Enkriptor menolak DEK kedua, bukan diam-diam nonce reuse | Task 2: `Encrypt_SameDekTwice_Throws` |
| 2 | Tamper terpicu sebagai `CryptographicException` mentah yang menembus host | Semua kegagalan autentikasi keluar sebagai `IOException` dari `DecryptedReadStream` | Task 2: `TamperedChunk_ThrowsIOException`, `WrongDek_ThrowsIOException` |
| 3 | Scanner false negative — canary ada tapi tak terdeteksi | Scanner menemukan canary yang ditanam (detector tervalidasi) | Task 3: `Scanner_FindsPlantedCanary`; Task 7: S10 negative control |
| 4 | Playback terus menarik byte setelah `Lock()` | Host menghentikan playback ≤ 5 s, tidak ada read lanjutan | Task 5/6 integration smoke + Task 7 S5 |
| 5 | Nama file media bocor ke registry/log/notifikasi | Scanner memeriksa MRU registry; log tidak memuat path di luar direktori spike | Task 3: `RegistryScan_RunsAndReports`; Task 7: `Logs_ContainNoUserPaths` |

---

### Task 1: Bootstrap — SDK, git, solution

**Files:**
- Create: `.gitignore`, `spikes/VideoPlayerSpike/VideoPlayerSpike.sln`, 5× `.csproj` (Core, LibVlcHost, MediaFoundation, Runner, Tests)

**Interfaces:**
- Consumes: —
- Produces: solusi yang dibangun `dotnet build`; proyek `Spike.Tests` kosong yang lulus `dotnet test`.

- [ ] **Step 1: Verifikasi SDK**

Run: `dotnet --list-sdks`
Expected: menampilkan `10.x`. Bila kosong: `winget install Microsoft.DotNet.SDK.10` (prompt UAC akan muncul — pengguna sudah menyetujui), lalu buka shell baru dan verifikasi lagi. **Jangan lanjut sebelum 10.x terpasang.**

- [ ] **Step 2: git init + .gitignore**

`git init`; `.gitignore` minimal: `bin/`, `obj/`, `.vs/`, `*.user`, `spikes/VideoPlayerSpike/artifacts/` **kecuali** `artifacts/**/*.json` dan `artifacts/**/*.log` (media uji `*.avi`, `*.mp4`, `*.nisk`, `*.etl` di-ignore). Commit semua dokumen yang ada (`docs/`).

- [ ] **Step 3: Scaffold solution**

```powershell
dotnet new sln  -o spikes/VideoPlayerSpike -n VideoPlayerSpike
dotnet new classlib -o spikes/VideoPlayerSpike/src/Spike.Core -f net10.0-windows
# sama untuk: Spike.LibVlcHost, Spike.MediaFoundation, SpikeRunner (console), Spike.Tests (xunit)
```
Semua proyek: `<TargetFramework>net10.0-windows</TargetFramework>`, `Nullable=enable`, `ImplicitUsings=enable`; `Spike.Core` mereferensi框架 WPF via `<UseWPF>true</UseWPF>`; referensi antarproyek: Runner+Tests → Core; LibVlcHost/MediaFoundation → Core; Tests → semuanya.

- [ ] **Step 4: Build + test kosong**

Run: `dotnet build spikes/VideoPlayerSpike && dotnet test spikes/VideoPlayerSpike/tests/Spike.Tests`
Expected: BUILD SUCCESSFUL (klaim build pertama yang sah), tests passed 0.

- [ ] **Step 5: Commit** — `chore: bootstrap spike solution and git repo`

### Task 2: Kontainer kripto chunked + DecryptedReadStream (Spike.Core)

**Files:**
- Create: `src/Spike.Core/ChunkedCryptoOptions.cs`, `ChunkedEncryptor.cs`, `DecryptedReadStream.cs`
- Test: `tests/Spike.Tests/ChunkedCryptoTests.cs`, `DecryptedReadStreamTests.cs`

**Interfaces:**
- Consumes: —
- Produces (dipakai Task 3–8):
```csharp
public readonly record struct ObjectIdentity(Guid VaultId, Guid ObjectId);
public static class ChunkedEncryptor {
    public static void Encrypt(Stream plaintext, Stream destination, byte[] dek, ObjectIdentity identity);
    public static DecryptedReadStream OpenRead(string encryptedFilePath, byte[] dek);
    public static (ObjectIdentity identity, byte[] dek) CreateIdentity(); // DEK 32 byte acak
}
public sealed class DecryptedReadStream : Stream {
    public DecryptedReadStream(Stream encryptedSource, byte[] dek, ObjectIdentity identity, int readAheadBytes = 8*1024*1024);
    public void Lock();            // permanen; sesudah ini Read/Seek/Length/Position → ObjectDisposedException
    public bool IsLocked { get; }
    public event EventHandler? Locked;
}
```

**Format terkunci (wajib persis):** header 66 byte plaintext = magic `"NISPSPIK"`(8) ‖ versi u16BE(2) ‖ chunkSize u32BE(4) ‖ vaultId(16) ‖ objectId(16) ‖ noncePrefix u32BE(4) ‖ totalChunks u64BE(8) ‖ plaintextLength u64BE(8). Per chunk: ciphertext ‖ tag 16B. Nonce chunk = prefix ‖ counter u64BE (mulai 0). AAD chunk = header ‖ chunkIndex u64BE. Manifest (blok terakhir): body = u32 count ‖ per-chunk (u64 cipherLen ‖ SHA-256(ciphertext‖tag) 32B), dienkripsi GCM dengan nonce counter = `totalChunks`, AAD = header ‖ 8×0xFF; disimpan sebagai nonce(12) ‖ u32 bodyLen ‖ ciphertext ‖ tag. Prefix nonce dibuat acak **di dalam** `Encrypt` dan ditulis ke header.

- [ ] **Step 1: Test gagal — roundtrip & aturan keamanan** (nama + asersi):
  - `Encrypt_Decrypt_Roundtrip`: plaintext acak 10 MiB; OpenRead → baca semua → identik.
  - `Encrypt_SameDekTwice_Throws`: `Encrypt` kedua dengan DEK sama → `InvalidOperationException`.
  - `TamperedChunk_ThrowsIOException`: balik 1 byte ciphertext tengah → `IOException` (bukan CryptographicException mentah).
  - `TamperedHeader_ThrowsIOException`: ubah 1 byte header → `IOException`.
  - `TruncatedFile_ThrowsIOException`: potong file → `IOException`.
  - `WrongDek_ThrowsIOException`.
  - `ManifestReorder_ThrowsIOException`: tukar dua blok chunk → `IOException`.
- [ ] **Step 2: Run** — `dotnet test --filter ChunkedCryptoTests` → FAIL (tipe belum ada).
- [ ] **Step 3: Implement** `ChunkedCryptoOptions`, `ChunkedEncryptor` (AesGcm dengan `tagSizeInBytes:16`; guard DEK = HashSet<SHA-256 fingerprint> + lock), manifest ditulis setelah chunk terakhir.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Test gagal — semantik stream**: `SequentialRead_MatchesPlaintext`, `RandomSeek_ReadsCorrectBytes` (≥50 posisi acak lintas chunk), `SmallReads_AcrossChunkBoundary`, `PositionAndLength_Correct`, `ReadPastEnd_Returns0`, `SeekBeyondLength_ThrowsIOException`, `AfterLock_ReadThrowsObjectDisposed`, `AfterLock_IsLockedTrue_and_LockedEventFired`, `ReadAhead_MemoryBounded` (buffer internal ≤ readAheadBytes + 1 chunk).
- [ ] **Step 6: Run** → FAIL; **Step 7: Implement** `DecryptedReadStream` (chunk di-dekripsi on-demand saat seek mengganti indeks; read-ahead buffer antrean chunk terdekripsi); **Step 8: Run** → PASS.
- [ ] **Step 9: Commit** — `feat: chunked AES-256-GCM container with seekable decrypted stream`

### Task 3: Canary + LeakScanner + snapshot/diff (Spike.Core)

**Files:**
- Create: `src/Spike.Core/Canary.cs`, `LeakScanner.cs`, `DirSnapshot.cs`, `ScanRoots.cs`
- Test: `tests/Spike.Tests/LeakScannerTests.cs`

**Interfaces:**
- Consumes: —
- Produces (dipakai Task 7):
```csharp
public static class Canary { public static byte[] CreatePattern(); } // 64 byte unik per run
public enum ScanRootKind { FileSystem, Registry }
public sealed record ScanRoot(ScanRootKind Kind, string Path);
public sealed record ScanFinding(string Root, string Kind, string Detail); // "Canary"|"Signature:JPEG"|"Signature:RIFF"|"Signature:FTYP"|"Registry"|"NewFile"|"ModifiedFile"
public sealed record ScanReport(DateTime StartedUtc, DateTime FinishedUtc, string[] Roots, ScanFinding[] Findings, string[] Exclusions);
public sealed class LeakScanner {
    public LeakScanner(IReadOnlyList<ScanRoot> roots, byte[] canary, string mediaFileName, IReadOnlyList<string> excludedPaths);
    public ScanReport Scan();   // file: pola canary + JPEG SOI FFD8FF / "RIFF" / "ftyp" di lokasi tak terduga; registry: nama file media (UTF-16 & ASCII) di RecentDocs + MuiCache
}
public sealed class WatcherSession : IDisposable {   // FileSystemWrapper live (spec §4.4): mencatat Created/Changed/Renamed/Delete di akar scan selama skenario
    public WatcherSession(IReadOnlyList<ScanRoot> fileRoots, IReadOnlyList<string> excludePaths);
    public IReadOnlyList<string> Events { get; }      // "time | root-relative-path | change-kind"
}
public sealed record DirEntry(string RelativePath, long Length, string Sha256);
public sealed record DirSnapshot(IReadOnlyList<DirEntry> Entries);
public static class DirSnapshotter { public static DirSnapshot Snapshot(string root); }
public static class DirDiff { public static IReadOnlyList<ScanFinding> Compare(DirSnapshot before, DirSnapshot after, string root); }
```
Akar scan bawaan (`ScanRoots.Default(mediaDir)`): `%TEMP%`, `%LOCALAPPDATA%\Temp`, direktori kerja spike, `%APPDATA%\vlc`, `%LOCALAPPDATA%\vlc`, `%LOCALAPPDATA%\CrashDumps` + `FileSystem` `mediaDir` yang dikecualikan dengan tercatat, + `Registry` dua kunci di atas.

- [ ] **Step 1: Test gagal** — `CreatePattern_64UniqueBytes`; `Scanner_FindsPlantedCanary` (tulis file berisi canary di temp root uji → temuan "Canary"); `Scanner_FindsJpegSignature`; `Scanner_RespectsExclusions` (folder dikecualikan tidak memicu temuan, muncul di `Exclusions`); `SnapshotDiff_DetectsAddAndModify`; `WatcherSession_RecordsFileEvents` (watcher di dir uji, tulis 1 file → ≥1 event terekam); `RegistryScan_RunsAndReports` (jalankan, tanpa asersi temuan — asersi report valid & tidak melempar).
- [ ] **Step 2: Run** → FAIL; **Step 3: Implement** (pencarian byte multithread per file, batas ukuran file scan 512 MiB — lebih besar dicatat "skipped-too-large"); **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** — `feat: canary leakage scanner with dir diff and registry probe`

### Task 4: Generator media AVI MJPEG + reader (Spike.Core)

**Files:**
- Create: `src/Spike.Core/AviMjpegGenerator.cs`, `AviMjpegReader.cs`
- Test: `tests/Spike.Tests/AviMediaTests.cs`

**Interfaces:**
- Consumes: `Canary.CreatePattern()` (Task 3).
- Produces (dipakai Task 5, 6, 7):
```csharp
public sealed record GeneratedMedia(string PlaintextPath, long SizeBytes, int FrameCount, int Width, int Height, int Fps, byte[] CanaryPattern);
public sealed class AviMjpegGenerator {
    public GeneratedMedia Generate(string outputPath, int width, int height, int fps, long targetBytes, byte[] canaryPattern);
}
public sealed class AviMjpegReader {
    public AviMjpegReader(string path);
    public int FrameCount { get; } public int Width { get; } public int Height { get; } public int Fps { get; }
    public byte[] ReadFrameJpeg(int frameIndex);
}
```
Konten frame (agar konfirmasi visual bermakna): nomor frame + bilah bergerak + warna berubah per detik, dirender via WPF `RenderTargetBitmap` → `JpegBitmapEncoder`; canary disisipkan sebagai segmen JPEG COM tiap 30 frame dan di chunk `'JUNK'` AVI tiap 8 MB. Struktur: `RIFF(AVI )` – `hdrl`(avih/strl/strh/strf MJPG) – `movi`(00dc + JUNK) – `idx1`.

- [ ] **Step 1: Test gagal** — `Generate_Small_FileValid` (640×360, 10 fps, ~2 MiB): file ada, `RIFF....AVI ` di awal; `Reader_MatchesRequestedCount` (FrameCount/Fps/ukuran); `ReadFrameJpeg_HasJpegMagic` (FFD8FF); `Canary_PresentInFile`; `DecodesFrame0_AtDeclaredSize` (`JpegBitmapDecoder` → ukuran pixel = width×height).
- [ ] **Step 2: Run** → FAIL; **Step 3: Implement**; **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** — `feat: synthetic AVI/MJPEG media generator with canary embedding`

### Task 5: Jalur A — LibVLC host + transcoder

**Files:**
- Create: `src/Spike.LibVlcHost/VlcStreamPlayer.cs`, `VlcTranscoder.cs`
- Modify: `src/Spike.LibVlcHost/*.csproj` (paket)
- Test: `tests/Spike.Tests/VlcBridgeTests.cs`, `VlcIntegrationTests.cs`

**Interfaces:**
- Consumes: `DecryptedReadStream` (Task 2), `AviMjpegGenerator`+`AviMjpegReader` (Task 4).
- Produces (dipakai Task 7):
```csharp
public sealed class VlcStreamPlayer : IDisposable {
    public VlcStreamPlayer(DecryptedReadStream stream);
    public event Action? PlaybackStarted; public event Action? PlaybackStopped; // juga error/EOF
    public TimeSpan Position { get; } public bool IsPlaying { get; }
    public void Play(IntPtr hwnd); public void Pause(); public void Resume(); public void Stop();
}
public static class VlcTranscoder {
    public static bool TryTranscode(string inputAviPath, string outputMp4Path, out string error); // sout #transcode{vcodec=h264}:std{...mp4}, tanpa akses file lain
}
```
NuGet (catat versi persis yang terpasang di csproj): `LibVLCSharp` **[3.9.0, 4.0.0)**, `VideoLAN.LibVLC.Windows` **[3.0.21, 4.0.0)**. Media dibuat via callbacks LibVLCSharp 3.x (read/seek/close; ukuran stream dari seek-to-end sesuai API versi terpasang) — detail overload diserahkan ke builder (spec §12). Setelah `stream.Lock()` → `ObjectDisposedException` di callback → panggil `Stop()` + `PlaybackStopped` (Review Focus #4).

- [ ] **Step 1: Test gagal (unit, tanpa native)** — `Bridge_SeeksMapToStreamPositions`: callback bridge (kelas internal `VlcCallbackBridge`) dengan stream uji palsu → posisi read/seek yang diteruskan benar; `Bridge_AfterLock_StopsServing`.
- [ ] **Step 2: Run** → FAIL; **Step 3: Implement** bridge + player + paket; **Step 4: Run** → PASS.
- [ ] **Step 5: Integration smoke** `[Trait("Category","Integration")]`:
  - `Transcode_SmallAvi_ProducesMp4`: AVI kecil (Task 4) → `TryTranscode` true, file ada, mulai `....ftyp`.
  - `Player_PlaysEncryptedAvi_NoPlaintextFileCreated`: `DecryptedReadStream` atas AVI terenkripsi (Task 2 + 4) → `Play(hwnd)` (window 320×240) → `PlaybackStarted` ≤ 10 s, `Position` maju ≥ 1 s dalam 5 s.
- [ ] **Step 6: Run** `dotnet test --filter "Category=Integration"` → PASS (mesin referensi ini). **Step 7: Commit** — `feat: libvlc callbacks player over decrypted stream`

### Task 6: Jalur B — Media Foundation host + Sink Writer

**Files:**
- Create: `src/Spike.MediaFoundation/MediaFoundationInit.cs`, `DecryptedByteStream.cs`, `MfStreamPlayer.cs`, `SinkWriterEncoder.cs`
- Test: `tests/Spike.Tests/MfByteStreamTests.cs`, `MfIntegrationTests.cs`

**Interfaces:**
- Consumes: `DecryptedReadStream` (Task 2), `AviMjpegReader` (Task 4).
- Produces (dipakai Task 7):
```csharp
public static class MediaFoundationInit { public static void EnsureStarted(); }
public sealed class DecryptedByteStream : IDisposable {   // CCW: [ComVisible] class mengimplementasikan interface IMFByteStream (IID a3fcc7d7-5b64-4ae4-a6ba-750c9bd7b479)
    public DecryptedByteStream(DecryptedReadStream inner);
    internal IntPtr Unknown { get; }   // IUnknown* untuk Source Resolver
}
public sealed class MfStreamPlayer : IDisposable {
    public MfStreamPlayer(DecryptedReadStream stream);
    public event Action? PlaybackStarted; public event Action? PlaybackStopped;
    public TimeSpan Position { get; } public bool IsPlaying { get; }
    public void Play(IntPtr hwnd); public void Pause(); public void Resume(); public void Stop();
}
public static class SinkWriterEncoder {
    public static bool TryEncodeMp4H264Aac(string inputAviPath, string outputMp4Path, out string error); // video H.264 + audio AAC dari PCM sine 44100 Hz; frame dari AviMjpegReader
}
```
Alur play: `MFStartup` → `MFCreateSourceResolver.CreateObjectFromByteStream(Unknown, url="spike://niskala/test", MF_RESOLUTION_MEDIASOURCE)` → `IMFMediaSource` → MFPlay (`MFCreateMediaPlayer`, `CreateMediaItemFromObject`) dengan HWND. **Anggaran (spec §6): interop IMFByteStream/CCW macet setelah ±2 percobaan fokus → stop, catat parsial jujur di Task 8, lanjut.**

- [ ] **Step 1: Test gagal (unit)** — `ByteStream_ReadSeekSemantics_MatchInnerStream` (GetCapabilities/Read/Seek/GetLength/GetCurrentPosition vs `DecryptedReadStream` memakai instans langsung, tanpa MF); `ByteStream_AfterLock_ReadFails`.
- [ ] **Step 2: Run** → FAIL; **Step 3: Implement** interface COM + wrapper; **Step 4: Run** → PASS.
- [ ] **Step 5: Integration smoke** `[Trait("Category","Integration")]`:
  - `SinkWriter_EncodesSmallAvi_ToH264AacMp4`: MP4 hasil ada, `ftyp`, ukuran > AVI/4; (deskriptor 2 stream via source resolve — smoke).
  - `MfPlayer_PlaysEncryptedMp4_NoPlaintextFileCreated`: seperti Task 5 smoke.
  - Bila interop macet sesuai anggaran: tandai test `[Skip]` **dengan alasan eksplisit di nama/atribut** dan catat — ini hasil parsial yang sah.
- [ ] **Step 6: Run** integration → PASS atau Skip-beralasan. **Step 7: Commit** — `feat: media foundation bytestream player and sink writer encoder`

### Task 7: SpikeRunner — matriks skenario & artefak

**Files:**
- Create: `src/SpikeRunner/IMediaPlayerHost.cs`, `MediaPlayerHostAdapters.cs`, `MediaPrep.cs`, `ScenarioMatrix.cs`, `Cli.cs`, `Program.cs`
- Test: `tests/Spike.Tests/RunnerTests.cs`

**Interfaces:**
- Consumes: semua task sebelumnya.
- Produces (dipakai Task 8):
```csharp
public interface IMediaPlayerHost : IDisposable {
    event Action? PlaybackStarted; event Action? PlaybackStopped;
    TimeSpan Position { get; } bool IsPlaying { get; }
    void Play(IntPtr hwnd); void Pause(); void Resume(); void Stop();
}
// CLI: SpikeRunner prep --media-dir <dir> [--large-bytes 2147483648]
//      SpikeRunner matrix --media-dir <dir> --artifacts <dir> --frameworks A,B [--scenarios S1..S10]
//      SpikeRunner run --framework A|B --scenario Sx --media-dir <dir> --artifacts <dir>   (dipanggil sebagai child)
//      SpikeRunner report --artifacts <dir>
```
`prep`: AVI besar (default 2 GiB) + MP4 ponsel (rantai disetujui: `VlcTranscoder.TryTranscode` → `SinkWriterEncoder.TryEncodeMp4H264Aac` → gagal keduanya: exit code 3 + pesan "ASK USER") → enkripsi keduanya via `ChunkedEncryptor` (DEK+identity baru) → `artifacts/media-manifest.json` (path, sha256, canary hex, identity) — **file plaintext tetap di media-dir** (dikecualikan dari scan, tercatat). Skenario (spec §5): S1 cold start; S2 play/pause/stop×3; S3 seek acak×20 (AVI besar); S4 file besar (sample memori tiap 500 ms, target buffer < 32 MiB — dilaporkan, tidak hard-fail); S5 lock di detik ke-2 → `PlaybackStopped` ≤ 5 s; S6 flip 1 byte ciphertext salinan → `IOException` tertangani, proses hidup; S7 korupsi terstruktur ×10 pada plaintext (truncasi header, idx1/mdat/stco rusak, payload acak) → re-enkripsi tiap varian dengan DEK **baru** → hasil crash/no-crash direkam (exit code child); S8 probe format (MP4 H.264+AAC, AVI MJPEG, 1 MP4 rusak); S9 throughput dekripsi berurutan (MB/s) vs bitrate; S10 control-leak: tulis plaintext kecil ke `%TEMP%\niskala-spike-control-leak.bin` → scan **harus** menemukan canary → PASS hanya bila ketemu → hapus file. Setiap run: snapshot akar sebelum/sesudah + `LeakScanner.Scan()` + sampel `PrivateMemorySize64` → `<scenario-dir>/result.json` + `scan.json` + `run.log`. Child = proses `SpikeRunner run` (crash native tak menjatuhkan parent).

- [ ] **Step 1: Test gagal (unit)** — `Cli_ParsesCommands`; `Tamper_FlipByte_ProducesAuthFailure` (pakai Task 2); `S10_ControlLeak_IsDetectedByScanner` (temp root dialihkan ke dir uji via parameter — BUKAN %TEMP% asli di unit test); `Logs_ContainNoUserPaths` (formatter log: path di luar direktori spike direduksi ke nama file); `ResultJson_SchemaRoundtrip`.
- [ ] **Step 2: Run** → FAIL; **Step 3: Implement**; **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** — `feat: spike runner with scenario matrix and evidence artifacts`

### Task 8: Eksekusi matriks penuh + SPIKE_REPORT.md

**Files:**
- Create: `docs/SPIKE_REPORT.md`
- Create: `spikes/VideoPlayerSpike/artifacts/report.json` (+ log/scan per skenario)

**Interfaces:**
- Consumes: `SpikeRunner matrix|report` (Task 7), semua hasil Task 1–7.
- Produces: rekomendasi framework + konsekuensi arsitektur untuk `Niskala.Media` (keputusan human partner berikutnya).

- [ ] **Step 1: Prep media** — `SpikeRunner prep` (bila D: sempit: `--media-dir` ke C: / set `NISKALA_SPIKE_MEDIA_DIR`). Verifikasi manifest + kedua media terenkripsi ada.
- [ ] **Step 2: Jalankan matriks** — `SpikeRunner matrix --frameworks A,B` (Jalur B sesuai anggaran; parsial = sah jika tercatat). Run ulang skenario yang flaky sekali, dengan catatan. ETW (`wpr -start FileIO -filemode`) hanya bila human partner bersedia memimpin sesi elevated manual; kalau tidak — dicatat sebagai keterbatasan metode di laporan.
- [ ] **Step 3: Konfirmasi visual S1/S2** — jalankan ulang S1/S2 dengan window terlihat; catat konfirmasi manusia (ya/tidak + catatan) di `artifacts/visual-checklist.md`.
- [ ] **Step 4: Agregasi** — `SpikeRunner report` → `artifacts/report.json` berisi: per (framework, skenario): status, temuan scan, puncak memori, throughput, catatan.
- [ ] **Step 5: Tulis `docs/SPIKE_REPORT.md`** — struktur wajib (spec §9): metode; tabel hasil per skenario per framework; angka buffer/memori/throughput; dukungan format aktual; **rekomendasi + alasannya dari tabel hasil**; konsekuensi arsitektur (kontrak lifetime/lock/batas buffer `Niskala.Media`, kebutuhan host out-of-proc bila crash S7 teramati, implikasi format); keterbatasan eksplisit: *"tidak ditemukan ≠ bukti mutlak"* (pagefile/GPU/RAM tak terpindai), cakupan Win11 saja, cakupan profil ponsel saja (HEVC/4K/MKV ditunda Phase 3), bukti visual hibrida.
- [ ] **Step 6: Verifikasi lulus kriteria** (spec §13): report.json lengkap; S10 PASS; skenario besar+lock+tamper tereksekusi di kandidat utama; checklist keterbatasan ada di laporan (grep "no crash observed", "bukan bukti mutlak"/"not proof").
- [ ] **Step 7: Commit** — `docs: video player spike report and evidence` → **laporkan hasil ke human partner; keputusan framework = persetujuan mereka, bukan keputusan otomatis.**

---

## Peta Ketergantungan

Task 1 → Task 2 → (Task 3, Task 4) → (Task 5 ∥ Task 6) → Task 7 → Task 8. Kode lintas task hanya lewat interface yang tercantum di blok Interfaces.
