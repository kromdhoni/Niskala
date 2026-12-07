# NISKALA — Video Player Spike: Desain

**Tanggal:** 7 Desember 2026
**Status:** Siap untuk persetujuan — builder check selesai; keputusan human partner sudah dimasukkan (§2.2, §6, §12)
**Acuan:** `docs/PRD.md` v1.1 (single source of truth), terutama §4.1, §5.3, §6.6, §12, §13
**Keputusan human partner:** Spike dijalankan lebih awal, paralel dengan Phase 1 — bukan menunggu Phase 3.

---

## 1. Intent dan Alasan

PRD menandai pemutaran video sebagai risiko teknis nomor satu: persyaratan kritisnya adalah **video diputar melalui streaming terdekripsi dengan random access, tanpa pernah ada plaintext di disk**, dan PRD sendiri menyatakan bahwa framework yang diam-diam membuat cache plaintext tidak boleh dinyatakan aman. Pilihan teknologi (Media Foundation vs LibVLCSharp) sengaja diserahkan PRD ke hasil pengujian.

Spike ini ada untuk menghasilkan **bukti**, bukan opini: dua prototipe pemutaran atas stream terenkripsi, matriks skenario, pengukuran kebocoran plaintext, dan laporan rekomendasi beserta konsekuensi arsitekturnya untuk `Niskala.Media`.

## 2. Tujuan (Goals)

1. Membangun dua prototipe playback yang dapat dibangun dan diuji, keduanya membaca dari adapter stream terdekripsi yang sama:
   - **Jalur A — LibVLCSharp + media callbacks** (`libvlc_media_new_callbacks`): read/seek/close callback memakai `DecryptedReadStream`.
   - **Jalur B — Media Foundation + IMFByteStream kustom**: objek COM `IMFByteStream` (CCW) di atas `DecryptedReadStream`, diputar via Source Resolver + MFPlay. Fallback internal B: WinRT `MediaPlayer` + `IRandomAccessStream` kustom, bila interop MFPlay terbukti tersendat.
2. Membuat **media uji terenkripsi** sendiri (tanpa unduhan eksternal): generator C# menghasilkan (a) AVI MJPEG besar (default 2 GiB, dapat dikonfigurasi) untuk uji file besar/seek, dan (b) **MP4 H.264 + AAC "profil ponsel"** kecil (keputusan Anda): video H.264 + audio AAC dari PCM sintetis. Rantai pembuatan yang disetujui: transcode via libVLC (video) → MF Sink Writer (encoder OS, menambah AAC) → bila keduanya gagal, berhenti dan bertanya; sampel CC0/unduhan **tidak** dipakai. Keduanya dienkripsi AES-256-GCM chunked 4 MiB sesuai PRD §5.3.
3. Membangun **harness deteksi kebocoran plaintext** berbasis canary (§4) dan menjalankan matriks skenario (§5) untuk kedua jalur.
4. Menghasilkan `docs/SPIKE_REPORT.md`: metode, hasil per skenario, angka buffer/memori, keterbatasan, rekomendasi framework, dan konsekuensi arsitektur.
5. Menyediakan test xUnit untuk bagian yang dapat diuji deterministik (stream adapter, kripto chunk, scanner) dan bukti hasil skenario (log + report JSON di `artifacts/`).

## 3. Non-Goals

