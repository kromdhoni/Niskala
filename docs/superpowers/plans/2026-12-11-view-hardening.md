# View Hardening (Error Sanitation + 960px Inner Views) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** No raw exception text reaches the UI, and every inner view is verified (and fixed where needed) at the 960px minimum window width, with the full test suite green and a rebuilt MSI.

**Architecture:** Stage 1 replaces every user-facing `error.Message` with safe, contextual Indonesian copy (file name + cause category + recovery action, mirroring the approved import-status pattern); logs already record only context + exception type via `SafeLog`, so no diagnostic information is lost beyond the type name. Stage 2 captures each inner view at exactly 960x620 DIP with a temporary populated vault, inspects for horizontal clipping/overflow via UIA bounds + screenshots, and applies the existing `<920` `LessThanConverter` pattern only where a defect is proven.

**Tech Stack:** C# / WPF / .NET 10, Serilog (existing SafeLog), xUnit (existing suites), WiX 3.14 MSI build.

**Spec:** PRD (`docs/PRD.md`) error-handling and log-redaction rules; round-7 degraded self-review findings P1/P3 (fixed in b4da934) and ceiling notes.

## Global Constraints

- Logs must never contain file names or paths (PRD line 384/354) — `SafeLog` pattern is the only logging path for failures.
- UI copy stays Bahasa Indonesia, names the failure, and offers a recovery step.
- MSI `UpgradeCode` `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B` never changes; Product Version bumps on each rebuilt MSI.
- Never stage secrets (recovery keys, .pfx); user data root must be restored after every capture round.
- Breakpoint for compact layout stays `ActualWidth < 920` via `LessThanConverter` (content width = window − 240 rail).

## Review Focus

- An exception message containing a full user path reaches a StatusMessage or MessageBox (shoulder-surfing leak) — pinned by the Stage-1 grep gate: zero `.Message` in Desktop UI code paths.
- Import failure loses the file name or its cause category (fix-4 regression) — pinned by preserving `DescribeFailure` shape with a mapped cause.
- A view clips horizontally at 960 DIP (text cut mid-character, controls outside the viewport) — pinned by Stage-2 captures + UIA right-edge bounds check per view.
- Vertical overflow mistaken for a defect on ScrollViewer pages — captured scrolled, not just top-viewport.
- Idle auto-lock (5 min) interrupts capture automation mid-view — unlock via UIA each time; never disable the feature for capture convenience.
- Version label drift (rail showed v1.0.7 while MSI is 1.0.11.0) — pinned by deriving `AppVersion` from the assembly version in one place.

---

### Task 1: Sanitize user-facing error messages

**Files:**
- Modify: `src/Niskala.Desktop/ViewModels/ImportViewModel.cs` (`DescribeFailure`, `BuildImportStatus` tail)
- Modify: `src/Niskala.Desktop/ViewModels/DashboardViewModel.cs:111`
- Modify: `src/Niskala.Desktop/ViewModels/SecurityCenterViewModel.cs:90,111`
- Modify: `src/Niskala.Desktop/ViewModels/ImageViewerViewModel.cs:58`
- Modify: `src/Niskala.Desktop/ViewModels/BackupViewModel.cs:62,98`
- Modify: `src/Niskala.Desktop/ViewModels/ChangePasswordViewModel.cs:77`
- Modify: `src/Niskala.Desktop/ViewModels/CreateVaultViewModel.cs:140-149` (map known `InvalidOperationException` texts; `IOException` → storage guidance)
- Modify: `src/Niskala.Desktop/App.xaml.cs:44,56` (MessageBox copy; keep `e.Handled = true`)
- Modify: `src/Niskala.Desktop/Views/SettingsView.xaml.cs:61`

**Interfaces:**
- Consumes: `SafeLog` (b4da934) — unchanged.
- Produces: zero `.Message` reads in `src/Niskala.Desktop` UI paths except the two mapped validation checks in CreateVaultViewModel.

