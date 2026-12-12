# NISKALA — Panduan Pengguna

Versi 1.0.17 | Windows 11 | .NET 10

---

## 1. Tentang NISKALA

NISKALA adalah aplikasi vault media desktop untuk Windows 11 yang menyimpan foto dan video Anda secara terenkripsi. Setiap berkas media dienkripsi secara individual dengan kunci unik (DEK) yang dibungkus oleh kunci master vault (VMK), yang puolumnya dilindungi oleh password Anda atau Recovery Key.

**Prinsip utama:**
- **Security First, Privacy Always** — semua data dienkripsi sebelum ditulis ke disk.
- **Tidak ada plaintext cache** — video di-stream langsung dari memori terdekripsi, tidak pernah ditulis sebagai plaintext ke disk.
- **Recovery Key adalah cadangan terakhir** — simpan dengan aman; tidak ada fitur "lupa password" yang bisa mereset akses tanpa Recovery Key.

---

## 2. Persyaratan Sistem

| Komponen | Persyaratan |
|----------|-------------|
| OS | Windows 11 (64-bit) |
| .NET Runtime | .NET 10 Runtime (termasuk dalam penginstal) |
| RAM | Minimal 4 GB (disarankan 8 GB+) |
| Disk | Minimal 2 GB ruang kosong untuk penginstalan |
| Processor | x64 dengan dukungan AES-NI (umum pada CPU modern) |

---

## 3. Instalasi

### 3.1 Wizard Instalasi Profesional

