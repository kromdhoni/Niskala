# NISKALA
## Product Requirements Document (PRD)

**Versi:** 1.1
**Tanggal:** 7 Desember 2026
**Platform:** Windows Desktop
**Status:** Product Specification
**Kategori:** Private Encrypted Media Management

**Tagline:** Your Memories. Your Privacy. Your Sanctuary.

---

# 1. Visi Produk

NISKALA adalah aplikasi desktop Windows untuk menyimpan, mengelola, melihat, dan melindungi foto serta video pribadi menggunakan teknologi enkripsi modern.

NISKALA dirancang sebagai ruang penyimpanan digital pribadi yang mengutamakan keamanan data, privasi, kemudahan penggunaan, dan pengalaman visual premium.

Aplikasi harus beroperasi secara offline-first. Password, master key, dan konten pribadi tidak boleh dikirim ke server eksternal.

## 1.1 Tujuan

- Melindungi foto dan video menggunakan enkripsi AES-256-GCM.
- Mengamankan akses melalui autentikasi password.
- Mengelola media berdasarkan kategori.
- Menampilkan foto tanpa membuat salinan plaintext di disk.
- Memutar video melalui mekanisme streaming terdekripsi.
- Menyediakan backup dan pemulihan terenkripsi.
- Meminimalkan paparan informasi sensitif pada sistem operasi.

## 1.2 Prinsip Produk

1. Privacy by Design.
2. Security by Default.
3. Local-first Architecture.
4. Zero-knowledge terhadap server eksternal.
5. Authenticated Encryption.
6. Secure Key Management.
7. Minimal Data Exposure.
8. Transparent Security Limitations.

Istilah Zero-Knowledge di sini berarti tidak ada server eksternal NISKALA yang menerima atau mengetahui password, kunci, dan isi media. Istilah ini bukan jaminan terhadap malware atau administrator yang memiliki akses ke perangkat ketika aplikasi terbuka.

# 2. Identitas Produk

| Elemen | Spesifikasi |
|---|---|
| Nama aplikasi | NISKALA |
| Nama paket | Niskala |
| Platform | Windows Desktop |
| Bahasa antarmuka | Indonesia dan Inggris (dapat dikembangkan) |
| Tema | Dark Premium |
| Warna utama | Emerald Green |
| Warna sekunder | Obsidian Black |
| Warna aksen | Silver |
| Logo | Monogram N |
| Gaya visual | Minimalis, modern, futuristik |
| Kategori | Private Encrypted Media Application |

# 3. Target Pengguna

NISKALA ditujukan untuk pengguna pribadi yang ingin:

- Menyimpan foto dan video sensitif.
- Memisahkan media pribadi dari galeri umum.
- Melindungi koleksi media dari akses tanpa izin.
- Mengelola media secara terorganisasi.
- Memiliki backup terenkripsi.
- Mengontrol sendiri akses dan pemulihan data.

# 4. Teknologi yang Direkomendasikan

## 4.1 Stack Utama

| Komponen | Teknologi |
|---|---|
| Bahasa pemrograman | C# |
| Framework | .NET 10 LTS |
| Desktop UI | WPF |
| Arsitektur | Clean Architecture + MVVM |
| Database | SQLite |
| Data access | Microsoft.Data.Sqlite |
| Password KDF | Argon2id |
| Enkripsi media | AES-256-GCM |
| Hash | SHA-256 |
| Dependency Injection | Microsoft.Extensions.DependencyInjection |
| Logging | Serilog dengan redaksi informasi sensitif |
| Image rendering | WPF BitmapSource |
| Video rendering | Media Foundation atau LibVLCSharp |
| Unit testing | xUnit |
| Installer | MSIX atau WiX |

Catatan: Windows 11 menjadi target utama. Dukungan Windows 10 harus ditentukan berdasarkan versi sistem operasi, runtime, dan hasil pengujian aktual.

## 4.2 Persyaratan Kriptografi

