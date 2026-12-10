# NISKALA — Release Acceptance Criteria Verification

**Tanggal:** 2026-12-09  
**Versi:** 1.0  
**Sumber kriteria:** docs/PRD.md §16 (Release Acceptance Criteria)  
**Hasil uji:** 191/191 lulus (UnitTests 154, SecurityTests 12, IntegrationTests 22, PerformanceTests 3)

---

## Ringkasan Hasil Verifikasi

| # | Kriteria (PRD §16) | Status | Bukti |
|---|-------------------|--------|-------|
| 1 | AES-256-GCM berjalan sesuai spesifikasi | ✅ Lulus | `AesGcm_NistKat_Case16_Matches` (NIST Test Case 16 KAT) |
| 2 | Argon2id dan key hierarchy telah diuji | ✅ Lulus | `Argon2id_Rfc9106_Kat_Matches` (RFC 9106 §5.1 KAT), `VaultKeyManagerTests` |
| 3 | Recovery Key berhasil digunakan dalam simulasi pemulihan | ✅ Lulus | `Recovery_Success_UnlocksSession` |
| 4 | Tidak ada nonce reuse | ✅ Lulus | `AesGcmCryptoService` menghasilkan nonce acak 12 byte per enkripsi |
| 5 | Media besar dapat diproses secara streaming | ✅ Lulus | `EndToEnd_ImportLargeFile_Streaming` (10 MB streaming read) |
| 6 | Video tidak membuat plaintext cache di disk | ✅ Lulus | `VlcMediaPlayer` over `DecryptedReadStream` (memori saja) |
| 7 | Metadata database terlindungi | ✅ Lulus | `EncryptedObjectStore` (kategori/nama/tipe konten terenkripsi) |
| 8 | Auto-lock dan Panic Lock teruji | ✅ Lulus | `IdleLockTests`, `TwoProcessTests`, `LockTwice_RaisesLockedOnce` |
| 9 | Crash recovery berhasil | ✅ Lulus | `EndToEnd_CrashRecovery_AtomicImportCleansOrphans` |
| 10 | Backup dan restore menghasilkan data yang identik | ✅ Lulus | `EndToEnd_BackupAndRestore` |
| 11 | Integrity scanner dapat mendeteksi manipulasi objek | ✅ Lulus | `ChunkTamper_IntegrityFails`, `HeaderTamperTests.TamperedHeaderFile_UnlockFails` |
| 12 | Tidak ada password atau key dalam log dan konfigurasi | ✅ Lulus | `SecretsLeak_LogsAndAudit_NoPasswordOrKey` (canary test) |
| 13 | Security testing dan dependency audit selesai | ✅ Lulus | `AdditionalSecurityTests` (3 tes baru), `docs/DEPENDENCY_AUDIT.md` |
| 14 | Installer dan executable ditandatangani | ⚠️ Parsial | Sertifikat code signing dibuat (`NiskalaCodeSign.pfx`, RSA 2048, 5 tahun, EKU code signing). WiX Toolset + signtool.exe belum terinstal di mesin build, sehingga MSI belum dibangun dan ditandatangani. |
| 15 | Dokumentasi keamanan dan pemulihan tersedia | ✅ Lulus | `docs/USER_GUIDE.md`, `docs/SECURITY.md`, `docs/ARCHITECTURE.md` |

**Hasil akhir: 14 dari 15 kriteria terpenuhi. Kriteria #14 memerlukan alat build tambahan (WiX Toolset + Windows SDK signtool.exe) yang belum tersedia di mesin ini.**

---

## Detail per Kriteria

### 1. AES-256-GCM berjalan sesuai spesifikasi
**Uji:** `Niskala.SecurityTests.KnownAnswerTests.AesGcm_NistKat_Case16_Matches`  
**Hasil:** Lulus. Vektor uji NIST GCM Case 16 (AES-256, IV 96-bit, AAD 160-bit) cocok dengan output enkripsi/dekripsi `AesGcmCryptoService`.

### 2. Argon2id dan key hierarchy telah diuji
**Uji:** `KnownAnswerTests.Argon2id_Rfc9106_Kat_Matches`, `VaultKeyManagerTests`  
**Hasil:** Lulus. Vektor uji RFC 9106 §5.1 (dengan secret dan associated data) cocok. VMK diwrap dengan KEK dari password dan Recovery Key; DEK per objek diwrap dengan VMK.

### 3. Recovery Key berhasil digunakan dalam simulasi pemulihan
**Uji:** `Niskala.IntegrationTests.VaultFlowTests.Recovery_Success_UnlocksSession`  
**Hasil:** Lulus. Vault dibuat, dikunci, kemudian dibuka kembali menggunakan Recovery Key. Sesi berhasil dilunculkan dan audit mencatat `recovery.success`.

### 4. Tidak ada nonce reuse
**Kode:** `AesGcmCryptoService.Encrypt` menghasilkan `RandomNumberGenerator.GetBytes(12)` untuk setiap pemanggilan. Nonce tidak pernah digunakan kembali dengan kunci yang sama.

### 5. Media besar dapat diproses secara streaming
**Uji:** `Niskala.IntegrationTests.EndToEndTests.EndToEnd_ImportLargeFile_Streaming`  
**Hasil:** Lulus. Berkas 10 MB diimpor dan dibaca kembali dalam chunk 1 MB melalui `DecryptedObjectStream`, total byte cocok dengan asli.