- [ ] **Step 1:** Replace each site with safe copy:
  - Dashboard load: `"Gagal memuat data. Pastikan vault masih terbuka, lalu coba lagi."`
  - SecurityCenter scan: `"Gagal memindai integritas. Coba lagi; bila berlanjut, periksa vault di Keamanan."`
  - SecurityCenter stats: `"Gagal memuat statistik. Muat ulang halaman ini untuk mencoba lagi."`
  - ImageViewer: `"Gagal memuat gambar. File mungkin rusak atau bukan gambar yang valid."`
  - Backup create: `"Gagal membuat cadangan. Periksa lokasi dan izin folder tujuan, lalu coba lagi."`
  - Backup restore: `"Gagal memulihkan cadangan. Pastikan file dan password cadangan benar, lalu coba lagi."`
  - ChangePassword catch: `"Gagal mengubah password. Periksa password lama Anda, lalu coba lagi."`
  - CreateVault `InvalidOperationException`: message contains `does not match` → `"Grup recovery key yang diketik tidak cocok. Periksa tulisan Anda, lalu coba lagi."`; contains `acknowledgement` → `"Centang persetujuan menyimpan recovery key terlebih dahulu."`; contains `another process` → `"Vault sedang dibuka proses lain. Tutup aplikasi NISKALA lain, lalu coba lagi."`; else → `"Vault belum dapat dibuat. Coba lagi."`
  - CreateVault `IOException`: `"Vault tidak dapat disimpan. Periksa izin dan ruang kosong pada folder data, lalu coba lagi."`
  - Import `DescribeFailure`: keep `Path.GetFileName(path)`, map cause by type: `FileNotFoundException`/`DirectoryNotFoundException` → `file tidak ditemukan`; `UnauthorizedAccessException` → `tidak ada izin untuk membuka file`; `PathTooLongException` → `path file terlalu panjang`; `IOException` → `file tidak dapat dibaca`; default → `terjadi kesalahan saat membaca file`. Status tail becomes `"Periksa file dan izin akses folder, lalu impor ulang file tersebut."`
  - App startup MessageBox: `"Aplikasi tidak dapat dimulai. Periksa folder data NISKALA, lalu jalankan lagi."`
  - App unhandled MessageBox: `"Terjadi kesalahan tak terduga. Aplikasi tetap berjalan; bila berlanjut, periksa log di folder data."`
  - Settings open-folder MessageBox: `"Tidak dapat membuka folder data. Periksa izin akses folder tersebut, lalu coba lagi."`
- [ ] **Step 2:** Gate — grep `\ .Message` in `src/Niskala.Desktop` (*.cs): only the three CreateVault substring checks remain.
- [ ] **Step 3:** Run full suite: `dotnet test Niskala.sln` → all green (202+).
- [ ] **Step 4:** Commit `fix: stop showing raw exception text in the UI`.

### Task 2: Single-source version label

**Files:**
- Modify: `src/Niskala.Desktop/Niskala.Desktop.csproj` (add `<Version>1.0.11.0</Version>`)
- Modify: `src/Niskala.Desktop/ViewModels/SettingsViewModel.cs` (`_appVersion` default derives from assembly version, formatted `Major.Minor.Build`)
- Modify: `src/Niskala.Desktop/Views/ShellWindow.xaml:147` (`Text="{Binding Settings.AppVersion, StringFormat='NISKALA v{0}'}"`)

- [ ] **Step 1:** Apply the three edits.
- [ ] **Step 2:** Run full suite → green.
- [ ] **Step 3:** Commit `fix: derive displayed app version from the assembly version` (fold into Task 1 commit if done together).

### Task 3: Verify every inner view at 960x620 and fix proven clipping

**Files:**
- Create (evidence only): `.impeccable/review/<view>-960.png` per defective/fixed view, plus a top+scrolled pair when the view scrolls
- Modify (only where proven): the defective view's XAML under `src/Niskala.Desktop/Views/`

**Interfaces:**
- Consumes: capture automation pattern from round 7 (temp vault `CaptureVault2026`, 3 imported PNGs, DPI-aware window crop with 12px inset, UIA navigation via rail, unlock-on-lock).
- Produces: per-view verdict (fits / fixed) recorded in the commit message.

- [ ] **Step 1:** Back up user data root; launch publish exe; create temp vault; import test PNGs; unlock; resize window to exactly 960x620 DIP; verify `GetWindowRect` == 1200x775 physical at 125% scale.
- [ ] **Step 2:** For each rail destination (Dashboard, Media Saya, Impor, Ekspor, Keamanan, Ganti Password, Trash, Pengaturan): navigate via UIA, wait for idle lock safety, capture top viewport; if a ScrollViewer owns the page, also capture scrolled to the bottom third. Record any element whose UIA bounding rectangle extends past the window right edge (horizontal overflow = defect) and any visually clipped text.
- [ ] **Step 3:** For each proven defect, apply the minimal fix using the existing pattern (local attrs → Style setters + `LessThanConverter` DataTrigger at 920, or `TextWrapping`/`TextTrimming` where that is the actual cause). No speculative refactors.
- [ ] **Step 4:** Re-capture fixed views; verify with UIA bounds + pixel probe (read-tool images are advisory only).
- [ ] **Step 5:** Restore user data root; kill app; delete temp vault/media; confirm 0 Niskala processes.
- [ ] **Step 6:** Run full suite → green. Commit captures + fixes: `fix: verify inner views at 960px minimum width` (list per-view verdicts in body).

### Task 4: Rebuild MSI and final verification

**Files:**
- Modify: `tools/Niskala.Installer/NiskalaInstaller.wxs` (Version → next patch, UpgradeCode untouched)

- [ ] **Step 1:** Bump Product Version (1.0.11.0 → 1.0.12.0).
- [ ] **Step 2:** `powershell -ExecutionPolicy Bypass -File .\build-installer.ps1` → MSI created; signing skipped without signtool is expected.
- [ ] **Step 3:** Verify publish DLL markers for changed code; `git status` clean; push.
- [ ] **Step 4:** Smoke check: launch publish exe once, confirm startup window appears and exits cleanly on close (temp profile via capture restore procedure if a vault is needed).
- [ ] **Step 5:** Final report in Indonesian (tests, commits, MSI, remaining ceiling notes).
