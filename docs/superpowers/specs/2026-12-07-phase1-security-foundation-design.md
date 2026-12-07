# NISKALA Phase 1 — Security Foundation: Desain

**Tanggal:** 7 Desember 2026
**Status:** Siap untuk persetujuan — builder check selesai; 7 keputusan controller sudah dimasukkan (§2, §5, §6, §8)
**Acuan:** `docs/PRD.md` v1.1 §5, §6.1, §7, §10, §12, §14.1, §15 (Phase 1)
**Catatan:** Spike Video Player berjalan paralel di `spikes/` dan tidak mengubah ruang lingkup Phase 1 ini.

---

## 1. Intent

Phase 1 membangun fondasi keamanan yang menjadi alas seluruh fase berikutnya: skeleton solution penuh sesuai PRD §10, pembuatan vault, autentikasi, hierarki kunci, enkripsi AES-256-GCM, Recovery Key, dan mekanisme lock — plus UI minimum (buat vault, buka vault, shell kosong). Tidak ada media, galeri, atau database di fase ini.

## 2. Goals

1. Solution `Niskala.sln` di root repo: 6 proyek `src/` + 4 proyek `tests/` sesuai PRD §10, semua `net10.0-windows`.
2. Format `vault.header` v1 (biner) dengan hierarki kunci KEK → VMK → (DEK-wrap siap pakai Phase 2).
3. Create vault: password (min 12 karakter) → Argon2id → KEK → wrap VMK; Recovery Key 256-bit dibuat acak, ditampilkan **satu kali**, di-wrap terpisah.
4. Unlock: password → KEK → unwrap VMK → sesi terbuka; password salah → kegagalan autentikasi GCM (bukan verifier terpisah); progressive delay UI.
5. Recovery: Recovery Key → KEKr → unwrap VMK; diuji roundtrip, termasuk di proses terpisah. **Ruang lingkup (keputusan saya):** Phase 1 recovery = jalur unlock alternatif — VMK terbuka, password tidak berubah; reset password tetap Phase 4 (key rotation). Titik masuk: tautan "Gunakan Recovery Key" di `UnlockWindow` → `RecoveryWindow`. Uji "lingkungan berbeda" PRD §7.3 pada Phase 1 = proses terpisah; uji perangkat berbeda menyusul bersama backup Phase 4.
6. Lock: manual, idle timer (1–30 menit, default 5), Windows session lock; VMK di-zero dari memori; semua operasi sesi ditolak setelah lock.
7. UI minimum Dark Premium: `CreateVaultWindow` (password + konfirmasi + tampilan recovery key sekali + persetujuan), `UnlockWindow`, `ShellWindow` placeholder ber-navigasi kosong.
8. Audit lokal hash-chained minimal: login berhasil/gagal, lock, recovery (tanpa data sensitif).
9. Test unit + security sesuai PRD §14.1 (derivasi, enkripsi, nonce, password salah, tamper, key clearing, recovery).
10. Stub dokumentasi `docs/ARCHITECTURE.md` dan `docs/SECURITY.md` (threat model ringkas dari PRD §13).

## 3. Non-Goals (fase lain — jangan dibangun sekarang)

- SQLite, metadata, impor media, galeri, pemutaran video (Phase 2–3; spike terpisah).
- Change password / key rotation (Phase 4) — header v1 dirancang agar rewrap mungkin tanpa mengubah format.
- Panic Lock (Phase 4), backup & restore (Phase 4), Secure Trash (Phase 4), Decoy Vault/Multi-Vault (P2).
- Duplicate detection, Windows Search integration, notifikasi berisi nama media.
- i18n penuh: UI Phase 1 memakai string `.resx` budaya ID (struktur siap untuk EN, terjemahan menyusul).

## 4. Pendekatan yang Dipertimbangkan

| Topik | Pilihan | Keputusan | Alasan / trade-off |
|---|---|---|---|
| Library Argon2id | (A) Konscious.Security.Cryptography.Argon2 (managed) vs (B) NSec (libsodium native) | **A**, dibungkus `IKeyDerivation` | Tanpa dependensi native (audit & distribusi sederhana); API Argon2id langsung; dapat diganti ke NSec tanpa menyentuh pemanggil. Trade-off: bukan libsodium — dicatat di SECURITY.md. |
| Format header | (A) biner fixed-layout v1 vs (B) JSON | **A** | Deterministik, permukaan parser kecil, AAD mudah; versi eksplisit; field masa depan via version bump. |
| Cakupan UI | (A) hanya layar lock vs (B) shell skeleton lengkap | **B minimum** | CreateVault/Unlock/Shell kosong ber-navigasi placeholder memberi kerangka untuk Phase 3 tanpa membangun fitur. |
| Key in memory | (A) byte[] biasa vs (B) `SecureBuffer` pinned + zero | **B** | Pinned `byte[]` (GCHandle) + `CryptographicOperations.ZeroMemory` saat dispose/lock; batasan tetap dinyatakan (pagefile/GPU). |

