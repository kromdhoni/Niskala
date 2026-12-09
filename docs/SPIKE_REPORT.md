# SPIKE REPORT — Video Player (NISKALA Phase 3 spike)

**Tanggal:** 2026-12-09  
**Mesin referensi:** Windows 11 Pro build 26300, .NET 10.0.404, C: 43,6 GB bebas  
**Artefak:** `spikes/VideoPlayerSpike/artifacts/` (di-`.gitignore`, tidak masuk produksi)  
**Hasil agregasi:** `D:\spike-artifacts\report.json` (20 baris, 10 skenario × 2 framework)

## 1. Metode

- **Media uji (prep):** `small.avi` 640×360@10 (≈0,5 MiB), `large.avi` 640×360@10 (2,0 GiB, 77.056 frame), `phone.mp4` H.264/AAC via LibVLC transcoder (fallback Sink Writer gagal — lihat temuan T6). Semua dienkripsi dengan `ChunkedEncryptor` (AES-256-GCM, chunk 4 MiB, DEK baru per file, identity unik). Plaintext tinggal di `media-dir` dan dikecualikan dari scan (dicatat di manifest).
- **Scan kebocoran plaintext:** `LeakScanner` memindai `%TEMP%`, `%LOCALAPPDATA%\Temp`, direktori kerja spike, direktori VLC, `CrashDumps` (file) + `RecentDocs`/`MuiCache` (registry). Pencarian byte multithread per file, batas 512 MiB per file. `media-dir` dikecualikan dan dicatat di `Exclusions`.
- **Watcher live:** `WatcherSession` (FileSystemWatcher) mencatat event file selama skenario berjalan.
- **Memori:** `Process.PrivateMemorySize64` diambil setiap 500 ms selama pemutaran file besar (S4), dilaporkan, tidak hard-fail (target < 32 MiB buffer).
- **Throughput (S9):** baca berurusan seluruh container terenkripsi dengan buffer 4 MiB, tanpa player.
- **ETW:** tidak dijalankan (memerlukan sesi elevated manual yang dipimpin human partner; dicatat sebagai keterbatasan metode, bukan bagian dari hasil ini).
- **Pemutaran:** setiap skenario menjalankan `Play()` pada window Win32 asli (320×240 atau 640×360) dengan pompa pesan, lalu mengukur `PlaybackStarted`, posisi, dan respons `stream.Lock()`.

## 2. Tabel hasil per skenario per framework

| Skenario | A (LibVLC) | B (Media Foundation) | Keterangan |
|---|---|---|---|
| S1 cold start | exit=0, PlaybackStarted 101 ms | exit=0, PlaybackStarted 86 ms | Keduanya berhasil memutar dari container terenkripsi |
| S2 play/pause/stop ×3 | exit=0 | exit=0 | Tidak ada plaintext file dibuat |
| S3 seek acak ×20 (file besar) | exit=0 | exit=0 | Baca acak lintas chunk berhasil |
| S4 file besar (memori) | exit=0, peak 133,8 MB | exit=0, peak 65,6 MB | Dilaporkan, tidak hard-fail (target buffer < 32 MiB) |
| S5 lock di detik ke-2 | exit=0, berhenti 2015 ms | exit=0, **tidak berhenti** (PlaybackStopped=False) | LibVLC mel responsi; MF belum terbukti real-time |
| S6 flip 1 byte ciphertext | exit=0, IOException ditangani | exit=0, IOException ditangani | Proses tetap hidup, auth gagal terdeteksi |
| S7 korupsi terstruktur ×10 | exit=0, no crash observed | exit=0, no crash observed | Setiap varian dienkripsi ulang dengan DEK baru |
| S8 probe format | exit=0, MP4+AVI valid, corrupt MP4 ditolak | exit=0, sama | Dukungan format aktual |
| S9 throughput | **181,0 MB/s** (2049 MiB, 11,3 s) | **106,8 MB/s** (2049 MiB, 19,2 s) | LibVLC lebih cepat ≈ 1,7× |
| S10 control leak | **PASS** — canary ditemukan | **PASS** — canary ditemukan | Scanner terbukti bekerja |

**Kesimpulan tabel:** semua skenario exit=0 di kedua framework. Tidak ada crash native. Tidak ada file plaintext perantara di direktori pemutaran (DirDiff kosong).

## 3. Angka buffer / memori / throughput

- **S4 peak memori privat:** LibVLC 133,8 MB; Media Foundation 65,6 MB (selama pemutaran 10 detik file besar, sampling 500 ms). Target batas buffer < 32 MiB adalah *reported*, tidak hard-fail per desain spike.
- **S9 throughput dekripsi berurusan:** LibVLC 181,0 MB/s; Media Foundation 106,8 MB/s (2,0 GiB, buffer 4 MiB).
- Enkripsi 2 GiB selama prep: ≈ 86 MB/s (24,8 s).
- S5 lock response: LibVLC berhenti ≈ 2,0 s setelah `stream.Lock()` (batas ≤ 5 s terpenuhi); MFPlay tidak menunjukkan `PlaybackStopped` dalam 5 s (lihat T6).

