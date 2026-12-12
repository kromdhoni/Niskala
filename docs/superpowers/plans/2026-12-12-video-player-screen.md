# Layar Pemutar Video Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Klik item video di Gallery membuka pemutar LibVLC in-process dengan kontrol dasar, siap lebih cepat, dan memperketat isolasi jaringan/metadata.

**Architecture:** `VideoPlayerViewModel` menyiapkan pemutar di thread latar lalu memanggil `Play(hwnd)` di UI thread. `VideoPlayerView` menampung HWND lewat `WindowsFormsHost`+`Panel`. `VlcMediaPlayer` memakai satu `LibVLC` bersama, tanpa demux paksa, dengan opsi keamanan. `ShellWindow` merutekan item berdasarkan `ContentType`, menutup pemutar saat lock/panic, dan memanaskan runtime setelah unlock.

**Tech Stack:** .NET 10 WPF, WindowsFormsHost, LibVLCSharp 3.9, LibVLC 3.0.21, xUnit, WiX 3.14.

**Spec:** `docs/superpowers/specs/2026-12-12-video-player-screen-design.md`

## Global Constraints

- Tidak boleh ada plaintext media di disk; pemutar hanya menerima `DecryptedObjectStream`.
- Log tidak memuat nama file/path; hanya konteks + tipe exception lewat `SafeLog`.
- Copy UI Bahasa Indonesia, menyebut sebab + langkah pemulihan bila gagal.
- UpgradeCode `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B` tidak berubah; versi 1.0.17.0 di semua titik.
- `dotnet` memakai `C:\Program Files\dotnet\dotnet.exe` dengan `$env:MSBuildEnableWorkloadResolver='false'`.
- Test suite harus hijau dan Release build nol warning CS/NU.

## Review Focus

1. Runtime belum siap → copy pemulihan, bukan crash/freeze.
2. Jendela ditutup saat "Menyiapkan…" → tidak ada pemutaran hantu (generation counter + dispose).
3. Lock/panic saat video berjalan → pemutar berhenti dan stream dibuang.
4. MP4 non-AVI terdemux tanpa `:demux=avi`.
5. Item non-video tetap membuka penampil gambar.

---

### Task 1: Routing tipe media

**Files:**
- Create: `src/Niskala.Desktop/ViewModels/MediaPreviewRouter.cs`
- Test: `tests/Niskala.UnitTests/Desktop/MediaPreviewRouterTests.cs`

**Interfaces:**
- Produces: `public enum MediaPreviewKind { Image, Video }`; `public static MediaPreviewKind MediaPreviewRouter.Select(string? contentType)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Theory]
[InlineData("video/mp4", MediaPreviewKind.Video)]
[InlineData("VIDEO/AVI", MediaPreviewKind.Video)]
[InlineData("image/png", MediaPreviewKind.Image)]
[InlineData("audio/mpeg", MediaPreviewKind.Image)]
[InlineData(null, MediaPreviewKind.Image)]
[InlineData("video", MediaPreviewKind.Image)]
public void Select_UsesContentTypePrefix(string? contentType, MediaPreviewKind expected)
    => Assert.Equal(expected, MediaPreviewRouter.Select(contentType));
```

- [ ] **Step 2: Run and watch it fail** (`CS0246`), then implement the two-line switch. Rule: prefix `video/`, case-insensitive, otherwise `Image`.
- [ ] **Step 3: Run tests** → 6 new PASS.
- [ ] **Step 4: Commit** `feat: route gallery items by media type`.

---

### Task 2: ViewModel pemutar — async, jeda, stop, posisi

**Files:**
- Modify: `src/Niskala.Desktop/ViewModels/VideoPlayerViewModel.cs`
- Test: `tests/Niskala.UnitTests/Media/VideoPlayerViewModelTests.cs` (replace)