## 5. Hierarki Kunci (terkunci)

- `VMK` = 32 byte acak (`RandomNumberGenerator`).
- Argon2id default: memory **64 MiB**, iterations **3**, parallelism **2**, output **32 B** (PRD §4.2) — angka hasil benchmark dicatat dan disimpan di header; parameter harus dibaca dari header saat unlock, bukan hardcode.
- `passwordSalt` 32 B dan `recoverySalt` 32 B acak per vault.
- `KEKp = Argon2id(password, passwordSalt, params)`; `KEKr = Argon2id(recoveryKey, recoverySalt, params)`.
- Wrap: `AES-256-GCM(KEK, VMK, nonce 12 B acak, AAD = headerPrefix ‖ purpose)` dengan purpose `"vmk:password"` / `"vmk:recovery"` (vaultId sudah termasuk di dalam `headerPrefix`; lihat definisi di bawah).
- Recovery Key = 32 byte acak → Base32 RFC4648 tanpa padding (52 karakter), ditampilkan sebagai 8×6+4 grup. Verifikasi = keberhasilan GCM unwrap (tanpa verifier terpisah).
- Helper DEK (disiapkan Phase 2, diuji sekarang): `AES-256-GCM(VMK, DEK, nonce acak, AAD = objectId ‖ purpose)`.

**Layout `vault.header` v1 (little-endian):**
`magic "NISKVLT1"`(8) ‖ `headerVersion u32=1` ‖ `vaultId`(16) ‖ `kdfId u32=1` ‖ `kdfMemKiB u32` ‖ `kdfIterations u32` ‖ `kdfParallelism u32` ‖ `passwordSalt`(32) ‖ `recoverySalt`(32) ‖ `wrappedVmkPassword`(nonce12 ‖ ct32 ‖ tag16 = 60) ‖ `wrappedVmkRecovery`(60, sama) ‖ `headerSha256`(32) dari 228 byte sebelumnya = **260 byte**.

**Tanpa field panjang di slot wrap (keputusan saya saat P3):** semula layout menulis `len u32`, tetapi itu membuat slot 64 B dan header 268 B — bertentangan dengan total 260 yang jadi acuan. Karena VMK selalu 32 B dan tag selalu 16 B untuk versi 1, panjang bersifat implisit; checksum header + tag GCM sudah mendeteksi pemotongan/penyisipan. Jika kelak panjang kunci berubah, itu menjadi header version baru.

**Definisi `headerPrefix` (keputusan saya):** semua byte header dari offset 0 sampai akhir `recoverySalt` — yaitu magic(8), versi(4), vaultId(16), field KDF(16), kedua salt(64) = **108 byte**; semua kecuali dua blok wrap dan `headerSha256`. `AAD` kedua wrap = `headerPrefix(108) ‖ purpose`. Konsekuensi yang diterima: mengubah salah satu salt (rewrap Phase 4) membatalkan **kedua** wrap — rotasi merapikan keduanya sekaligus; tidak ada byte header yang tidak terautentikasi kecuali blok wrap itu sendiri dan checksum.

**Validasi parameter KDF saat unlock (keputusan saya):** parameter yang dibaca dari header divalidasi ke batas aman — memory 1 MiB–1 GiB, iterations 1–10, parallelism 1–8. Di luar batas → unlock ditolak dengan pesan "format tidak valid" (tidak di-clamp diam-diam, agar vault sah berparameter lebih tinggi tidak terbuka dengan parameter salah); batas atas membatasi DoS pre-auth dari header yang dimodifikasi.

**Urutan pembuatan vault (keputusan saya):** generate VMK + salts → tampilkan Recovery Key **sekali** → user mengetik ulang 3 grup acak + mencentang persetujuan → baru `vault.header` ditulis atomik (file temp + rename). Batal/crash sebelum penulisan = tidak ada vault; tidak pernah ada vault setengah jadi.

**Kegagalan setelah header ditulis (keputusan saya saat P4):** bila header sudah tertulis lengkap tetapi akuisisi kunci eksklusif gagal (proses lain memegangnya), header **dipertahankan** dan operasi mengembalikan error jelas. Header bersifat atomik dan memuat satu-satunya VMK terbungkus; menghapusnya akan menghancurkan vault yang baru saja diakui user karena lock sementara. Vault dapat dibuka belakangan dengan password yang dipilih.

## 6. Sesi & Lock

