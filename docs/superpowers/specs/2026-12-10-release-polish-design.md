# NISKALA — Perbaikan Rilis v1.0.2 (Desain Singkat)

Tanggal: 2026-12-10

## Intent
Menanggapi masukan pengguna: (1) nama aplikasi cukup "Niskala" tanpa "Vault" agar tidak menarik perhatian, (2) file instalasi perlu terorganisir, (3) logo belum ada, (4) instalasi/update perlu lebih cepat, (5) Recovery Key kosong.

## Goals
- Nama aplikasi konsisten "Niskala" di installer, judul window, dan dokumentasi.
- Output build rapi dalam satu folder `installer/` dengan subfolder jelas.
- Ikon aplikasi `.ico` + `.png` terpasang di installer dan window.
- MSI turun dari ~145 MB menjadi ~15 MB (framework-dependent).
- MajorUpgrade tetap aktif; versi naik ke 1.0.2.0.
- Recovery Key dan tiga grup tampil benar.

## Non-goals
- Mengubah format header vault, kripto, atau format Recovery Key (kompatibilitas data harus保持).
- Mengubah data pengguna di `%LOCALAPPDATA%\Niskala\`.

## Constraints
- `UpgradeCode` tetap `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B` (详见 docs/MSI_UPDATE_GUIDE.md).
- Komputer target wajib memiliki .NET 10 Runtime (Opsi A disetujui pengguna).
- Semua 191 tes harus tetap lulus.

## Approaches
- **Nama:** ubah `Product/@Name`, `Package/@Description`, judul XAML, dan USER_GUIDE. Tanpa alternatif bermakna.
- **Struktur file:** `installer/{dist,cert,build,temp}/`. `temp/` di-gitignore. Lebih rapi daripada menyebar di root repo.
- **Logo:** ikon geometris sederhana (N + perisai/gembok) dibuat dengan System.Drawing → `.png` dan `.ico`. Alternatif AI image ditolak karena butuh style approval terpisah.
- **Kecepatan:** Opsi A dipilih pengguna — `--self-contained false`. Trade-off: butuh .NET 10 Runtime di target.
- **Recovery Key:** akar masalah = `InverseBooleanToVisibilityConverter` mengembalikan terbalik. Sudah diperbaiki + test.

## Implementasi (dikerjakan setelah desain ini)
1. Perbaiki konverter (sudah) + test (sudah).
2. Rename "Niskala Vault" → "Niskala".
3. Buat ikon, pasang di WiX + window.
4. Reorganisasi `installer/`, update `build-installer.ps1`.
5. Publish framework-dependent, bump versi 1.0.2.0, build MSI.
6. Verifikasi: build + 191 tes + ukuran MSI.