- AES-256-GCM untuk enkripsi terautentikasi.
- Argon2id untuk derivasi kunci dari password.
- Salt acak minimal 16 byte.
- Password tidak disimpan sebagai plaintext.
- Master key dibuat secara acak dengan entropi 256 bit.
- Data Encryption Key (DEK) terpisah untuk setiap objek media.
- Key Encryption Key (KEK) diturunkan dari password melalui Argon2id.
- Nonce tidak boleh digunakan kembali pada kunci yang sama.
- Seluruh metadata sensitif wajib dienkripsi.
- Format penyimpanan harus memiliki versioning.

Parameter Argon2id awal yang perlu diukur melalui benchmark:

- Memory: 64 MiB.
- Iterations: 3.
- Parallelism: 2.
- Output: 32 byte.

Parameter final wajib disesuaikan dengan kemampuan perangkat dan threat model.

# 5. Arsitektur Keamanan dan Key Hierarchy

NISKALA menggunakan hierarki kunci:

**Password → Argon2id → KEK → Wrapped Master Key → Vault Master Key → DEK per media → AES-256-GCM**

## 5.1 Key Management

- Password digunakan untuk memperoleh KEK.
- KEK digunakan untuk membuka Vault Master Key.
- Vault Master Key dibuat secara acak dan tidak diturunkan langsung dari password.
- Setiap objek media memiliki DEK tersendiri.
- DEK disimpan dalam keadaan terenkripsi.
- Penggantian password tidak mengharuskan enkripsi ulang seluruh media.
- Key rotation harus didukung dengan prosedur aman.

## 5.2 Recovery Key

NISKALA harus menyediakan Recovery Key yang:

- Dibuat secara acak dengan entropi tinggi.
- Ditampilkan satu kali saat pembuatan vault.
- Dapat digunakan untuk membuka kembali master key.
- Dapat disimpan secara offline.
- Tidak disimpan dalam bentuk plaintext pada perangkat.
- Diuji melalui simulasi pemulihan.

Recovery Key bukan backdoor. Siapa pun yang menguasainya berpotensi mendapatkan akses ke data.

## 5.3 Chunked Encryption

File besar harus dienkripsi secara bertahap, bukan dimuat seluruhnya ke RAM.

Spesifikasi:

- Ukuran chunk awal 4 MiB.
- Setiap chunk memiliki autentikasi GCM.
- AAD mengikat Vault ID, Object ID, versi format, dan indeks chunk.
- Nonce harus unik untuk setiap operasi enkripsi dengan DEK yang sama.
- Skema nonce harus aman terhadap restart dan crash.
- Manifest akhir harus terautentikasi untuk mendeteksi penghapusan, pemotongan, perubahan urutan, atau penggantian chunk.

Untuk impor yang dilanjutkan setelah crash, jangan pernah mengulang nonce. Gunakan DEK baru atau alokasi nonce yang terbukti belum pernah digunakan.

# 6. Fitur Utama

## 6.1 Authentication & Lock Screen

- Pembuatan vault baru.
- Login dengan password.
- Minimum password 12 karakter; rekomendasi 16 karakter atau lebih.
- Progressive delay setelah kesalahan login.
- Auto-lock setelah idle.
- Manual lock.
- Lock saat Windows session terkunci.
- Opsi lock ketika aplikasi diminimalkan.
- Tidak menampilkan konten sebelum autentikasi berhasil.

Progressive delay merupakan perlindungan antarmuka, bukan pengganti perlindungan terhadap serangan offline.

## 6.2 Dashboard

Menampilkan:

- Total foto.
- Total video.
- Total kategori.
- Kapasitas penyimpanan.
- Aktivitas impor terakhir.
- Status backup.
- Status integritas.
- Status keamanan.

Dashboard tidak boleh menampilkan nama media sensitif dalam notifikasi Windows atau log.

## 6.3 Category Management

Kategori default:

- Photos.
- Videos.
- Documents.
- Archives.
- Others.

Fitur:

- Tambah kategori.
- Ubah nama kategori.
- Hapus kategori.
- Pindahkan media.
- Ikon kategori.
- Filter dan pencarian.

