# NISKALA — Instruksi Instalasi .NET 10 SDK

**Status per 7 Desember 2026:** .NET SDK **belum terpasang** pada mesin ini (perintah `dotnet` tidak dikenali). Tidak ada build yang boleh diklaim berhasil sebelum SDK terpasang dan diverifikasi.

**Prinsip:** Instalasi hanya dilakukan setelah ada persetujuan eksplisit dari Anda. Dokumen ini hanya instruksi; tidak ada perintah di sini yang dijalankan otomatis.

---

## Kondisi Lingkungan Saat Ini

| Komponen | Status |
|---|---|
| OS | Windows 11 Pro (build 26300) — sesuai target PRD |
| .NET SDK | Tidak terpasang |
| Git | 2.56.0.windows.3 — terpasang, tidak perlu instalasi |
| winget | 1.6.10121 — tersedia |
| Visual Studio Installer | Terdeteksi (`vswhere.exe` ada); produk VS perlu dicek terpisah |
| Ruang disk | C: ±45,8 GB bebas; D: ±16,6 GB bebas |

## Pilihan Instalasi

### Opsi A — winget, instalasi mesin (direkomendasikan)

```powershell
winget install Microsoft.DotNet.SDK.10
```

- Memasang .NET SDK 10.x (terakhir terverifikasi di katalog winget: 10.0.404) untuk semua pengguna.
- Memerlukan kenaikan hak (UAC) — **mengubah sistem**, jadi wajib persetujuan Anda.
- Paling mudah dipelihara dan paling dekat dengan setup standar .NET.

### Opsi B — dotnet-install script, per-pengguna (tanpa hak admin)

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$env:TEMP\dotnet-install.ps1"
& "$env:TEMP\dotnet-install.ps1" -Channel 10.0

# Mendaftarkan ke PATH level user (tanpa admin):
[Environment]::SetEnvironmentVariable("DOTNET_ROOT", "$env:LOCALAPPDATA\Microsoft\dotnet", "User")
[Environment]::SetEnvironmentVariable("Path",
  [Environment]::GetEnvironmentVariable("Path", "User") + ";$env:LOCALAPPDATA\Microsoft\dotnet", "User")
```

- Tidak mengubah komponen sistem global; hanya membuat folder di profil user dan mengubah PATH user.
- Dampaknya lebih kecil, tetapi tetap termasuk perubahan sistem yang butuh persetujuan Anda.

### Opsi C — Visual Studio

Visual Studio Installer terdeteksi di mesin ini. Jika Anda ingin IDE lengkap:

1. Buka Visual Studio Installer.
2. Pilih **Modify** pada produk VS yang ada (atau instal VS Community 2026).
3. Centang workload **.NET desktop development** (mencakup .NET 10 SDK + WPF designer).

- Paling berat (puluhan GB), tetapi paling nyaman untuk pengembangan WPF sehari-hari.
- Bisa digabung: Opsi A/B sekarang untuk build CLI, VS menyusul kapan saja.

## Verifikasi Setelah Instalasi

```powershell
dotnet --list-sdks     # harus menampilkan baris 10.x
dotnet --info
```

Setelah terverifikasi, barulah bootstrap solution NISKALA (Phase 1) dan spike video player boleh dimulai.

## Catatan

- **Gunakan .NET 10 LTS**, bukan .NET 11 — PRD v1.1 menetapkan .NET 10. SDK Windows Desktop (untuk WPF) sudah termasuk dalam SDK di Windows; tidak perlu workload tambahan untuk build via CLI.
- Git sudah terpasang; repo proyek belum diinisialisasi (`git init` akan menjadi bagian dari bootstrap setelah desain disetujui).
- Ruang bebas D: (±16,6 GB) cukup untuk spike, tetapi media uji besar (±2 GB plaintext + ±2 GB ciphertext) akan dibuat di lokasi yang dapat dikonfigurasi via environment variable bila ingin dipindah ke C:.