1. Dapatkan berkas `Niskala.Setup.msi` dari `installer/dist/` (atau rilis resmi).
2. Klik dua kali untuk membuka **wizard instalasi**:
   - **Welcome** — layar pembuka menampilkan Niskala, Publisher, dan Versi 1.0.3.
   - **Custom Install Folder** — pilih folder tujuan (default `C:\Program Files\Niskala\`).
   - **Verify Ready** — tinjau pilihan sebelum instalasi.
   - **Progress** — bilah kemajuan saat file disalin.
   - **Complete** — konfirmasi selesai.
   - Tidak ada dialog License Agreement (aplikasi untuk penggunaan pribadi).
3. Pintasan otomatis dibuat di **Desktop** dan **Menu Mulai (Niskala)**.
4. Menu Mulai juga berisi pintasan **Uninstall Niskala**.

### 3.2 Informasi Publisher & Versi

Wizard dan **Settings → Apps → Installed apps** menampilkan:
- **Publisher:** Niskala
- **Version:** 1.0.3.0
- **Description:** Niskala 1.0.3 - Secure media application
- **Ikon:** logo Niskala

### 3.3 Uninstall & Data Preservation

Buka **Settings → Apps → Installed apps → Niskala → Uninstall**, atau jalankan pintasan **Uninstall Niskala** di Menu Mulai.

Saat uninstall, hanya file program di `Program Files` dan pintasan yang dihapus. **Data Anda di `%LOCALAPPDATA%\Niskala\` (vault terenkripsi, log, audit) TIDAK dihapus** dan tetap ada untuk instalasi ulang.

### 3.4 Menandatangani (Code Signing)

Penginstal dan executable NISKALA ditandatangani dengan sertifikat code signing. Jika Windows menampilkan peringatan "Windows protected your PC", pilih **More info → Run anyway** atau verifikasi tanda tangan properti berkas.

---

## 4. Memulai Penggunaan

### 4.1 Membuat Vault Baru

1. Jalankan NISKALA dari Menu Mulai atau Desktop.
2. Pada jendela **Vault Picker**, pilih "Create New Vault".
3. Tentukan lokasi folder vault (default: `%LOCALAPPDATA%\Niskala\Vaults\<nama>`).
4. Masukkan password (minimal 12 karakter).
5. Klik **Generate**. NISKALA akan menampilkan **Recovery Key** — 52 karakter Base32 dalam 8 grup.
6. **Salin Recovery Key ke tempat yang aman** (kertas, manager password terenkripsi, dll). Jika hilang, data vault tidak bisa diakses lagi.
7. Ketik kembali 3 grup yang ditunjukkan (grup ke-1, 4, dan 8) untuk memverifikasi Anda telah mencatat kunci dengan benar.
8. Centang "Saya menyimpan Recovery Key dengan aman" lalu klik **Create**.

Vault dibuat dan secara otomatis terbuka. Anda sekarang dapat mengimpor media.

### 4.2 Membuka Vault yang Ada

1. Jalankan NISKALA.
2. Pada **Vault Picker**, pilih vault dari daftar, atau buka berkas `.niskala`.
3. Masukkan password.
4. Klik **Unlock**.

Jika password salah terlalu banyak kali, aplikasi akan mengenakan jeda progresif (1 detik, 2 detik, 4 detik, dst.) sebelum percobaan berikutnya diizinkan.

### 4.3 Menggunakan Recovery Key

Jika Anda lupa password:

1. Pada **Vault Picker** atau jendela unlock, pilih **Recover with Recovery Key**.
2. Masukkan Recovery Key lengkap (52 karakter, spasi diabaikan).
3. Klik **Recover**.

Jika berhasil, vault akan terbuka dan Anda dapat segera mengubah password baru.

---

## 5. Antarmuka Utama

Setelah vault terbuka, jendela utama menampilkan:

| Panel | Fungsi |
|-------|--------|
| **Dashboard** | Statistik vault: total foto, video, kategori, ukuran, impor terakhir, dan status integritas. |
| **Gallery** | Daftar semua objek media yang diimpor, dengan thumbnail dan kategori. |
| **Image Viewer** | Melihat foto yang diimpor (didekripsi dari memori). |
| **Video Player** (LibVLC) | Memutar video yang diimpor langsung dari stream terdekripsi di memori (tanpa plaintext di disk). Klik item video di Gallery untuk membuka jendela pemutar. Kontrol: putar otomatis, Jeda/Lanjut, Stop, dan teks posisi. |
| **Security Center** | Pemindaian integritas objek, statistik enkripsi, dan manajemen kunci. |
| **Backup & Restore** | Membuat dan memulihkan cadangan vault terenkripsi. |
| **Change Password** | Mengganti password tanpa mengenkripsi ulang media. |
| **Secure Trash** | Melihat dan mengelola objek yang dihapus (soft delete). |

---

## 6. Fitur Utama

### 6.1 Mengimpor Media

1. Di **Gallery**, klik **Import**.
2. Pilih satu atau lebih berkas foto/video.
3. NISKALA akan mengenkripsi setiap berkas dengan kunci unik dan menyimpan metadata di database terenkripsi.
4. Proses impor adalah atomik — jika gagal di tengah jalan, tidak akan ada berkas setengah jadi yang tersisa.

### 6.2 Melihat dan Memutar Media

- **Foto:** Klik item di Gallery untuk membuka Image Viewer. Foto didekripsi ke memori dan ditampilkan.
- **Video:** Klik item video di Gallery untuk membuka jendela Video Player (LibVLC). Video di-stream langsung dari memori terdekripsi — tidak pernah ditulis sebagai plaintext ke disk. Pemutar memulai otomatis; gunakan tombol Jeda/Lanjut dan Stop. Format yang didukung tergantung pada demuxer LibVLC (MP4, AVI, MKV, MOV, dll. divalidasi melalui probing kontainer).

### 6.3 Pemindaian Integritas (Security Center)

Buka **Security Center → Scan Integrity**. NISKALA akan memverifikasi SHA-256 setiap chunk ciphertext terhadap manifest. Objek yang rusak (termodifikasi, terpotong) akan ditandai.

### 6.4 Mengganti Password

1. Buka **Change Password**.
2. Masukkan password lama, password baru, dan konfirmasi.
3. Klik **Change**.

**Catatan:** Hanya VMK yang di-wrap ulang dengan kunci enkripsi baru dari password baru. Semua media tetap terenkripsi dengan DEK yang sama — tidak ada re-enkripsi, sehingga proses sangat cepat.

### 6.5 Backup dan Restore

**Membuat cadangan:**
1. Buka **Backup & Restore**.
2. Masukkan password cadangan (bisa berbeda dari password vault).
3. Pilih lokasi file cadangan (`.niskbackup`).
4. Klik **Backup**. Vault header dan semua objek terenkripsi dipaketkan dan dienkripsi AES-256-GCM dengan kunci turunan dari password cadangan.

**Memulihkan cadangan:**
1. Buka **Backup & Restore**.
2. Pilih berkas cadangan.
3. Masukkan password cadangan.
4. Pilih folder tujuan pemulihan.
5. Klik **Restore**. Start aplikasi lagi setelah selesai.

### 6.6 Secure Trash

Objek yang dihapus dipindahkan ke Secure Trash (soft delete). Dari sana Anda dapat:
- **Restore:** mengembalikan objek ke Gallery.
- **Purge:** menghapus permanen dari disk dan database.

### 6.7 Auto-Lock dan Panic Lock

| Fitur | Deskripsi |
|-------|-----------|
| **Manual Lock** | Klik tombol **Lock** di jendela utama. |
| **Panic Lock** | Tekan **Ctrl+Shift+L** — menghentikan video, menutup viewer gambar, dan langsung mengunci vault. |
| **Auto-Lock** | Vault otomatis terkunci setelah periode ketidakaktifan (konfigurable). |
| **Ctrl+L** | Keyboard shortcut untuk manual lock. |

Setelah dikunci, VMK di-zero dari memori dan tidak ada operasi media yang bisa dilakukan sebelum unlock ulang.

---

## 7. Keamanan yang Anda Perlu Tahu

### 7.1 Enkripsi

- **Vault header (v1):** 260 byte, mencakup magic, versi, parameter KDF, salt password & recovery key, VMK yang dibungkus dengan AES-256-GCM, dan checksum SHA-256.
- **Kunci media:** Setiap objek media memiliki DEK 256-bit unik, dienkripsi AES-256-GCM dengan chunking 4 MB. Setiap chunk memiliki nonce dan tag otentikasi sendiri.
- **Kunci derivation:** Argon2id (64 MiB, 3 iterasi, 2 paralel) untuk password dan Recovery Key.

### 7.2 Recovery Key

Recovery Key adalah akses alternatif ke vault Anda. Jika password lupa, gunakan Recovery Key untuk membuka. **Tidak ada cara untuk mereset password tanpa Recovery Key.** Simpan di luar komputer (kertas, password manager, usb terenkripsi).

### 7.3 Apa yang Tidak Dilindungi

- Penyerang dengan akses administrator/kernel pada mesin yang sama (keylogger, dump memori).
- Pagefile, hibernation, atau crash dump yang mungkin menangkap kunci dari memori.
- Forensik SSD wear-leveling (berkas yang dihapus mungkin tetap tercatat di sel flash).
- Tangkapan layar atau perekaman layar yang menunjukkan Recovery Key.

Lihat `docs/SECURITY.md` untuk detail lengkap.

---

## 8. Masalah Umum dan Solusi

| Masalah | Solusi |
|---------|--------|
| "Password salah" meskipun benar | Pastikan Caps Lock mati. Gunakan Recovery Key jika perlu. |
| Vault tidak bisa dibuka (dipakai proses lain) | NISKALA menahan eksklusif pada file header. Tutup instance lain dan coba lagi. |
| Objek terdeteksi rusak | Gunakan Security Center → Scan Integrity. Jika rusak, pulihkan dari backup. |
| Backup gagal dibuat | Pastikan folder tujuan dapat ditulis dan password cadangan diisi. |
| Aplikasi tertutup tiba-tiba | Cek log di `%LOCALAPPDATA%\Niskala\logs\app.log`. |

---

## 9. Lokasi Berkas

| Item | Lokasi default |
|------|----------------|
| Folder data aplikasi | `%LOCALAPPDATA%\Niskala\` |
| Vault | `%LOCALAPPDATA%\Niskala\Vaults\<nama-vault>\` |
| Log aplikasi | `%LOCALAPPDATA%\Niskala\logs\app.log` |
| Audit log | `%LOCALAPPDATA%\Niskala\audit\audit.log` |
| Berkas cadangan | Lokasi yang Anda pilih saat membuat backup (`.niskbackup`) |

---

## 10. Instalasi dan Uninstall

### Menginstal

Jalankan `Niskala.Setup.msi`. Penginstal akan:
- Menyalin executable ke `C:\Program Files\Niskala\`.
- Membuat pintasan Menu Mulai dan Desktop.
- Mendaftar asosiasi berkas `.niskala`.
- Memasang .NET 10 Runtime jika belum tersedia.

### Menghapus

Buka **Settings → Apps → Installed apps → Niskala → Uninstall**, atau jalankan penginstal lagi dan pilih **Uninstall**. Data Anda (di `%LOCALAPPDATA%\Niskala\Vaults\`) **tidak akan dihapus** saat uninstall.

---

## 11. Dukungan

Untuk laporan bugs atau pertanyaan keamanan, lihat `docs/SECURITY.md`. Untuk review keamanan independen sebelum digunakan untuk data sensitif, konsultasikan dengan tim keamanan organisasi Anda.

---

**NISKALA v1.0** — Secure media vault for Windows 11  
Built with .NET 10, WPF, AES-256-GCM, Argon2id, and LibVLC.