Metadata kategori wajib dienkripsi.

## 6.4 Media Import

Fitur:

- Impor satu file.
- Impor banyak file.
- Impor folder.
- Drag and drop.
- Deteksi tipe file berdasarkan konten, bukan hanya ekstensi.
- Pemeriksaan ukuran dan kerusakan file.
- Progress indicator.
- Cancel import.
- Duplicate detection.
- SHA-256 untuk pemeriksaan integritas sumber.
- Enkripsi secara streaming.
- Verifikasi hasil enkripsi.
- Atomic transaction.
- Recovery setelah proses impor terhenti.

File sumber tidak boleh dihapus otomatis setelah impor. Penghapusan hanya boleh dilakukan melalui tindakan terpisah setelah verifikasi dan konfirmasi pengguna.

## 6.5 Photo Gallery

Fitur:

- Grid gallery.
- Photo detail.
- Zoom in/out.
- Fullscreen.
- Next/previous.
- Rotate.
- Slideshow.
- Resolusi dan ukuran.
- Favorite.
- Filter kategori.
- Search.
- Thumbnail terenkripsi.

Foto harus didekripsi ke buffer memori untuk ditampilkan. Tidak boleh ada cache plaintext di disk.

## 6.6 Video Player

Fitur:

- Play/pause.
- Timeline.
- Seek.
- Volume.
- Fullscreen.
- Playback speed.
- Subtitle.
- Informasi video.
- Dukungan format yang ditentukan berdasarkan hasil pengujian.

Persyaratan kritis:

- Video diputar melalui decrypted streaming adapter atau virtual file provider.
- Tidak mengekstrak seluruh video menjadi file plaintext.
- Mendukung random access dan seeking.
- Buffer memori harus dibatasi.
- Playback dihentikan ketika vault terkunci.
- Decoder crash harus ditangani dengan aman.
- Harus diuji agar media player tidak membuat cache plaintext di disk.

Jika framework yang dipilih diam-diam membuat file plaintext atau cache, implementasinya tidak boleh dinyatakan memenuhi persyaratan keamanan.

## 6.7 Search & Filter

Pencarian berdasarkan:

- Nama file.
- Kategori.
- Jenis media.
- Tanggal impor.
- Ukuran.
- Favorite.

Indeks pencarian sensitif harus dienkripsi atau hanya dibangun dalam memori setelah autentikasi. Jangan mendaftarkan media ke Windows Search.

## 6.8 File Management

- Rename.
- Move.
- Delete.
- Favorite.
- Multi-select.
- Detail informasi.
- Export.
- Integrity verification.
- History.

Export wajib melalui konfirmasi. Re-authentication dapat diwajibkan berdasarkan tingkat keamanan.

## 6.9 Backup & Restore

- Full backup.
- Incremental backup.
- Backup ke HDD atau USB.
- Encrypted backup.
- Backup verification.
- Restore.
- Scheduled local backup.
- Backup history.
- Recovery test.

Backup harus memiliki perlindungan kunci yang dapat dipulihkan secara independen dari satu password utama.

## 6.10 Settings

- Auto-lock timeout.
- Change password.
- Recovery Key management.
- High security mode.
- Lock on Windows session lock.
- Idle timeout.
- Export confirmation.
- Delete confirmation.
- Backup settings.
- Temporary memory settings.
- Integrity scanner.

# 7. Lima Pilar Keamanan Tambahan

## 7.1 Key Hierarchy

Implementasi harus menggunakan KEK, Vault Master Key, dan DEK terpisah. Rotasi password tidak perlu mengenkripsi ulang seluruh media.

## 7.2 Chunked Streaming Encryption

Enkripsi dan dekripsi dilakukan bertahap dengan nonce unik, autentikasi per chunk, serta manifest akhir yang terautentikasi.

## 7.3 Recovery Key

Pemulihan harus dapat dilakukan tanpa mengandalkan server. Uji recovery wajib dilakukan pada perangkat atau lingkungan berbeda.

