# LibVLC Arsip Sekali-Ekstrak — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** MSI memasang `libvlc.zip` (satu file) dan aplikasi mengekstraknya sekali saat video pertama diputar, tanpa mengubah jalur keamanan media.

**Architecture:** Build script mengemas folder `libvlc` hasil publish menjadi `libvlc.zip` lalu menghapus foldernya sebelum WiX harvest. `LibVlcRuntime` mengekstrak arsip ke `%LOCALAPPDATA%\NiskalaData\runtime\libvlc` secara idempoten dan aman (marker + swap folder), lalu memanggil `Core.Initialize(<win-x64>)` sekali sebelum `new LibVLC(...)`.

**Tech Stack:** .NET 10, WPF, LibVLCSharp 3.9, WiX 3.14, PowerShell build script, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-libvlc-archive-design.md`

## Global Constraints

- Video tetap diputar in-process dari `DecryptedObjectStream`; tidak boleh ada file media plaintext baru.
- Log tidak boleh memuat path/nama file; kegagalan lewat `SafeLog` (konteks + tipe exception).
- Copy kegagalan untuk pengguna berbahasa Indonesia, menyebut sebab + langkah pemulihan.
- UpgradeCode `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B` tidak berubah; Product Version dinaikkan.
- `dotnet` dijalankan dengan `$env:MSBuildEnableWorkloadResolver='false'` dari `C:\Program Files\dotnet\dotnet.exe`.
- Semua test harus hijau (saat ini 206) dan Release build nol warning CS/NU.

## Review Focus

- Arsip rusak/terpotong (antivirus/quarantine) → pesan jujur, bukan crash, dan tidak ada folder setengah jadi yang dipakai.
- Upgrade aplikasi menimpa runtime lama → ekstraksi ulang hanya bila arsip berubah.
- Zip dengan entry `../` → ekstraksi tidak boleh menulis di luar target.
- Dua pemanggilan bersamaan (lock + play) → hanya satu ekstraksi, tanpa exception.
- Disk penuh / izin ditolak → exception bertipe, UI menampilkan langkah pemulihan.

---

### Task 1: `LibVlcRuntime` — ekstraksi idempoten dan aman

**Files:**
- Create: `src/Niskala.Media/Streaming/LibVlcRuntime.cs`
- Test: `tests/Niskala.UnitTests/Media/LibVlcRuntimeTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class LibVlcRuntimeException : Exception` (constructor `(string message, Exception? inner = null)`)
  - `public static class LibVlcRuntime`
    - `public static string EnsureExtracted(string archivePath, string targetDirectory)` → path ke folder `win-x64` hasil ekstraksi
    - `public static string EnsureInitialized()` → sama, memakai `AppContext.BaseDirectory\libvlc.zip` + `%LOCALAPPDATA%\NiskalaData\runtime\libvlc`, memanggil `Core.Initialize(path)` sekali
- Marker: `<targetDirectory>\.ready` berisi `{archiveLength}:{archiveLastWriteUtcTicks}`.

- [ ] **Step 1: Write failing tests**

Nama test dan assertion (file baru, `using Niskala.Media.Streaming;`):

```csharp
[Fact] public void EnsureExtracted_FirstCall_ExtractsArchiveAndWritesMarker()
// buat zip uji berisi "win-x64/libvlc.dll" (byte {1,2,3}); panggil EnsureExtracted;
// Assert.True(File.Exists(Path.Combine(result, "libvlc.dll")));
// Assert.True(File.Exists(Path.Combine(target, ".ready")));

[Fact] public void EnsureExtracted_SecondCall_DoesNotRewriteMarker()
// catat File.GetLastWriteTimeUtc(marker) setelah panggilan pertama; Thread.Sleep(20);
// panggil lagi; Assert.Equal(waktuPertama, File.GetLastWriteTimeUtc(marker));

[Fact] public void EnsureExtracted_ChangedArchive_ReplacesRuntime()
// zip awal berisi byte {1}; panggil; timpa zip dengan byte {9} (panjang/isi beda);
// panggil lagi; Assert.Equal(9, File.ReadAllBytes(Path.Combine(result, "libvlc.dll"))[0]);

[Fact] public void EnsureExtracted_CorruptArchive_ThrowsTypedExceptionAndLeavesNoRuntime()
// tulis file "bukan zip" ke archivePath;
// Assert.Throws<LibVlcRuntimeException>(() => LibVlcRuntime.EnsureExtracted(...));
// Assert.False(Directory.Exists(Path.Combine(target, "win-x64")));

[Fact] public void EnsureExtracted_ZipSlipEntry_IsRejected()
// buat zip dengan entry "../evil.txt";
// Assert.Throws<LibVlcRuntimeException>(...);
// Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(target)!, "evil.txt")));