- Tidak ada integrasi UI produksi, tidak ada player UI yang rapi (jendela minimal/console harness saja).
- Tidak membangun fitur player (subtitle, playback speed, dll.) — hanya mekanisme inti.
- Tidak melakukan benchmark enkoder; throughput dekripsi diukur sekadar menjawab "apakah dekripsi mampu mengikuti playback" (satu angka, dengan catatan hardware).
- Kode spike **tidak masuk produksi** sebelum evaluasi dan persetujuan (kondisi #10). Jalur "graduation" (kode spike diadopsi ke `Niskala.Security`/`Niskala.Media` setelah review) boleh disiapkan, tetapi hanya aktif lewat keputusan eksplisit.
- Tidak mengubah urutan/ruang lingkup lima fase PRD (kondisi #1) — spike hidup terpisah di `spikes/` (kondisi #2).

## 4. Metode Bukti Anti-Kebocoran

Deteksi utama adalah **canary scan**, bukan sekadar "melihat tidak ada file plaintext":

1. **Canary plaintext.** Generator menanam pola 64 byte yang unik dan mudah dicari di banyak offset di dalam media plaintext (segmen JPEG COM / sampel AVI). Kunci dan pola hanya ada di memori harness.
2. **Pemindaian pasca-skenario.** Setelah setiap skenario, harness memindai (byte-pattern search, multithreaded): `%TEMP%`, `%LOCALAPPDATA%\Temp`, direktori aplikasi & vault, direktori config/cache libVLC (`%APPDATA%\vlc`, `%LOCALAPPDATA%\vlc`), proyek, dan `%LOCALAPPDATA%\CrashDumps` (crash dump adalah vektor kebocoran nyata — PRD §7.4). Pencarian: canary, signature JPEG SOI, `RIFF`, `ftyp` di lokasi yang tidak diharapkan.
3. **Diff direktori before/after** (rekursif, nama+ukuran+hash) pada akar yang sama.
4. **FileSystemWatcher live** selama playback/seek/crash/lock pada akar yang sama.
5. **ETW opsional** (`wpr -start FileIO -filemode`, bawaan Windows) sebagai jaring kedua; ETL disimpan sebagai artefak, diparsing hanya bila diperlukan. Keterbatasan parsing didokumentasikan apa adanya.
6. **Pemindaian registry terbatas** *(keputusan saya)*: kunci MRU yang dikenal (shell `RecentDocs`, `MUICache`, config MRU libVLC) diperiksa untuk string nama file media uji — kebocoran *nama file* ke OS adalah vektor nyata (PRD §1.1, §6.7) meski bukan kebocoran konten.

Catatan elevasi *(keputusan saya)*: harness berjalan tanpa hak admin; ETW hanya dijalankan bila Anda bersedia memimpin satu sesi elevated secara manual — kalau tidak, ETW dilewati dan keterbatasannya dicatat di laporan. `%LOCALAPPDATA%\CrashDumps` di profil user terbaca tanpa admin.

**Negative control (validasi detector).** Satu skenario sengaja membuang plaintext ke file temp ("control-leak"), lalu scanner harus menemukannya. Ini menjawab kondisi #7: tidak ditemukannya file plaintext pada jalur asli hanya bermakna bila alat deteksinya terbukti bekerja. Pagefile/GPU/RAM tidak dapat dipindai — dinyatakan eksplisit sebagai batasan.

## 5. Matriks Skenario (per jalur A dan B)

| # | Skenario | Kriteria lulus |
|---|---|---|
| S1 | Cold start playback (MP4 kecil) | Sinyal playback otomatis (posisi & waktu maju, tanpa error) + konfirmasi visual manual tercatat; tanpa file baru anomali |
| S2 | Play/pause/stop berulang | Stabil, handle terlepas, sinyal otomatis + konfirmasi visual tercatat |
| S3 | Seek maju/mundur/acak (AVI besar) | Posisi akurat, latensi wajar, random access nyata |
| S4 | File besar (≥2 GiB) | RAM harness & player terbatas dan tercatat (target: buffer baca < 32 MiB) |
| S5 | Lock saat playback | `DecryptedReadStream` ditutup → playback berhenti, player di-dispose, tidak ada error tak tertangani |
| S6 | Decoder crash — ciphertext rusak (GCM gagal) | IOException tertangani, UI/process hidup, pesan aman tanpa nama file |
| S7 | Decoder crash — media malformed (hostile bytes) | Hasil crash / no-crash direkam (exit code, WER); interpretasi menurut aturan di bawah |
| S8 | Probe format (MP4/H.264, AVI/MJPEG, MP4 mal-formed) | Format yang didukung didokumentasikan per engine |
| S9 | Throughput dekripsi vs bitrate | Dekripsi tidak menjadi bottleneck (angka + hardware dicatat) |
| S10 | Negative control (control-leak) | Scanner mendeteksi canary — bukti detector valid |

Setiap skenario dijalankan sebagai **child process** (`SpikeRunner --framework A|B --scenario Sx`) agar crash native dapat diobservasi tanpa menjatuhkan harness, dengan snapshot arsitektur hasil (exit code, log, hasil scan) per skenario.

**Aturan interpretasi S7** *(keputusan saya, selaras prinsip No False Security Claims)*: hingga 10 upaya korupsi terstruktur per engine. Crash native yang teramati direkam sebagai temuan dan memicu rekomendasi host media out-of-proc. Bila tidak terjadi crash, hasil dicatat sebagai *"no crash observed under N structured corruptions"* — **bukan** klaim robustness; tinjauan ulang isolasi proses tetap terjadwal di Phase 3 dengan fuzzing.

**Bukti visual S1/S2** *(keputusan saya)*: verifikasi render otomatis per-frame (screenshot mesin keadaan D3D) mahal dan rawan flaky untuk sebuah spike; bukti utama adalah sinyal otomatis (posisi/waktu playback maju, counter frame, tanpa error) plus konfirmasi visual manusia yang dicatat di laporan. Keterbatasan ini dinyatakan di laporan, bukan disembunyikan.

## 6. Pendekatan yang Dipertimbangkan

- **A — LibVLCSharp + callbacks (kandidat utama).** API callbacks memang dirancang untuk media terenkripsi; NuGet `LibVLCSharp` + `VideoLAN.LibVLC.Windows` (proyek-lokal, tanpa perubahan sistem); dukungan format luas; lisensi LGPL-2.1+ (dynamic linking, dapat diterima untuk aplikasi privat — dicatat di laporan). Risiko: perilaku native libVLC (cache/eksternal) — justru yang diukur spike.
- **B — Media Foundation + IMFByteStream kustom.** Codec OS (H.264 di Win11), tanpa dependensi native pihak ketiga. Risiko: interop COM yang dalam, cakupan codec (HEVC butuh ekstensi), kontrol terhadap buffering lebih tipis. Fallback internal: WinRT `MediaPlayer` + `IRandomAccessStream` kustom (interop lebih ramah, tetap keluarga MF).
- **Ditolak — MF full custom source di C#:** permukaan COM terlalu besar untuk nilai spike; dicatat sebagai jalur eskalasi bila IMFByteStream tidak cukup.
- **Ditolak — dekripsi ke file temp lalu diputar:** melanggar PRD langsung; hanya dipakai sebagai negative control S10.

Kedua jalur A dan B tetap dibangun karena tugas spike adalah membandingkan keduanya dengan bukti (kondisi #3), bukan memilih lebih dulu. **Anggaran Jalur B (keputusan Anda — "seimbang"):** B wajib lulus S1/S2/S5/S6/S8 pada media kecil; S3/S4 (file besar) opsional untuk B; fallback WinRT `MediaPlayer` boleh dibangun dalam anggaran; bila interop IMFByteStream/CCW macet setelah ±2 percobaan fokus, hasil parsial didokumentasikan jujur dan rekomendasi dibuat dari bukti yang ada — tanpa klaim. Bila anggaran ini terlampaui dan spike berubah menjadi jalur kritis, itu juga dicatat di laporan.

**Jangkauan bukti format (keputusan Anda):** profil target = rekaman ponsel **MP4 H.264 + AAC**. HEVC/4K dan container MKV berada di luar cakupan spike dan ditunda ke Phase 3; hal ini dinyatakan eksplisit di laporan, bukan diam-diam dianggap tercakup.

## 7. Kripto Stream Adapter (dipakai kedua jalur)

`DecryptedReadStream` (throwaway, tetap diuji): `Stream` dengan `CanSeek=true`; posisi dipetakan ke indeks chunk; read-ahead terbatas (default 8 MiB); seek membuang buffer dan mendekripsi on-demand; kegagalan autentikasi GCM → `IOException` (bukan exception kripto mentah); `Lock()`/dispose menghentikan pelayanan byte seketika. Enkripsi: AES-256-GCM, chunk 4 MiB, DEK per objek, nonce = 4-byte prefix acak per objek + 8-byte counter (tidak pernah dipakai ulang untuk DEK yang sama; crash → objek dibuat ulang dengan prefix baru), AAD = `vaultId|objectId|formatVersion|chunkIndex`, manifest akhir terautentikasi — sesuai PRD §5.3 dan §9.1 dalam skala spike.

## 8. Struktur dan Deliverables

```
spikes/VideoPlayerSpike/
  VideoPlayerSpike.sln
  src/Spike.Core/            (DecryptedReadStream, chunked crypto, canary, media generator, scanner, runner contracts)
  src/Spike.LibVlcHost/      (jalur A)
  src/Spike.MediaFoundation/ (jalur B)
  src/SpikeRunner/           (orkestrator console matriks skenario)
  tests/Spike.Tests/         (xUnit)
  artifacts/                 (report.json, log skenario, diff snapshot, etl) — media uji besar di-gitignore
docs/SPIKE_REPORT.md
```

Test wajib (kondisi #9): roundtrip kripto chunk, nonce uniqueness, semantik `DecryptedReadStream` (read/seek/posisi/lock/auth-failure), validitas media generator (AVI dan MP4 ter-parse benar), scanner positif + negative control. Bukti hasil: `artifacts/report.json` + log per skenario yang direproduksi `SpikeRunner`.

## 9. Konsekuensi Arsitektur yang Wajib Dilaporkan

1. Framework terpilih + alasannya berbasis tabel hasil (bukan preferensi).
2. Kontrak yang diminta dari `Niskala.Media` (lifetime player, perilaku lock, batas buffer, penanganan auth-failure).
3. Kebutuhan isolasi: bila crash native (S7) dapat menjatuhkan proses — rekomendasi media host out-of-proc (atau bukti bahwa in-proc cukup).
4. Dukungan format aktual per engine dan implikasinya ke daftar format PRD §6.6.
5. Keterbatasan metode (kondisi #7): apa yang tidak dibuktikan oleh spike ini.

## 10. Kepatuhan terhadap Ketentuan Human Partner

| Ketentuan | Dipenuhi di |
|---|---|
| 1. Urutan/ruang lingkup 5 fase tak berubah | §3 Non-Goals; spike di luar roadmap PRD |
| 2. Spike terpisah `spikes/VideoPlayerSpike/` | §8 |
| 3. Bandingkan MF vs LibVLCSharp | §6, §5 (kedua jalur dibangun) |
| 4. Encrypted test media + decryption streaming random access | §2.2, §7, S3 |
| 5. Playback, seeking, buffering, large files, lock, decoder crash | §5 (S1–S9) |
| 6. Pantau FS/temp/cache/kebocoran | §4 |
| 7. Tidak ditemukan ≠ bukti mutlak | §4 (negative control + batasan eksplisit), §9.5 |
| 8. Dokumentasi metode/hasil/keterbatasan/keputusan | §8 (`docs/SPIKE_REPORT.md`), §9 |
| 9. Buildable + test + bukti | §8, §5 (artefak per skenario) |
| 10. Tidak masuk produksi sebelum evaluasi & persetujuan | §3, §8 |

## 11. Batasan dan Catatan Eksekusi

- .NET 10 SDK belum terpasang (lihat `docs/SDK_SETUP.md`); **tidak ada build diklaim berhasil sebelum SDK terpasang dan diverifikasi**. Persetujuan sudah diberikan untuk Opsi A (winget); instalasi dijalankan sekali setelah dokumen desain disetujui.
- Dua proses tidak boleh membuka vault yang sama (PRD §14.2) — harness memakai direktori kerja unik per run.
- Ruang disk D: terbatas (±16,6 GB); ukuran media besar default 2 GiB dan lokasinya dapat dipindah via environment variable.
- Cakupan OS *(terjawab dari PRD §4.1)*: kesimpulan spike berlaku untuk **Windows 11 pada mesin referensi ini**; Windows 10 di luar cakupan spike dan dinyatakan sebagai keterbatasan di laporan.
- Repo git belum diinisialisasi; bootstrap git termasuk langkah pertama eksekusi (setelah persetujuan desain).

## 12. Yang Dibiarkan ke Builder

- Versi NuGet persis (`LibVLCSharp`, `VideoLAN.LibVLC.Windows`), detail interop MFPlay, dan pilihan parsing ETW vs FSW+diff saja bila ETL terbukti tidak praktis diparsing.
- Detail API callbacks LibVLCSharp dan strategi window hosting minimal.
- Metode MP4 kecil: rantai sudah disetujui — transcode libVLC → MF Sink Writer (H.264+AAC, encoder OS, tanpa unduhan) → berhenti dan bertanya tengah spike; sampel CC0/unduhan tidak dipakai.

## 13. Kriteria Selesai Spike

Kedua jalur (atau jalur A + hasil parsial B yang jujur terdokumentasi) menjalankan matriks §5 pada media kecil — termasuk MP4 H.264+AAC profil ponsel — skenario file besar + lock + tamper tereksekusi pada kandidat utama, scanner tervalidasi lewat S10, laporan §8 tersedia dengan rekomendasi dan konsekuensi arsitektur — termasuk bila rekomendasinya adalah "inklusif, butuh pengujian lanjutan untuk aspek X".