## 7.4 Memory, Clipboard, Cache & Temporary Protection

- Membersihkan buffer kunci menggunakan ZeroMemory jika memungkinkan.
- Meminimalkan masa hidup password dan key.
- Tidak menyimpan thumbnail plaintext.
- Menghindari nama file sensitif pada log.
- Menghentikan media ketika lock.
- Menghapus buffer aplikasi yang dapat dibersihkan.
- Meminimalkan paparan pagefile, crash dump, dan clipboard.

SecureString bukan perlindungan memori yang sempurna. Aplikasi tidak boleh menjanjikan penghapusan seluruh jejak RAM, GPU, pagefile, atau salinan internal runtime.

## 7.5 Integrity Monitoring & Audit

Pemeriksaan:

- Tag autentikasi.
- Header dan manifest.
- Ukuran file.
- Jumlah chunk.
- Missing object.
- Konsistensi database.
- Riwayat impor.
- Validitas backup.

Audit event:

- Login berhasil/gagal.
- Lock.
- Password change.
- Recovery.
- Import/export.
- Integrity scan.
- Restore.

Log tidak boleh memuat password, kunci, konten, atau nama file sensitif. Hash-chain pada log lokal membantu mendeteksi sebagian perubahan, tetapi tidak menjamin perlindungan terhadap rollback seluruh penyimpanan.

# 8. Fitur Keamanan Lanjutan

| Fitur | Prioritas |
|---|---|
| Panic Lock | P0 |
| Security Center | P0 |
| Integrity Scanner | P0 |
| Recovery Key | P0 |
| Encrypted Backup | P0 |
| Secure Export | P1 |
| Key Rotation | P1 |
| Secure Trash | P1 |
| Auto Backup | P1 |
| Duplicate Detection | P2 |
| Decoy Vault | P2 |
| Multi-Vault | P2 |

Panic Lock menggunakan shortcut Ctrl+Shift+L untuk menghentikan playback, menutup viewer, menghentikan operasi kunci yang sedang berjalan jika aman, membersihkan buffer yang dapat dibersihkan, dan mengunci aplikasi.

Panic Lock bukan fitur penghapusan data atau jaminan menghilangkan jejak sebelumnya.

Decoy Vault tidak boleh dipasarkan sebagai plausible deniability yang terjamin.

# 9. Struktur Penyimpanan

Direktori data yang disarankan:

```
NiskalaData/
- vault.header
- database/
  - vault.db
- objects/
  - 00/
  - 01/
- thumbnails/
- backups/
- transactions/
```

Database menggunakan SQLite, tetapi enkripsi aplikasi wajib melindungi seluruh metadata sensitif.

Perhatikan:

- Database utama.
- WAL.
- Journal.
- Temporary database.
- Search index.
- Backup database.

Semua file sampingan yang berpotensi menyimpan metadata sensitif harus masuk dalam desain perlindungan.

## 9.1 Format Object

Setiap objek harus memiliki:

- Format version.
- Vault ID.
- Object ID.
- Algorithm identifier.
- Chunk size.
- Nonce scheme.
- Encrypted content chunks.
- Authentication tags.
- Authenticated final manifest.

Header yang tidak dienkripsi harus divalidasi dan diikat ke autentikasi melalui AAD.

# 10. Struktur Arsitektur Proyek

```
Niskala/
- src/
  - Niskala.Desktop/
    - Views/
    - ViewModels/
    - Controls/
    - Themes/
    - Resources/
  - Niskala.Application/
    - Services/
    - Interfaces/
    - DTOs/
    - UseCases/
  - Niskala.Domain/
    - Entities/
    - Enums/
    - Contracts/
  - Niskala.Security/
    - KeyDerivation/
    - KeyManagement/
    - Encryption/
    - Authentication/
    - MemoryProtection/
  - Niskala.Storage/
    - Database/
    - Repositories/
    - MediaStorage/
    - Backup/
  - Niskala.Media/
    - ImageViewer/
    - VideoPlayer/
    - Thumbnail/
    - Streaming/
- tests/
  - UnitTests/
  - IntegrationTests/
  - SecurityTests/
  - PerformanceTests/
- docs/
  - PRD.md
  - SECURITY.md
  - ARCHITECTURE.md
  - USER_GUIDE.md
```

