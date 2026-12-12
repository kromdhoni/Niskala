# Layar Pemutar Video — Design

**Tanggal:** 2026-12-12
**Status:** disetujui untuk dikerjakan melalui instruksi pengguna "LANJUTKAN"; bentuk UI dipilih oleh agen (jendela terpisah) karena konsisten dengan penampil foto dan paling sedikit mengubah shell.
**Spec terkait:** `docs/superpowers/specs/2026-12-12-libvlc-archive-design.md`, `docs/SPIKE_REPORT.md`, PRD v1.1.

## Intent

Menjadikan pemutaran video benar-benar dapat dijangkau pengguna: klik item video di Gallery membuka pemutar, bukan penampil gambar. Sekaligus memperbaiki tiga hal yang menghambat kecepatan/keamanan:

1. Opsi spike `:demux=avi` masih memaksa demuxer AVI, sehingga MP4/MOV/MKV berisiko gagal.
2. Runtime LibVLC baru disiapkan saat klik pertama (±1,8 detik, membekukan UI).
3. Instance `LibVLC` dibuat ulang untuk setiap video dan tidak ada pembatasan jaringan/metadata.

## Keputusan

- **Jendela terpisah** `VideoPlayerView`, mengikuti pola `ImageViewerView` (non-modal, Owner = shell). Alasan: konsisten, tidak mengubah tata letak shell, dan lock/panic sudah punya jalur menutup jendela turunan.
- **Routing** berdasarkan `ObjectRecord.ContentType`: `video/*` → pemutar video, selain itu → penampil gambar (perilaku lama, termasuk fallback untuk tipe lama/audio).
- **Host video**: `WindowsFormsHost` + `System.Windows.Forms.Panel`; `Panel.Handle` diberikan ke `IVlcMediaPlayer.Play`. Proyek belum memakai `LibVLCSharp.WPF`, dan abstraksi pemutar memang berbasis HWND.
- **Kontrol v1**: putar otomatis, Jeda/Lanjut, Stop, teks posisi (mm:ss), status jujur. Tidak ada seek bar, volume, subtitle, atau fullscreen pada versi ini.
- **Persiapan asinkron**: pembuatan pemutar (ekstraksi + inisialisasi native) dijalankan di thread latar; `Play(hwnd)` di UI thread. Status "Menyiapkan pemutar video…" tampil selama itu.
- **Warm-up**: setelah vault terbuka, runtime LibVLC disiapkan di latar belakang (best-effort, gagal senyap + log tipe). Klik pertama tidak lagi menunggu ekstraksi.
- **Satu instance `LibVLC` per proses** (opsi tetap: `--no-video-title-show`, `--no-metadata-network-access`, `--no-sub-autodetect-file`), dipakai bersama semua `MediaPlayer`.
- **Tanpa opsi demux paksa**: VLC melakukan probing container dari callback stream.
- **Lock**: shell menghentikan pemutar saat lock idle maupun panic; menutup jendela video selalu `StopAndRelease`.
- **Versi rilis**: 1.0.17.0 (bump satu paket), UpgradeCode tidak berubah.

## Non-goals

- Memutar audio sebagai pratinjau (tetap jatuh ke penampil gambar dengan pesan lama).
- Host pemutar out-of-process (rekomendasi bersyarat spike; ditunda).
- Transcoder/konversi format, subtitle, playlist.

## Risiko dan batas yang diakui

- Dukungan format bergantung pada LibVLC dan probing; diverifikasi dengan MP4 + AVI nyata. MKV/MOV mengandalkan demuxer bawaan VLC.
- `WindowsFormsHost` pada DPI fraksional dapat membuat tepi video kurang tajam; konten video sendiri dirender LibVLC.
- Belum ada verifikasi visual oleh manusia di UI aplikasi pada mesin uji; bukti otomatis = unit test, harness pemutaran, dan smoke launch. Dicatat di `KNOWN_LIMITS.md`.
- Menutup jendela saat persiapan berlangsung: pemutar yang selesai dibuat setelah jendela ditutup langsung dibuang (generation counter).

## Review focus

1. Klik video saat runtime belum siap → copy pemulihan, bukan crash/freeze.
2. Tutup jendela saat "Menyiapkan…" → tidak ada pemutaran hantu setelah jendela hilang.
3. Lock/panic saat video berjalan → audio/video berhenti dan stream tidak dipakai lagi.
4. MP4 (bukan AVI) benar-benar terdemux tanpa opsi paksa.
5. Item non-video (foto/tipe lama) tetap membuka penampil gambar seperti sebelumnya.