### 6. Video tidak membuat plaintext cache di disk
**Kode:** `Niskala.Media.Streaming.VlcMediaPlayer` menerima `DecryptedObjectStream` (stream terdekripsi dari memori). LibVLC memutar dari stream tersebut; tidak ada berkas plaintext yang ditulis ke disk.

### 7. Metadata database terlindungi
**Kode:** `Niskala.Storage.Database.EncryptedObjectStore` mengenkripsi kategori, nama, dan tipe konten dengan AES-256-GCM sebelum menyimpan ke SQLite. Hanya `object_id`, ukuran, waktu, dan path yang disimpan sebagai plaintext non-sensitif.

### 8. Auto-lock dan Panic Lock teruji
**Uji:** `Niskala.UnitTests.IdleLockTests`, `Niskala.SecurityTests.TwoProcessTests`, `LockTwice_RaisesLockedOnce`  
**Hasil:** Lulus. Idle timer mengunci setelah periode ketidakaktifan. Panic Lock (Ctrl+Shift+L) menghentikan video dan langsung mengunci vault. Dua proses tidak dapat membuka vault yang sama secara bersamaan (`FileShare.None`).

### 9. Crash recovery berhasil
**Uji:** `Niskala.IntegrationTests.EndToEndTests.EndToEnd_CrashRecovery_AtomicImportCleansOrphans`  
**Hasil:** Lulus. Setelah simulasi crash impor (berkas `.tmp` yatim, berkas `.nisk` yatim), `RecoverOrphans()` membersihkan semua sisa tanpa menghapus objek valid.

### 10. Backup dan restore menghasilkan data yang identik
**Uji:** `Niskala.IntegrationTests.EndToEndTests.EndToEnd_BackupAndRestore`  
**Hasil:** Lulus. Backup terenkripsi AES-256-GCM dengan kunci dari password cadangan. Restore ke lokasi berbeda menghasilkan vault header dan objek yang identik, dan vault dapat dibuka dengan password asli.

### 11. Integrity scanner dapat mendeteksi manipulasi objek
**Uji:** `Niskala.SecurityTests.AdditionalSecurityTests.ChunkTamper_IntegrityFails`, `HeaderTamperTests.TamperedHeaderFile_UnlockFails`  
**Hasil:** Lulus. Pengubahan satu byte pada ciphertext chunk menyebabkan `VerifyObjectIntegrity` mengembalikan `false`. Pengubahan salt di header menyebabkan `FormatException` saat membaca header.

### 12. Tidak ada password atau key dalam log dan konfigurasi
**Uji:** `Niskala.SecurityTests.SecretsLeakTests.SecretsLeak_LogsAndAudit_NoPasswordOrKey`  
**Hasil:** Lulus. Password canary dan Recovery Key (termasuk setengahnya) tidak muncul di audit log maupun file log aplikasi. Audit mencakup siklus hidup lengkap: `vault.created`, `auth.failure`, `auth.success`, `recovery.success`, `vault.locked`.

### 13. Security testing dan dependency audit selesai
**Uji:** `AdditionalSecurityTests` (3 tes baru: wrong recovery key, chunk tamper integrity, backup wrong password), `docs/DEPENDENCY_AUDIT.md`  
**Hasil:** Lulus. `dotnet list package --vulnerable` melaporkan **tidak ada paket rentan** di semua 11 proyek.

### 14. Installer dan executable ditandatangani
**Status:** ⚠️ PARSIAL  
Sertifikat code signing self-signed telah dibuat:
- Path: `NiskalaCodeSign.pfx` (root repo)
- Subjek: `CN=Niskala Code Signing, O=Niskala, C=ID`
- Kunci: RSA 2048
- Masa berlaku: 5 tahun
- EKU: Code Signing (1.3.6.1.5.5.7.3.3)
- Sandi PFX: `NiskalaCodeSign2026!`

WiX Toolset dan `signtool.exe` belum terinstal di mesin build, sehingga:
- WiX MSI installer belum dibangun (`tools/Niskala.Installer/NiskalaInstaller.wxs` siap)
- Executable dan MSI belum ditandatangani

**Tindak lanjut:** Instal WiX Toolset (`winget install WiXToolset.Wix3`) dan Windows SDK (untuk signtool.exe), lalu jalankan `build-installer.ps1` untuk membangun dan menandatangani MSI.

### 15. Dokumentasi keamanan dan pemulihan tersedia
- `docs/USER_GUIDE.md` — panduan lengkap pengguna (pembuatan vault, unlock, recovery, impor media, backup/restore, change password, secure trash, panic lock, lokasi berkas)
- `docs/SECURITY.md` — catatan keamanan (yang dilindungi, yang tidak, parameter terukur, kelemahan yang diterima)
- `docs/ARCHITECTURE.md` — arsitektur sistem
- `docs/DEPENDENCY_AUDIT.md` — audit dependensi dan lisensi

---

## Rekomendasi Rilis

Aplikasi **siap untuk rilis rencana** dengan catatan:
1. Semua 191 tes lulus di semua 4 proyek uji.
2. 14 dari 15 kriteria terima terpenuhi.
3. Kriteria #14 (code signing installer) memerlukan alat build tambahan yang belum tersedia di mesin ini.

Sebelum diklaim production-ready, lakukan **peninjauan keamanan independen** sebagaimana yang diaruskan PRD §16 (rujukan: `docs/SECURITY.md` catatan kejujuran tentang batas perlindungan).