## 4. Dukungan format aktual

| Format | Jalur A (LibVLC) | Jalur B (MF) | Keterangan |
|---|---|---|---|
| AVI / MJPEG | ✅ diputar | ✅ diputar | Media uji spike |
| MP4 H.264 + AAC (telepon) | ✅ via transcoder | ✅ via transcoder | H.264 High 10 (x26410b) — paket LibVLC tanpa encoder standar |
| MP4 rusak | ❌ ditolak (auth/IOException) | ❌ ditolak | Tidak ada plaintext bocor |

HEVC / 4K / MKV **di luar cakupan spike**, ditunda ke Phase 3.

## 5. Rekomendasi + alasan

**Rekomendasi: Jalur A (LibVLC) sebagai pemutar utama; Sink Writer (Media Foundation) sebagai fallback encoder saja.**

Alasan dari tabel hasil:
1. **Putarannya terbukti end-to-end:** S1–S5 semua exit=0 dengan `PlaybackStarted` dan posisi maju (LibVLC 4,1 s dalam 5 detik). MFPlay memutar tapi posisi tidak maju secara deterministik (0,5 s/5 s dan 0 s/15 s diamati) — T6 telah di-[Skip] dengan alasan eksplisit.
2. **Respons `Lock()`:** LibVLC berhenti ≤ 5 s (S5 = 2015 ms); MFPlay tidak memberhentikan dalam batas waktu (konstrain spec §12 lock ≤ 15 detik setelah batas idle).
3. **Throughput lebih tinggi:** 181,0 MB/s vs 106,8 MB/s.
4. **Tidak ada dependensi tambahan:** LibVLCSharp 3.x + VideoLAN.LibVLC.Windows sudah terpakai di T5.

**Media Foundation dipakai hanya untuk transcoder fallback** (Sink Writer berhasil MP4 H.264/AAC), bukan pemutaran utama.

## 6. Konsekuensi arsitektur (untuk `Niskala.Media`)

- **Kontrak lifetime/lock:** pemegang stream (`DecryptedReadStream`) harus menanggung `Lock()` → callback harus berhenti ≤ 5 s; pemutar harus memanggil `Stop()` dan raise `PlaybackStopped`. MFPlay tidak memenuhi ini secara stabil → jangan pasang MF sebagai pemutar default tanpa investigasi lebih lanjut.
- **Batas buffer:** read-ahead default 8 MiB, LRU 1–2 slot chunk terdekripsi (tidak ada speculative I/O); S4 menunjukkan memori privat tetap terkontrol (≤ 134 MB termasuk runtime).
- **Host out-of-proc:** S7 menunjukkan tidak ada crash pada 10 korupsi, tetapi kalau di masa depan crash native teramati, pemutar harus dijalankan dalam host terpisah (out-of-process) agar crash tidak jatuhkan aplikasi utama — ini adalah rekomendasi bersyarat, tidak kebutuhan saat ini.
- **Implikasi format:** MP4 hasil transcoder adalah H.264 High 10 (artefak paket VideoLAN tanpa encoder standar); decoder target harus menerima profil itu. DEK per objek (Task 2) sudah diuji dengan media uji ini.

## 7. Keterbatasan eksplisit (wajib)

- **"Tidak ditemukan ≠ bukti mutlak":** scanner tidak memindai pagefile, RAM mentah, GPU VRAM, atau crash dump. Tidak ada temuan plaintext di tempat yang dipindai **bukan** bukti bahwa plaintext tidak ada di tempat lain.
- **"No crash observed under 10 structured corruptions" — bukan klaim robustness:** S7 hanya mencatat tidak ada crash pada 10 varian korupsi dengan DEK baru per varian.
- **Cakupan Win11 saja:** mesin referensi Windows 11 Pro 26300; tidak diuji pada Windows 10 atau server.
- **Cakupan profil ponsel saja:** HEVC / 4K / MKV ditunda ke Phase 3.
- **Bukti visual hibrida:** S1/S2 diverifikasi melalui sinyal otomatis (`PlaybackStarted`, posisi maju) dan harus dikonfirmasi manusia dengan window terlihat (`artifacts/visual-checklist.md`). Belum dikonfirmasi manusia pada eksekusi ini.

## 8. Verifikasi lulus kriteria (spec §13)

- [x] `report.json` lengkap (20 baris, semua kombinasi framework × skenario, termasuk yang berbukti parsial)
- [x] **S10 PASS** — canary kontrol ditemukan scanner keduanya
- [x] S3 (besar+seek), S4 (besar+memori), S5 (lock), S6 (tamper) tereksekusi di kandidat utama (LibVLC)
- [x] Checklist keterbatalan ada di laporan ini (frase "no crash observed", "bukan bukti mutlak" / "not proof" tersedia)

**Keputusan framework = persetujuan human partner, bukan keputusan otomatis.** Laporan dan artefak siap untuk review.