**Interfaces:**
- Consumes: `IVlcMediaPlayer` (existing), `LibVlcRuntimeException`.
- Produces:
  - `Task PlayAsync(string objectId, IntPtr hwnd)`
  - `void TogglePause()`, `void StopAndRelease()`, `void RefreshPosition()`
  - `bool IsPaused`, `string PauseLabel` (`"Jeda"` saat belum dijeda, `"Lanjut"` saat dijeda)
  - `string PositionText` (`m:ss`, atau `h:mm:ss` bila ≥ 1 jam)
  - `StatusMessage` values: `"Menyiapkan pemutar video…"`, `"Memutar..."`, `"Dijeda."`, recovery copy existing, `"Video tidak dapat diputar. Format mungkin tidak didukung atau berkas rusak."`

- [ ] **Step 1: Write failing tests** with a `FakePlayer : IVlcMediaPlayer` recording calls. Assertions:
  - runtime exception → recovery copy, `IsPlaying == false`;
  - sukses → `Play` dipanggil dengan hwnd, `IsPlaying`, `StatusMessage == "Memutar..."`;
  - `Play` melempar `InvalidOperationException` → pesan format, tidak playing;
  - panggilan kedua → pemutar pertama `Disposed == true`;
  - `TogglePause` dua kali → `PauseCalls == 1`, `ResumeCalls == 1`, label berubah;
  - `StopAndRelease` → `Disposed`, `IsPlaying == false`, `Position == 0`;
  - `RefreshPosition` dengan `Position = 75s` → `"1:15"`, `3725s` → `"1:02:05"`.
- [ ] **Step 2: Run, expect FAIL** on missing members.
- [ ] **Step 3: Implement.** Persyaratan implementasi:
  - `int _generation`; `PlayAsync` increments it, disposes the old player, `await Task.Run(() => _playerFactory(objectId))`, then if generation changed → dispose new player and return; otherwise store, subscribe, `Play(hwnd)` on caller context, set status.
  - Catch `LibVlcRuntimeException` → recovery copy; catch other `Exception` → format copy; both log context + type via `SafeLog`, dispose player, `IsPlaying = false`.
  - `StopAndRelease` increments generation, unhooks events, `Stop()` + `Dispose()`, resets state.
  - `Dispose` delegates to `StopAndRelease`.
  - Keep Indonesian copy exactly as listed.
- [ ] **Step 4: Run all unit tests** → existing 179 + 6 router + 7 player (replacing 1) all PASS.
- [ ] **Step 5: Commit** `feat: async video player view model with pause, stop and position`.

---

### Task 3: LibVLC bersama + tanpa demux paksa + opsi aman

**Files:**
- Modify: `src/Niskala.Media/Streaming/VlcMediaPlayer.cs`

**Interfaces:**
- Produces: `public static void VlcMediaPlayer.Shutdown()`; constructor behavior unchanged (`VlcMediaPlayer(DecryptedObjectStream)`).
- Media creation becomes `new Media(libVlc, _adapter)` with no options.

- [ ] **Step 1: Implement** a static `LibVLC` guarded by a lock, created after `LibVlcRuntime.EnsureInitialized()` with options `--no-video-title-show`, `--no-metadata-network-access`, `--no-sub-autodetect-file`. Remove `PlaybackMediaOption`/`:demux=avi`. Do not dispose the shared instance in `Dispose`; `Shutdown()` disposes and clears it.
- [ ] **Step 2: Harness verification (no unit test possible).** In `%TEMP%`, create a console project referencing LibVLCSharp + VideoLAN.LibVLC.Windows, extract `libvlc.zip` from `installer/temp/publish`, `Core.Initialize(win-x64)`. Generate `test.mp4` and `test.avi` with ffmpeg (2 s, testsrc + sine). Play each through a callback `MediaInput` over `FileStream` with the same three LibVLC options plus `--vout=dummy --aout=dummy`; wait up to 15 s for `Playing` and `Position ≥ 300 ms`.
  Expected: both containers reach Playing and advance position; proves probing works without `demux=avi` and the security options do not break playback.
