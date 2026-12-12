# NISKALA — Batas yang Diketahui (v1.0.16)

Dokumen ini mencatat batasan yang **diterima secara sadar** dan tidak dianggap cacat.
Semua item di bawah sudah ditinjau pada review independen round 9 (`disposition: accept`).
Jangan mengklaim kemampuan di luar daftar ini.

## Tampilan (Liquid Glass)

- **Spekular parsial (F1):** kartu statis memakai gradien arah tetap; specular yang
  mengikuti kursor hanya ada pada kontrol interaktif. Tidak ada refraksi/refleksi
  waktu-nyata — WPF tidak menyediakannya tanpa efek shader kustom.
- **ComboBox/ListBox** masih memakai chrome default WPF (belum ditata ulang).
- **Status Dashboard** (mis. "Gagal memuat data …") berada di bawah statistik,
  sehingga pada tinggi minimum 960×620 baru terbaca setelah scroll. Kegagalan tetap
  terlihat (tidak senyap), hanya butuh scroll.
- **Security Center** tidak memuat statistik otomatis saat dibuka; pengguna menekan
  "Perbarui Statistik". Ini disengaja agar tidak ada pemindaian diam-diam.
- Statistik/tombol dapat terlihat "0 / Belum diperiksa" sampai penyegaran pertama.

## Media

- **Thumbnail video dan audio** adalah placeholder ikon sesuai desain; hanya foto
  yang di-decode menjadi thumbnail nyata (maks. sumber 32 MB, keluaran ≤320 px).
- **LibVLC dikirim sebagai `libvlc.zip`** dan diekstrak sekali saat video pertama
  diputar ke `%LOCALAPPDATA%\NiskalaData\runtime\libvlc`. Pemutaran pertama lebih
  lambat ±1–3 detik (ekstraksi berjalan sinkron sampai layar pemutar video ada);
  folder runtime ±100 MB tetap tertinggal setelah uninstall (aman dihapus manual
  bila aplikasi tidak terpasang). Bila arsip hilang setelah ekstraksi sukses
  (mis. dikarantina antivirus), aplikasi tetap memakai runtime yang sudah utuh.
- **Versi portable tidak sepenuhnya mandiri:** seperti versi MSI, ia menulis vault,
  log, dan runtime LibVLC ke `%LOCALAPPDATA%\NiskalaData`, bukan ke foldernya sendiri.
- **Layar pemutar video belum ada di shell.** Klik item video di Gallery saat ini
  membuka penampil gambar, sehingga video gagal dimuat dengan pesan gambar tidak
  valid. Service pemutar (LibVLC) tersedia dan runtime-nya disiapkan, tetapi UI
  video adalah pekerjaan terpisah.
- Thumbnail foto dibuat sinkron saat filter pertama dijalankan, lalu di-cache per
  objek selama vault terbuka. Galeri tidak memakai virtualisasi; koleksi sangat besar
  akan terasa lebih lambat saat pemuatan pertama.
- **Pemutaran video belum dikonfirmasi secara visual oleh manusia** pada mesin uji;
  bukti yang ada adalah test integrasi, spike `docs/SPIKE_REPORT.md`, dan smoke launch.

## Keamanan

- Log aplikasi tidak pernah memuat nama file/path (PRD §13). `VaultPickerWindow`
  menampilkan nama folder vault — itu identitas vault yang dipilih pengguna pada UI
  interaktif, bukan log atau pesan kesalahan.
- Instalasi MSI ditandatangani sertifikat **self-signed** (`CN=Niskala Code Signing`)
  dengan timestamp DigiCert. Tanda tangan valid secara kriptografis, tetapi root-nya
  tidak dipercaya Windows, jadi SmartScreen tetap memperingatkan sampai sertifikat
  CA komersial dipakai. Status `UnknownError` pada `Get-AuthenticodeSignature`
  adalah konsekuensi wajar dari kondisi ini.

## Rilis

- MSI saat ini: **1.0.16.0**, UpgradeCode tetap
  `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B`.
- Saat menaikkan versi, ikuti `docs/MSI_UPDATE_GUIDE.md` (satu paket: WiX
  `Version`/`Description`/`Comments`/`ARPCOMMENTS`, csproj `<Version>`, USER_GUIDE,
  PRODUCT.md).
