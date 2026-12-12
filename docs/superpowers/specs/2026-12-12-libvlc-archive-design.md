# LibVLC sebagai Arsip Sekali-Ekstrak — Design

Tanggal: 2026-12-12
Status: menunggu persetujuan

## Maksud

Instalasi MSI terasa lambat karena menyalin 450 file, 422 di antaranya plugin
LibVLC (100,8 MB). Kita tetap memutar video secara in-process dari stream
terdekripsi (janji PRD: tanpa plaintext di disk), tetapi LibVLC dikirim sebagai
**satu file arsip** yang diekstrak sekali saat video pertama diputar.

## Tujuan

- MSI menyalin `libvlc.zip` (1 file) alih-alih 422 file; waktu instalasi turun.
- Dukungan format video tidak berubah (isi arsip = folder libvlc yang sekarang).
- Tidak ada perubahan pada jalur keamanan media: tetap `MediaInput` callback
  dari `DecryptedObjectStream`, tanpa file media plaintext.
- Kegagalan ekstraksi memberi pesan jujur (sebab + langkah pemulihan), bukan
  crash.

## Non-tujuan

- Memangkas plugin (itu opsi B; ditolak untuk sekarang).
- Memakai VLC sistem (opsi C) atau pemutar eksternal (opsi D; melanggar PRD).
- Auto-update komponen native.
- Menghapus folder runtime saat uninstall (lihat "Keputusan saya").

## Cara kerja

1. **Build (`build-installer.ps1`)**: setelah publish, kompres
   `installer\temp\publish\libvlc` menjadi `libvlc.zip` di folder publish, lalu
   hapus folder `libvlc` sebelum WiX harvest. WiX otomatis memasukkan satu file.
2. **Runtime (`Niskala.Media`)**: kelas baru `LibVlcRuntime`:
   - `EnsureAvailable()` dipanggil sekali sebelum `new LibVLC(...)`.
   - Target: `%LOCALAPPDATA%\NiskalaData\runtime\libvlc\<versi-app>`.
   - Ekstrak ke folder sementara di dalam target, lalu rename ke `win-x64`
     (hindari folder setengah jadi), tulis penanda `.ready` setelah sukses.
   - Bila `.ready` + `libvlc.dll` ada, langsung pakai (idempoten).
   - Bila arsip hilang/rusak: lempar `LibVlcRuntimeException` dengan copy aman;
     UI menampilkan "Pemutar video belum siap. Jalankan ulang installer Niskala,
     lalu coba lagi."; detail hanya ke `SafeLog` (tanpa path/nama file).
   - Ekstraksi dijalankan di thread background saat pertama dibuka pemutar video;
     UI menampilkan status "Menyiapkan pemutar video…" dan tombol play nonaktif.
3. **Inisialisasi LibVLC**: `Core.Initialize(<folder win-x64 hasil ekstraksi>)`
   sebelum `new LibVLC(...)`, agar libvlc tidak lagi bergantung pada folder
   `libvlc` di samping exe.
4. **Ukuran**: perkiraan MSI tetap ±45 MB (zip terkompresi), tetapi jumlah file
   yang diinstal turun dari ±450 menjadi ±30.

## Keamanan

- Arsip hanya berisi biner LibVLC, tidak pernah menyentuh data pengguna.
- Video tetap didekripsi ke memori dan dialirkan ke libVLC lewat callback; tidak
  ada file media plaintext baru.
- Log tidak memuat path/nama file (tetap lewat `SafeLog`).
- Ekstraksi menulis hanya ke `%LOCALAPPDATA%\NiskalaData\runtime`, folder milik
  pengguna, sehingga tidak butuh elevasi saat aplikasi berjalan.

## Verifikasi

- Test unit `LibVlcRuntime`: ekstrak pertama, panggilan kedua tidak mengekstrak
  ulang, arsip rusak menghasilkan exception bertipe benar, penanda `.ready`
  tidak dibuat saat gagal.
- Build: MSI berisi `libvlc.zip` dan tidak berisi 422 plugin; jumlah file MSI
  turun; MSI tetap signed (skrip yang sama).
- Smoke: aplikasi hidup; foto tetap terbuka; video pertama memicu ekstraksi dan
  pemutar mulai (konfirmasi visual playback tetap catatan manusia seperti
  sebelumnya).

## Keputusan saya (bukan permintaan Anda)

- Ekstraksi **lazy saat video pertama**, bukan saat startup, agar aplikasi tetap
  terbuka cepat.
- Lokasi runtime di `NiskalaData\runtime`, bukan folder instalasi, agar tidak
  butuh admin.
- Folder runtime lama dibiarkan saat uninstall (cache ±100 MB); dicatat di
  `KNOWN_LIMITS.md`.

## Risiko

- Antivirus bisa memindai zip saat ekstraksi pertama (beberapa detik).
- Pemutaran video pertama lebih lambat (ekstraksi ±1–3 detik).
- Bila pengguna menghapus `NiskalaData\runtime` saat aplikasi terbuka, pemutaran
  berikutnya mengekstrak ulang (aman, idempoten).