- [ ] **Step 3: Build Media + Desktop** → 0 errors.
- [ ] **Step 4: Commit** `feat: share one LibVLC instance and stop forcing the AVI demuxer`.

---

### Task 4: Jendela pemutar, routing shell, lock, warm-up

**Files:**
- Create: `src/Niskala.Desktop/Views/VideoPlayerView.xaml`, `.xaml.cs`
- Modify: `src/Niskala.Desktop/Niskala.Desktop.csproj` (`<UseWindowsForms>true</UseWindowsForms>`)
- Modify: `src/Niskala.Desktop/Views/ShellWindow.xaml.cs`
- Modify: `src/Niskala.Desktop/ViewModels/ShellViewModel.cs` (stop on lock, dispose player VM)

**Interfaces:**
- Consumes: `VideoPlayerViewModel.PlayAsync/TogglePause/RefreshPosition/StopAndRelease`, `MediaPreviewRouter.Select`.
- Produces: `public VideoPlayerView(VideoPlayerViewModel viewModel, string objectId)`.

- [ ] **Step 1: Create the window.** Layout: header "NISKALA / Video"; `WindowsFormsHost` with a black `Panel`; controls `TogglePauseCommand` (content `PauseLabel`), `Stop` (`StopAndRelease`), `PositionText`, `StatusMessage`. Window 960×640, `WindowBaseStyle`, `Owner` set by shell.
- [ ] **Step 2: Code-behind.** On `Loaded` (once): `await _viewModel.PlayAsync(_objectId, VideoPanel.Handle)`; 500 ms `DispatcherTimer` calls `RefreshPosition`; on `Closing` stop timer + `StopAndRelease`; Space toggles pause, Esc closes; window focusable.
- [ ] **Step 3: Shell routing.** In `OnGalleryItemSelected`, close both windows; if `MediaPreviewRouter.Select(record.ContentType) == Video` open `VideoPlayerView`, else open `ImageViewerView` as today. Track `_videoWindow`; close it in `OnPanicLockRequested`.
- [ ] **Step 4: Lock + warm-up.** `ShellViewModel.DoLock` calls `_videoPlayer?.Stop()` before locking; `Dispose` also disposes `VideoPlayer`. `ShellWindow` constructor starts best-effort `Task.Run(LibVlcRuntime.EnsureInitialized)` logging failures via `SafeLog`.
- [ ] **Step 5: Build Release** → 0 CS/NU warnings; full test suite green.
- [ ] **Step 6: Commit** `feat: open a working video player window from the gallery`.

---

### Task 5: Rilis 1.0.17.0 + dokumentasi + verifikasi

**Files:**
- Modify: `tools/Niskala.Installer/NiskalaInstaller.wxs`, `src/Niskala.Desktop/Niskala.Desktop.csproj`, `docs/USER_GUIDE.md`, `docs/MSI_UPDATE_GUIDE.md`, `PRODUCT.md`, `docs/KNOWN_LIMITS.md`

- [ ] **Step 1: Docs.** USER_GUIDE: video row + cara memutar + kontrol + catatan format; KNOWN_LIMITS: hapus batas "layar pemutar belum ada", tambah batas "tanpa seek/volume/subtitle/fullscreen", "audio belum dipratinjau", "verifikasi visual manusia belum dilakukan", "dukungan format bergantung LibVLC". Bump versi di semua titik ke 1.0.17.0.
- [ ] **Step 2: Build artifacts.** `powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1`; verify MSI File table 29 + `libvlc.zip`, ProductVersion 1.0.17.0, signed + DigiCert timestamp; rebuild `Niskala-Portable-1.0.17.zip`; smoke launch 8 s, 0 processes, data root intact.
- [ ] **Step 3: Full verification.** `dotnet test Niskala.sln` all PASS; `dotnet build -c Release` 0 warnings; harness MP4/AVI result recorded.
- [ ] **Step 4: Commit + push** `release: video player screen (1.0.17.0)`.