[Fact] public void EnsureExtracted_MissingArchive_ThrowsTypedException()

[Fact] public void EnsureExtracted_ConcurrentCalls_DoNotThrowAndProduceRuntime()
// Parallel.For(0, 4, _ => LibVlcRuntime.EnsureExtracted(archive, target));
// Assert.True(File.Exists(Path.Combine(target, "win-x64", "libvlc.dll")));

[Fact] public void EnsureExtracted_TargetIsAFile_ThrowsTypedException()
// File.WriteAllText(target, "x"); Assert.Throws<LibVlcRuntimeException>(...);
```

- [ ] **Step 2: Run tests, expect failure**

Run: `$env:MSBuildEnableWorkloadResolver='false'; & "C:\Program Files\dotnet\dotnet.exe" test "tests\Niskala.UnitTests" --nologo -v q`
Expected: FAIL `CS0246` (LibVlcRuntime not found).

- [ ] **Step 3: Implement**

Implementasi memakai `System.IO.Compression.ZipFile.ExtractToDirectory(tempDir)` di dalam folder sementara `<target>.tmp-<guid>`; validasi setiap entry (`Path.GetFullPath` harus berada di bawah temp; selain itu lempar `LibVlcRuntimeException`). Alur:

1. `lock` static object.
2. Baca `FileInfo(archivePath)`; bila tidak ada → `LibVlcRuntimeException("Paket pemutar video tidak ditemukan. Jalankan ulang installer Niskala.")`.
3. Bila `target\win-x64\libvlc.dll` ada dan isi `.ready` sama dengan `{length}:{ticks}` → return.
4. Ekstrak ke temp; di `finally` hapus temp bila gagal.
5. Hapus `target` lama, `Directory.Move(temp, target)`, tulis `.ready` dengan `File.WriteAllText`.
6. Bungkus `IOException`/`UnauthorizedAccessException`/`InvalidDataException` menjadi `LibVlcRuntimeException("Pemutar video tidak dapat disiapkan. Periksa ruang disk, lalu jalankan ulang installer Niskala.", inner)`.

`EnsureInitialized()` memakai `Core.Initialize(folder)` (LibVLCSharp.Shared) sekali (static bool + lock); kegagalan native dibungkus exception yang sama.

- [ ] **Step 4: Run tests, expect pass**

Run: test yang sama.
Expected: 8 test baru PASS; total unit 175.

- [ ] **Step 5: Commit**

```bash
git add src/Niskala.Media/Streaming/LibVlcRuntime.cs tests/Niskala.UnitTests/Media/LibVlcRuntimeTests.cs
git commit -m "feat: extract LibVLC from a single archive at first use"
```

---

### Task 2: Inisialisasi pemutar + copy kegagalan yang jujur

**Files:**
- Modify: `src/Niskala.Media/Streaming/VlcMediaPlayer.cs:44-54`
- Modify: `src/Niskala.Desktop/ViewModels/VideoPlayerViewModel.cs:34-48`
- Test: `tests/Niskala.UnitTests/Media/VideoPlayerViewModelTests.cs`

**Interfaces:**
- Consumes: `LibVlcRuntime.EnsureInitialized()`, `LibVlcRuntimeException` (Task 1).
- Produces: `VideoPlayerViewModel.Play` tidak melempar saat runtime belum siap; `StatusMessage` =
  `"Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi."`; `IsPlaying == false`.

- [ ] **Step 1: Failing test**

```csharp
[Fact]
public void Play_WhenRuntimeUnavailable_ShowsRecoveryMessageAndDoesNotPlay()
// factory = _ => throw new LibVlcRuntimeException("x");
// var vm = new VideoPlayerViewModel(factory);
// vm.Play("obj-1", IntPtr.Zero);
// Assert.Equal("Pemutar video belum siap. Jalankan ulang installer Niskala, lalu coba lagi.", vm.StatusMessage);
// Assert.False(vm.IsPlaying);
```

- [ ] **Step 2: Run, expect FAIL** (exception bocor dari `Play`)

- [ ] **Step 3: Implement**

`VlcMediaPlayer` constructor: panggil `LibVlcRuntime.EnsureInitialized();` sebelum `new LibVLC(...)`.
`VideoPlayerViewModel.Play`: bungkus pembuatan player + `Play` dalam `try/catch (LibVlcRuntimeException)`, set copy di atas, `IsPlaying = false`, `SafeLog.LogFailure("Menyiapkan pemutar video", error)` (Desktop already references Logging). Jangan menelan exception lain.

- [ ] **Step 4: Run all unit tests** → 176 PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Niskala.Media/Streaming/VlcMediaPlayer.cs src/Niskala.Desktop/ViewModels/VideoPlayerViewModel.cs tests/Niskala.UnitTests/Media/VideoPlayerViewModelTests.cs
git commit -m "feat: initialize LibVLC from extracted runtime with recovery copy"
```