# 11. User Interface & Design System

Arah desain: Dark Premium Security Interface.

Warna:

- Obsidian Black sebagai background.
- Emerald Green sebagai primary accent.
- Silver sebagai secondary accent.
- Kontras teks harus memenuhi aksesibilitas.

Navigasi:

1. Dashboard.
2. My Media.
   - All Media.
   - Photos.
   - Videos.
   - Documents.
   - Favorites.
   - Secure Trash.
3. Media Management.
   - Import.
   - Export.
   - Storage Info.
4. Security Center.
   - Encryption Status.
   - Integrity Scanner.
   - Key Management.
   - Security Events.
5. Backup & Recovery.
6. Settings.
   - General.
   - Security.
   - Privacy.
   - Appearance.
   - About.

# 12. Non-Functional Requirements

- Offline-first.
- Target Windows 11.
- Tidak mengirim password dan konten ke server.
- Tidak menyimpan media plaintext di folder vault.
- UI tidak boleh freeze saat proses impor.
- Streaming untuk file besar.
- RAM penggunaan harus dibatasi.
- Auto-lock dapat diatur 1–30 menit.
- Crash recovery.
- Backup dan restore teruji.
- Tidak ada rahasia di log.
- Format penyimpanan memiliki versioning.
- Mendukung aksesibilitas.
- Dependency harus dipelihara dan diaudit.

Target performa awal, yang wajib dibuktikan melalui benchmark:

- Dashboard kurang dari 3 detik untuk 10.000 item pada perangkat referensi.
- Thumbnail cache kurang dari 500 ms.
- Tidak ada operasi file besar yang memblokir UI.
- Auto-lock dieksekusi maksimal 15 detik setelah batas idle terlampaui.
- Backup dapat dilanjutkan setelah gangguan jika desainnya mendukung.

# 13. Threat Model & Limitations

Ancaman yang harus ditangani:

- Password guessing.
- Pencurian perangkat atau disk.
- Modifikasi ciphertext.
- Kebocoran metadata.
- Temporary file leakage.
- Database corruption.
- Kehilangan key.
- Backup theft.
- App tampering.
- Storage rollback.

Batas perlindungan:

- Malware dengan hak administrator.
- Keylogger.
- Screen recording.
- OS capture.
- Akses RAM ketika vault terbuka.
- Serangan fisik tingkat lanjut.
- Kehilangan data tanpa backup.

NISKALA berfokus pada perlindungan data saat tersimpan dan pengurangan paparan ketika aplikasi digunakan. Tidak ada klaim bahwa aplikasi dapat melindungi data dari semua ancaman pada perangkat yang telah dikompromikan.

Penghapusan file pada SSD tidak dapat dijamin menghapus seluruh salinan fisik melalui penghapusan biasa. Jangan menjanjikan secure erase forensik.

# 14. Testing & Quality Assurance

## 14.1 Unit Testing

- Argon2id derivation.
- AES-GCM encryption/decryption.
- Nonce uniqueness.
- Wrong password.
- Tamper detection.
- Key clearing.
- Repository.
- Manifest validation.
- Backup.
- Recovery.

## 14.2 Security Testing

- Password salah.
- Modifikasi ciphertext.
- Modifikasi header.
- Penghapusan chunk.
- Reordering chunk.
- Truncation.
- Crash saat impor.
- Lock ketika video berjalan.
- Windows session lock.
- Recovery Key salah.
- Backup rusak.
- Pemeriksaan temporary file.
- Database WAL dan journal.
- Pemeriksaan log dan crash dump.
- Dua proses membuka vault yang sama.

## 14.3 Chaos Testing

