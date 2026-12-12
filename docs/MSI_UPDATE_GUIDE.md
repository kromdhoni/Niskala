# NISKALA — Panduan Pembaruan (MSI Upgrade)

> **Simpan file ini dan jangan dihapus.** Berisi aturan kritikal untuk pembaruan installer MSI di masa depan.

## Aturan Pembaruan MSI (WAJIB DIPATUHI)

### 1. Jangan Ubah `UpgradeCode`
**File:** `tools/Niskala.Installer/NiskalaInstaller.wxs`
```xml
UpgradeCode="7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B"
```
- Jika diubah, Windows Installer akan menganggap ini sebagai **produk baru** yang berbeda.
- Hasilnya: aplikasi akan terinstal **berdampingan** (side-by-side), bukan menimpa versi lama.
- Data pengguna di `%LOCALAPPDATA%\Niskala\` tetap aman, tetapi versi lama masih ada di Program Files.

### 2. Selalu Naikkan `Product Version` untuk Setiap Rilis Baru
**File:** `tools/Niskala.Installer/NiskalaInstaller.wxs`
```xml
Version="1.0.16.0"   <!-- versi saat ini -->
```
- Untuk rilis baru, naikkan versi (misalnya `1.0.16.0`, `1.1.0.0`, dst.).
- **Bump satu paket, bukan satu baris:** ubah juga `Description` ("Niskala x.y.z - …"), `Comments` ("… Version: x.y.z.0"), dan `ARPCOMMENTS` ("Niskala x.y.z - …") di file yang sama, plus `<Version>` di `src/Niskala.Desktop/Niskala.Desktop.csproj` (label footer/Settings diturunkan dari sini), header `docs/USER_GUIDE.md`, dan versi di `PRODUCT.md`.
- Windows Installer membandingkan versi untuk menentukan apakah melakukan major upgrade.
- Versi yang sama atau lebih rendah akan ditolak atau tidak memicu upgrade.

### 3. Data Pengguna Tidak Terhapus Saat Update
- Lokasi: `%LOCALAPPDATA%\Niskala\Vaults\` (data terenkripsi)
- Lokasi: `%LOCALAPPDATA%\Niskala\logs\` (log aplikasi)
- Lokasi: `%LOCALAPPDATA%\Niskala\audit\` (audit log)
- Installer hanya menyalin file program ke `C:\Program Files\Niskala\`.
- **Data vault aman selama update.**

### 4. Contoh Alur Update ke Depan

| Langkah | Aksi |
|---------|------|
| 1 | Ubah `Version` di `NiskalaInstaller.wxs` ke versi lebih tinggi |
| 2 | Pastikan `UpgradeCode` tidak berubah |
| 3 | Bangun MSI baru: `./build-installer.ps1` |
| 4 | Pengguna jalankan MSI baru (`msiexec /i Niskala.Setup.msi`) |
| 5 | Windows Installer menimpa file lama, data pengguna tetap utuh |

### 5. Sebelum Update Besar
Sebaiknya cadangkan vault melalui fitur **Backup & Restore** di aplikasi sebelum melakukan update versi besar, sebagai langkah berhati-hati.

---

**Dokumen ini adalah bagian dari Phase 5 (Quality & Release) dan harus dipertahankan untuk semua rilis mendatang.**