---

### Task 3: Kemas zip di build script + rilis 1.0.16.0

**Files:**
- Modify: `build-installer.ps1:63-69` (setelah pembersihan win-x86)
- Modify: `tools/Niskala.Installer/NiskalaInstaller.wxs` (Version + Description/Comments/ARPCOMMENTS)
- Modify: `src/Niskala.Desktop/Niskala.Desktop.csproj` (`<Version>`)
- Modify: `docs/USER_GUIDE.md`, `PRODUCT.md`, `docs/KNOWN_LIMITS.md`

**Interfaces:**
- Produces: `installer/temp/publish/libvlc.zip` (root berisi `win-x64/...`), `installer/dist/Niskala.Setup.msi` versi 1.0.16.0 bertanda tangan, `installer/dist/Niskala-Portable-1.0.16.zip`.

- [ ] **Step 1: Build script**

Tambahkan setelah blok `win-x86`:

```powershell
$libVlcDir = Join-Path $PublishDir "libvlc"
$libVlcZip = Join-Path $PublishDir "libvlc.zip"
if (Test-Path $libVlcDir) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $libVlcZip) { Remove-Item $libVlcZip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($libVlcDir, $libVlcZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $count = (Get-ChildItem $libVlcDir -Recurse -File).Count
    Remove-Item $libVlcDir -Recurse -Force
    Write-Host "Packed $count LibVLC files into libvlc.zip ($([math]::Round((Get-Item $libVlcZip).Length/1MB,1)) MB)."
}
```

- [ ] **Step 2: Bump versi satu paket**

`1.0.15.0` → `1.0.16.0` di WiX `Version`, `Description`, `Comments`, `ARPCOMMENTS`, dan csproj `<Version>`; perbarui header `docs/USER_GUIDE.md`, `PRODUCT.md`, dan bagian rilis `docs/KNOWN_LIMITS.md` (tambah catatan folder runtime + ekstraksi pertama).

- [ ] **Step 3: Build**

Run: `powershell -NoProfile -ExecutionPolicy Bypass -File ".\build-installer.ps1"`
Expected: "Packed 422 LibVLC files into libvlc.zip"; MSI created; signed.

- [ ] **Step 4: Verify artefak**

- `Test-Path installer\temp\publish\libvlc` = False; `libvlc.zip` ada.
- Baca File table MSI via WindowsInstaller COM → jumlah baris < 60 dan ada baris `libvlc.zip`.
- `Get-AuthenticodeSignature` → signer + timestamp DigiCert.
- `Niskala.Desktop.dll` FileVersion 1.0.16.0.
- Ekstrak `libvlc.zip` ke temp → `win-x64\libvlc.dll` ada.

- [ ] **Step 5: Portable ulang + smoke**

Buat `installer/dist/Niskala-Portable-1.0.16.zip` dari publish (seperti sebelumnya), launch `Niskala.Desktop.exe`, konfirmasi hidup 8 detik, tutup, 0 proses.

- [ ] **Step 6: Commit**

```bash
git add build-installer.ps1 tools/Niskala.Installer/NiskalaInstaller.wxs src/Niskala.Desktop/Niskala.Desktop.csproj docs/USER_GUIDE.md PRODUCT.md docs/KNOWN_LIMITS.md
git commit -m "build: ship LibVLC as a single archive (1.0.16.0)"
```

---

### Task 4: Verifikasi penuh + dokumentasi

**Files:**
- Modify: `docs/KNOWN_LIMITS.md` (bila ada angka final berbeda)
- Test: seluruh solution

- [ ] **Step 1: Full test + build**

Run: `& dotnet test Niskala.sln` → semua PASS (207+); `& dotnet build Niskala.sln -c Release` → 0 CS/NU warning.

- [ ] **Step 2: Catat limit**

Pastikan `KNOWN_LIMITS.md` menyebut: ekstraksi pertama ±1–3 detik, folder runtime ±100 MB tertinggal saat uninstall, video belum punya layar pemutar di shell (lihat catatan di bawah).

- [ ] **Step 3: Commit + push**

```bash
git add docs/KNOWN_LIMITS.md
git commit -m "docs: record LibVLC runtime extraction limits"
git push origin main
```

---

## Di luar cakupan (dicatat jujur)

- **Belum ada layar pemutar video di shell saat ini.** Klik item video di Gallery membuka `ImageViewerView` (decode gambar) sehingga video gagal dimuat dengan copy "Gagal memuat gambar". `VideoPlayerViewModel` + `VlcMediaPlayer` ada tetapi tidak terhubung ke UI. Paket ini menyiapkan runtime-nya, bukan UI-nya; pekerjaan UI video adalah permintaan terpisah.