- `IVaultSession`: `IsUnlocked`, `Lock()`, event `Locked`; VMK hanya hidup di `SecureBuffer` milik sesi; `Lock()` men-zero VMK dan menolak semua operasi lanjutan.
- Pemicu lock: manual (tombol + Ctrl+L), idle timer (`1–30` menit, default 5; dieksekusi ≤ 15 detik setelah batas — PRD §12), `SystemEvents.SessionSwitch` reason `SessionLock`, opsi lock saat minimize (default off, PRD §6.1).
- Progressive delay login: 0, 1, 2, 4, 8, 16, 30 detik (cap) sebelum percobaan berikutnya — perlindungan UI, **bukan** pengganti proteksi offline (dicatat di UI copy & SECURITY.md).
- Progressive delay berlaku **juga untuk percobaan Recovery Key** (urutan sama) — recovery adalah target tebakan bernilai lebih tinggi. Counter delay disimpan in-memory dan reset saat proses restart (keputusan saya), konsisten dengan posisi "perlindungan UI, bukan proteksi offline"; dicatat sebagai batasan.
- Password policy: panjang ≥ 12 karakter (PRD), saran 16+; tanpa aturan komposisi tambahan.

## 7. Struktur Proyek (PRD §10 persis)

```
Niskala.sln                        (root repo)
src/Niskala.Domain/                Entities (Vault, VaultHeader, AuditEvent), Enums, Contracts
src/Niskala.Application/           Services, Interfaces, DTOs, UseCases (CreateVault, UnlockVault, LockVault, RecoverVault)
src/Niskala.Security/              KeyDerivation (Argon2KeyDerivation), KeyManagement (VaultKeyManager), Encryption (AesGcmCryptoService), Authentication (PasswordPolicy), MemoryProtection (SecureBuffer)
src/Niskala.Storage/               VaultHeaderStore, AuditLog (hash-chained)
src/Niskala.Media/                 placeholder (Phase 3)
src/Niskala.Desktop/               App compose root, Views, ViewModels, Controls, Themes, Resources
tests/Niskala.UnitTests/           xUnit
tests/Niskala.IntegrationTests/    xUnit
tests/Niskala.SecurityTests/       xUnit
tests/Niskala.PerformanceTests/    xUnit (benchmark Argon2id)
docs/ARCHITECTURE.md, docs/SECURITY.md
```

Stack: CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Serilog (console+file, redaksi path/nama sensitif).

## 8. Lokasi Data (keputusan saya)

Default `%LOCALAPPDATA%\NiskalaData\vaults\<vaultId>\vault.header` (+ `audit/audit.log`). Dapat dikonfigurasi via environment/argumen untuk pengujian; pengaturan UI menyusul Phase 5. Struktur `NiskalaData/` mengikuti PRD §9 (objects/, thumbnails/, backups/, transactions/ dibuat saat fasenya tiba).

**Penemuan vault saat startup (keputusan saya):** Phase 1 = satu vault per instalasi (multi-vault P2). Startup mengenumerasi `vaults\*\vault.header`: 0 vault → alur Create; 1 vault → Unlock; >1 → daftar pilih sederhana; header tak terbaca → pesan error tanpa crash. Tombol buat vault dinonaktifkan bila vault sudah ada.

**Akses dua proses (keputusan saya — PRD §14.2):** selama vault terbuka, `vault.header` dipegang dengan `FileShare.None`; proses kedua menerima pesan "vault sedang terbuka di proses lain" dan tidak dapat membuka. Diuji di `Niskala.SecurityTests`.

## 9. Audit

JSONL hash-chained: `{ tsUtc, event, details, prevHash, hash }`; `hash = SHA-256(prevHash ‖ entry)`. Event Phase 1: `vault.created`, `auth.success`, `auth.failure`, `vault.locked`, `recovery.success`, `recovery.failure`. Tanpa password/kunci/nama file.

## 10. Constraints (verbatim PRD)

- AES-256-GCM; Argon2id dengan salt ≥ 16 B; password tidak pernah disimpan plaintext; VMK 256-bit acak; DEK per objek (helper Phase 1); nonce unik; metadata sensitif terenkripsi; format versioned.
- Min password 12; progressive delay; auto-lock 1–30 menit; lock saat session lock; tidak menampilkan konten sebelum auth.
- Tidak ada rahasia di log; offline-first; target Windows 11.
- SecureString bukan perlindungan sempurna; tanpa klaim menghapus jejak RAM/pagefile/GPU (PRD §7.4).

## 11. Yang Dibiarkan ke Builder

- Versi paket NuGet persis (Konscious, CommunityToolkit.Mvvm, Serilog, DI) — catat di csproj.
- Struktur `.resx` dan copy UI (ID) — bebas selama sesuai spesifikasi layar di §2.
- Detail `SecureBuffer` (pinning/GCHandle) dan hook test zeroization.
- Angka benchmark Argon2id final dalam batas PRD (dicatat di header + laporan).

## 12. Kriteria Selesai Phase 1

`dotnet build` hijau seluruh solution; unit+security tests lulus (termasuk: password salah, header tampered, recovery roundtrip lintas proses, zeroization teruji, nonce unik, audit chain valid); demo create→lock→unlock→recovery berjalan di mesin referensi; auto-lock terbukti ≤ 15 detik dari batas; tidak ada secret/path sensitif di log (test); `ARCHITECTURE.md` & `SECURITY.md` tersedia.