- Power loss ketika impor.
- Force close.
- Disk penuh.
- File sumber menghilang.
- USB terputus saat backup.
- Database corruption.
- Restore terputus.
- Restart ketika vault terbuka.

# 15. Roadmap Pengembangan

**Phase 1 — Security Foundation**

- Project setup.
- Authentication.
- Argon2id.
- Key hierarchy.
- AES-256-GCM.
- Recovery Key.

**Phase 2 — Secure Storage Engine**

- SQLite.
- Encrypted object storage.
- Chunked encryption.
- Atomic import.
- Integrity manifest.

**Phase 3 — Media Experience**

- Dashboard.
- Gallery.
- Image viewer.
- Video streaming.
- Category management.
- Search.

**Phase 4 — Advanced Security**

- Security Center.
- Panic Lock.
- Backup & Restore.
- Key rotation.
- Integrity scanner.
- Secure Trash.

**Phase 5 — Quality & Release**

- Integration tests.
- Security tests.
- Performance tests.
- Dependency audit.
- Installer.
- Code signing.
- Documentation.
- Release acceptance.

# 16. Release Acceptance Criteria

NISKALA tidak boleh dinyatakan production-ready sebelum seluruh persyaratan berikut dibuktikan:

1. AES-256-GCM berjalan sesuai spesifikasi.
2. Argon2id dan key hierarchy telah diuji.
3. Recovery Key berhasil digunakan dalam simulasi pemulihan.
4. Tidak ada nonce reuse.
5. Media besar dapat diproses secara streaming.
6. Video tidak membuat plaintext cache di disk.
7. Metadata database terlindungi.
8. Auto-lock dan Panic Lock teruji.
9. Crash recovery berhasil.
10. Backup dan restore menghasilkan data yang identik.
11. Integrity scanner dapat mendeteksi manipulasi objek.
12. Tidak ada password atau key dalam log dan konfigurasi.
13. Security testing dan dependency audit selesai.
14. Installer dan executable ditandatangani.
15. Dokumentasi keamanan dan pemulihan tersedia.

Selain pengujian internal, aplikasi memerlukan peninjauan keamanan independen sebelum diklaim memiliki tingkat keamanan tinggi.

# 17. Instruksi Utama untuk AI Developer

Bertindak sebagai Senior Software Architect, Senior C# Developer, dan Application Security Engineer.

Bangun aplikasi desktop Windows bernama **NISKALA** berdasarkan PRD ini.

Ketentuan wajib:

- Gunakan C# dan WPF dengan .NET 10.
- Terapkan Clean Architecture dan MVVM.
- Pisahkan Domain, Application, Security, Storage, Media, dan Presentation.
- Gunakan AES-256-GCM dan Argon2id melalui implementasi library yang teruji.
- Terapkan key hierarchy dengan random 256-bit Vault Master Key.
- Gunakan DEK terpisah untuk setiap objek media.
- Pastikan nonce uniqueness secara matematis dan operasional.
- Enkripsi seluruh metadata sensitif.
- Gunakan authenticated chunk streaming.
- Jangan membuat file media plaintext di folder vault.
- Jangan menyimpan password atau key dalam plaintext.
- Implementasikan Recovery Key.
- Terapkan auto-lock dan Panic Lock.
- Gunakan asynchronous processing agar UI tetap responsif.
- Terapkan atomic transaction dan crash recovery.
- Sediakan unit, integration, security, dan performance tests.
- Dokumentasikan threat model dan keterbatasan keamanan.
- Jangan mengklaim production-ready tanpa bukti build, test, dan security review.

Kerjakan secara bertahap. Setiap fase wajib memiliki kode yang dapat dibangun, pengujian, dokumentasi, dan laporan hasil.

Hasil akhir yang harus disediakan:

- Visual Studio Solution.
- Source code lengkap.
- Installer Windows.
- Unit dan integration tests.
- Security test report.
- Architecture documentation.
- Security documentation.
- User guide.
- Release checklist.

**Prinsip utama: Security First, Privacy Always, No False Security Claims.**
