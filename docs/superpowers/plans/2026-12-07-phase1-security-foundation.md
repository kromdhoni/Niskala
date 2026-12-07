# NISKALA Phase 1 — Security Foundation: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Aplikasi NISKALA bisa membuat vault terenkripsi, membukanya dengan password atau Recovery Key, mengunci dirinya (manual/idle/session lock), dengan fondasi kripto yang diuji dan tanpa rahasia bocor ke log.

**Architecture:** Clean Architecture per PRD §10 — Domain (entities/contracts) ← Application (use cases, session) ← Security (Argon2id, AES-GCM, SecureBuffer) + Storage (vault.header, audit) ← Desktop (WPF MVVM). VMK 256-bit acak di-wrap KEK password dan KEK recovery; DEK-wrap disiapkan untuk Phase 2.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), WPF, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Serilog, Konscious.Security.Cryptography.Argon2, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-07-phase1-security-foundation-design.md` (executor membaca spec + `docs/PRD.md` §5/§6.1/§7).

## Global Constraints (verbatim dari spec/PRD)

- AES-256-GCM; Argon2id salt ≥ 16 B; password tidak pernah disimpan plaintext; VMK 256-bit acak; nonce unik per operasi; format versioned.
- Argon2id default: memory **64 MiB**, iterations **3**, parallelism **2**, output **32 B**; parameter dibaca dari header saat unlock; batas validasi: memory 1 MiB–1 GiB, iterations 1–10, parallelism 1–8 (di luar batas → tolak).
- Min password **12** karakter; progressive delay 0/1/2/4/8/16/30 s untuk password **dan** Recovery Key; counter in-memory.
- Auto-lock idle **1–30 menit** (default 5), eksekusi ≤ 15 detik setelah batas; lock saat Windows session lock; opsi minimize-lock default off.
- Header v1 layout persis seperti spec §5; `headerPrefix` = byte 0 s.d. akhir `recoverySalt`; AAD wrap = `headerPrefix ‖ purpose` (`vmk:password` / `vmk:recovery`).
- Pembuatan vault: tampilkan Recovery Key **sekali** → user mengetik ulang 3 grup + centang → baru header ditulis atomik (temp + rename); crash = tidak ada vault.
- Satu vault per instalasi; startup: 0→Create, 1→Unlock, >1→pilih; `vault.header` dipegang `FileShare.None` selama terbuka.
- Recovery Phase 1 = unlock alternatif (password tidak berubah). Reset password = Phase 4.
- Tanpa rahasia/path sensitif di log & audit; audit hash-chained (`hash = SHA-256(prevHash ‖ entry)`).
- Offline-first; Windows 11 mesin referensi; tanpa perubahan sistem.
- TDD wajib per task; commit per langkah.

## Review Focus

| # | Kegagalan | Perilaku wajar | Test |
|---|---|---|---|
| 1 | Kunci tetap di memori setelah lock | `SecureBuffer` di-zero; operasi sesi ditolak | P2 `SecureBuffer_ZeroesOnDispose`; P4 `AfterLock_UseVmkThrows` |
| 2 | Tamper header tak terdeteksi | checksum/AAD menolak modifikasi apa pun | P3 `TamperedSalt_ChecksumFails`, `TamperedWrap_AuthFails` |
| 3 | Wrap password bisa dibuka dengan KEK recovery | AAD purpose memisahkan jalur | P3 `SwapWraps_FailsAuth` |
| 4 | Vault tertulis sebelum acknowledgment recovery | header hanya ditulis di Commit; cancel = tidak ada file | P3/P4 `CommitWithoutAck_Throws_NoFile`, `CancelCreate_LeavesNoFile` |
| 5 | Rahasia/path bocor ke log/audit | hanya event + detail non-sensitif | P4 `Audit_ContainsNoSecrets`; P6 `Logs_ContainNoUserPaths` |

---

### Task P1: Scaffold solution (root repo)

**Files:**
- Create: `Niskala.sln`, 10 proyek (6 src + 4 tests), per PRD §10; `.gitignore` tambahan bila perlu
- Test: `tests/Niskala.UnitTests/SmokeTests.cs` (1 test placeholder)

**Interfaces:**
- Consumes: —
- Produces: `dotnet build Niskala.sln` hijau; `dotnet test Niskala.sln` lulus 1 test.

- [ ] **Step 1:** `dotnet new sln -n Niskala`; buat proyek: `src/Niskala.Domain` (classlib), `Niskala.Application`, `Niskala.Security`, `Niskala.Storage`, `Niskala.Media` (classlib), `Niskala.Desktop` (WPF app, `dotnet new wpf`), `tests/Niskala.UnitTests|IntegrationTests|SecurityTests|PerformanceTests` (xunit). Semua `net10.0-windows`.
- [ ] **Step 2:** Referensi: Application → Domain, Security, Storage? (**tidak** — Application → Domain saja + interface; Security/Storage → Domain; Desktop → Application+Security+Storage; tests → semua). `UseWPF` hanya Desktop. NuGet: CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Serilog.Sinks.File (Desktop); Konscious (Security); xunit suite (tests). Catat versi di csproj.
- [ ] **Step 3:** `dotnet build Niskala.sln && dotnet test Niskala.sln` → BUILD SUCCESSFUL, 1 test lulus.
- [ ] **Step 4:** Commit — `chore: scaffold niskala solution structure`

### Task P2: Security primitives (SecureBuffer, AES-GCM, Argon2id, policy)

**Files:**
- Create: `src/Niskala.Security/MemoryProtection/SecureBuffer.cs`, `Encryption/AesGcmCryptoService.cs`, `KeyDerivation/Argon2KeyDerivation.cs`, `Authentication/PasswordPolicy.cs`, `src/Niskala.Domain/Contracts/ISecureBuffer.cs`, `IKeyDerivation.cs`, `ICryptoService.cs`
- Test: `tests/Niskala.UnitTests/SecureBufferTests.cs`, `AesGcmTests.cs`, `Argon2Tests.cs`, `PasswordPolicyTests.cs`

**Interfaces (dipakai P3–P5 — jangan ubah):**
```csharp
public interface ISecureBuffer : IDisposable {          // Domain.Contracts
    ReadOnlySpan<byte> Span { get; }                     // kosong setelah dispose
    byte[] Copy();                                       // salinan defensif
}
public sealed class SecureBuffer : ISecureBuffer {
    public static SecureBuffer From(ReadOnlySpan<byte> data);        // pinned copy
    public static SecureBuffer Create(int length);                   // zero-filled, pinned
    public void Dispose();                                           // zero + unpin
}
public interface ICryptoService {                        // Domain.Contracts
    byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad, out byte[] nonce12); // return ct||tag
    byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> ciphertextWithTag, ReadOnlySpan<byte> aad); // throws CryptographicException
}
public sealed class AesGcmCryptoService : ICryptoService { }        // nonce acak 12 B per Encrypt
public interface IKeyDerivation {                        // Domain.Contracts
    byte[] DeriveKey(string password, byte[] salt, uint memoryKiB, uint iterations, uint parallelism); // 32 B
}
public sealed class Argon2KeyDerivation : IKeyDerivation { }         // Konscious Argon2id
public static class PasswordPolicy { public static bool IsAcceptable(string password); /* length >= 12 */ }
```

**Test wajib (TDD):** `SecureBuffer_ZeroesOnDispose` (salinan sebelum dispose tidak berubah; buffer internal zero — uji via span sebelum/sesudah? assert `Span.IsEmpty` setelah dispose); `SecureBuffer_CreateIsZeroed`; `EncryptDecrypt_Roundtrip`; `WrongKey_Throws`; `TamperedCiphertext_Throws`; `Nonce_IsRandomPerCall` (dua encrypt → nonce beda); `Argon2_Deterministic` (input sama → output sama); `Argon2_DifferentSalt_DifferentKey`; `Policy_RejectsShort` (11 → false, 12 → true).

- [ ] Steps: test → run FAIL → implement → run PASS → commit `feat: security primitives (aes-gcm, argon2id, secure buffer)`.

### Task P3: Vault core (header v1, key manager, recovery codec, store)

**Files:**
- Create: `src/Niskala.Domain/Entities/VaultHeader.cs`, `src/Niskala.Domain/Contracts/IVaultHeaderStore.cs`, `src/Niskala.Security/KeyManagement/VaultHeaderCodec.cs`, `VaultKeyManager.cs`, `RecoveryKeyCodec.cs`, `src/Niskala.Storage/VaultHeaderStore.cs`
- Test: `tests/Niskala.UnitTests/VaultHeaderCodecTests.cs`, `VaultKeyManagerTests.cs`, `RecoveryKeyCodecTests.cs`, `VaultHeaderStoreTests.cs`; `tests/Niskala.SecurityTests/HeaderTamperTests.cs`

**Interfaces (dipakai P4–P6):**
```csharp
public sealed record VaultHeader(Guid VaultId, uint HeaderVersion, uint KdfId, uint KdfMemoryKiB,
    uint KdfIterations, uint KdfParallelism, byte[] PasswordSalt, byte[] RecoverySalt,
    byte[] WrappedVmkPassword, byte[] WrappedVmkRecovery, byte[] HeaderSha256);

public static class VaultHeaderCodec {                  // format biner spec §5 (little-endian)
    public static byte[] Serialize(VaultHeader header); // 8+4+16+4+4+4+4+32+32+60+60+32 = 260 B
    public static VaultHeader Deserialize(ReadOnlySpan<byte> bytes); // FormatException bila invalid/checksum gagal
    public static byte[] HeaderPrefix(VaultHeader header);           // byte 0..akhir recoverySalt
}
public static class RecoveryKeyCodec {
    public static byte[] Generate();                    // 32 B acak
    public static string Encode(ReadOnlySpan<byte> key); // Base32 RFC4648 tanpa padding = 52 char, format 8x6+4
    public static byte[] Parse(string text);            // FormatException bila syntax salah
}
public sealed record VaultCreationOptions(uint KdfMemoryKiB = 65536, uint KdfIterations = 3, uint KdfParallelism = 2);
public sealed record VaultCreationResult(VaultHeader Header, string RecoveryKeyBase32, ISecureBuffer Vmk);

public sealed class VaultKeyManager {
    public VaultCreationResult Create(string password, VaultCreationOptions? options = null);
    public ISecureBuffer UnlockWithPassword(VaultHeader header, string password);      // CryptographicException bila salah
    public ISecureBuffer UnlockWithRecoveryKey(VaultHeader header, string recoveryKeyBase32);
    public byte[] WrapDek(ISecureBuffer vmk, Guid objectId, ReadOnlySpan<byte> dek, out byte[] nonce);
    public byte[] UnwrapDek(ISecureBuffer vmk, Guid objectId, byte[] nonce, ReadOnlySpan<byte> wrapped);
}
public interface IVaultHeaderStore {
    VaultHeader Read(string path);
    void WriteAtomic(string path, VaultHeader header);   // temp + File.Move overwrite:false; buat direktori
    IDisposable AcquireExclusive(string path);           // FileShare.None; IOException bila dipegang proses lain
    IReadOnlyList<string> EnumerateVaultHeaders(string root); // root\*\vault.header
}
public sealed class FileVaultHeaderStore : IVaultHeaderStore { }
```

**Test wajib (TDD):**
- Codec: `Serialize_Deserialize_Roundtrip`; `TamperedSalt_ChecksumFails` (FormatException); `TamperedWrap_AuthFails` (unlock → CryptographicException); `SwapWraps_FailsAuth` (VMK password-wrap dipindah ke slot recovery → gagal).
- KeyManager: `Create_UnlockWithPassword_ReturnsSameVmk`; `WrongPassword_Throws`; `RecoveryKey_Roundtrip`; `RecoveryKey_Wrong_Throws`; `KdfBounds_RejectOutOfRange` (memory 2 GiB → FormatException/refuse).
- RecoveryCodec: `Encode_Len52_Base32`; `Parse_Roundtrip`; `Parse_InvalidChars_Throws`.
- Store: `WriteAtomic_ThenRead_Roundtrip`; `SecondExclusive_Throws`; `Enumerate_FindsVault`.

- [ ] Steps: test → FAIL → implement → PASS → commit `feat: vault header v1, key hierarchy, recovery codec, header store`.

### Task P4: Application — session, use cases, audit, delay, lock scheduler

**Files:**
- Create: `src/Niskala.Application/Services/VaultSession.cs`, `VaultService.cs`, `ProgressiveDelayPolicy.cs`, `IdleLockController.cs`, `src/Niskala.Domain/Contracts/IVaultSession.cs`, `IAuditLog.cs`, `IClock.cs`, `src/Niskala.Domain/Enums/AuditEventType.cs`, `VaultState.cs`, `src/Niskala.Application/DTOs/PendingVault.cs`, `UnlockResult.cs`, `src/Niskala.Storage/AuditLog.cs`
- Test: `tests/Niskala.IntegrationTests/VaultFlowTests.cs`, `tests/Niskala.UnitTests/DelayPolicyTests.cs`, `IdleLockTests.cs`, `AuditLogTests.cs`

**Interfaces (dipakai P5–P6):**
```csharp
public interface IClock { DateTime UtcNow { get; } }
public interface IVaultSession : IDisposable {
    bool IsUnlocked { get; } Guid? VaultId { get; }
    event EventHandler? Locked;
    T UseVmk<T>(VmkUseAction<T> action);   // delegate T VmkUseAction<T>(ReadOnlySpan<byte> vmk); InvalidOperationException bila terkunci
    void Lock();
}
public interface IAuditLog { void Append(AuditEventType type, string detail); bool VerifyChain(); }
public sealed class ProgressiveDelayPolicy {
    public TimeSpan DelayFor(int consecutiveFailures);   // 0,1,2,4,8,16,30 (cap)
    public void RecordFailure(); public void RecordSuccess(); public int ConsecutiveFailures { get; }
}
public sealed class IdleLockController {              // pure: dipanggil timer Desktop
    public bool ShouldLock(DateTime utcNow); public void Touch(DateTime utcNow);
    public TimeSpan Timeout { get; set; }              // 1–30 mnt, default 5
}
public sealed class VaultService : IDisposable {
    public VaultService(IVaultHeaderStore store, VaultKeyManager keys, IAuditLog audit, IClock clock, string vaultRoot);
    public PendingVault CreatePending(string password);          // validasi policy; generate; TIDAK menulis
    public void CommitCreate(PendingVault pending, string typedRecoveryConfirmation, bool acknowledged); // verifikasi 3 grup + ack; WriteAtomic; buka sesi; audit
    public void CancelCreate(PendingVault pending);              // dispose VMK; tidak ada file
    public UnlockResult Unlock(string headerPath, string password);
    public UnlockResult Recover(string headerPath, string recoveryKeyBase32);
    public void Lock();
    public IVaultSession Session { get; }
}
public sealed class PendingVault : IDisposable { public VaultHeader Header { get; } public string RecoveryKeyBase32 { get; } }
public sealed record UnlockResult(bool Success, string? ErrorCode, TimeSpan? RetryAfter);
```

**Perilaku terkunci:** `Unlock`/`Recover` saat delay aktif → `RetryAfter` terisi, tanpa percobaan derivasi. `CommitCreate` mengetik-ulang validasi: 3 grup (6 char) yang diminta ViewModel harus cocok dengan recovery key — parameter `typedRecoveryConfirmation` berisi grup yang diketik user; `acknowledged` wajib true; bila tidak → `InvalidOperationException`, file **tidak** dibuat.

**Test wajib (TDD):**
- `CreateCommit_Unlock_Lock_FullFlow` (temp dir; audit berisi vault.created/auth.success/vault.locked).
- `CommitWithoutAck_Throws_NoFile`; `CancelCreate_LeavesNoFile`; `CreateWriteIsAtomic_NoTempLeft`.
- `WrongPassword_IncrementsDelay`; `DelayActive_BlocksAttempt` (RetryAfter > 0); `Recovery_Success_UnlocksSession`.
- `AfterLock_UseVmkThrows`; `Lock_ZeroesVmk` (via P2 SecureBuffer test hook).
- `Audit_ContainsNoSecrets` (grep password/key base32 dalam file audit salah).
- `IdleLock_DefaultsTo5m_TriggersAtBoundary`; `Timeout_Clamps_1to30`.
- `SecondProcessExclusive_Throws` (store AcquireExclusive dua kali).

- [ ] Steps: test → FAIL → implement → PASS → commit `feat: vault session, use cases, audit, lock policy`.

### Task P5: Desktop UI (WPF MVVM)

**Files:**
- Create: `src/Niskala.Desktop/App.xaml(.cs)` (DI compose root), `Views/CreateVaultWindow.xaml(.cs)`, `UnlockWindow`, `RecoveryWindow`, `ShellWindow`, `ViewModels/CreateVaultViewModel.cs`, `UnlockViewModel.cs`, `RecoveryViewModel.cs`, `ShellViewModel.cs`, `Themes/Theme.xaml` (token dark premium), `Resources/Strings.resx`
- Test: `tests/Niskala.UnitTests/ViewModelTests.cs`

**Interfaces:**
- Consumes: `VaultService`, semua P2–P4.
- Produces: aplikasi yang berjalan; VM testable tanpa WPF dispatcher.

**Perilaku:** CreateVault: password+konfirmasi → tombol Generate → layar recovery key (ditampilkan sekali; tombol salin) → user mengetik 3 grup acak (VM memilih grup 1,4,8) + checkbox → Commit → sukses → Shell. Unlock: password, error "password salah" generik, menghormati RetryAfter (timer countdown), tautan Recovery. RecoveryWindow: input Base32, delay sama. Shell: placeholder navigasi (Dashboard/My Media/Security — nonaktif), tombol Lock, indikator status. Theme: Obsidian background, emerald accent, silver secondary; kontras teks AA.

**Test wajib (TDD untuk VM):** `Unlock_ShowsGenericError_AndRetryAfter`; `Create_RequiresAckAndMatchingGroups`; `Recovery_ParsesFormattedKey`; `Shell_LockCommand_CallsService`; `ViewModel_DoesNotExposeVmk` (public surface tidak memuat ISecureBuffer/VMK).

- [ ] Steps: VM tests → FAIL → implement VM + XAML minimal → PASS → `dotnet build Niskala.sln` → commit `feat: wpf lock screens and shell with dark theme`.
- [ ] Manual demo (setelah build): jalankan app, buat vault, salin recovery key, lock, unlock, pulihkan via recovery; catat hasil di `artifacts/phase1-demo.md` (repo root `artifacts/` di-gitignore? tidak — demo note di-commit kecil, media tidak ada).

### Task P6: Security tests, benchmark, docs, finalisasi

**Files:**
- Create: `tools/Niskala.Tools/Niskala.Tools.csproj` (console: `recover --header <path> --key <text>`), `tests/Niskala.SecurityTests/ZeroizationTests.cs`, `SecretsLeakTests.cs`, `TwoProcessTests.cs`, `tests/Niskala.PerformanceTests/Argon2BenchmarkTests.cs`, `docs/ARCHITECTURE.md`, `docs/SECURITY.md`
- Modify: `Niskala.sln` (+tools project)

**Test wajib:**
- `Zeroization_AfterLock_SecureBufferEmpty`; `SecretsLeak_LogsAndAudit_NoPasswordOrKey` (jalankan flow dengan password canary + key, grep file log/audit).
- `TwoProcess_SecondUnlock_Rejected` dan `Recovery_InChildProcess_Succeeds` via `Process.Start("dotnet", "run --project tools/Niskala.Tools -- recover ...")`.
- `Argon2Benchmark_64MiB3Iter2Parallel_Under3s` (catat angka; assert ≤ 3 s mesin referensi; bila lebih, catat dan turunkan target — keputusan tercatat).
- `FullSuite_Green` (semua test solution).

**Docs:** `ARCHITECTURE.md` — layer map, key hierarchy diagram, format header v1, keputusan (Konscious, binary header, SecureBuffer, delay policy), alur create/unlock/recover/lock. `SECURITY.md` — threat model ringkas PRD §13, batasan (UI-level delay, pagefile/GPU/RAM, SSD erase), pernyataan tanpa klaim berlebih.

- [ ] Steps: tests → FAIL → implement → PASS → docs → commit `feat: security test suite, argon2 benchmark, architecture and security docs`.
- [ ] Final: jalankan `dotnet test Niskala.sln` full; catat angka benchmark; laporkan ke human partner (Phase 1 selesai / penyimpangan).

---

## Peta Ketergantungan

P1 → P2 → P3 → P4 → (P5) → P6. Kerja paralel dengan spike TIDAK dijalankan dalam satu repo state bersamaan dengan commit spike — dispatch P1 menunggu bootstrap spike selesai (hindari dua agen commit bersamaan); setelah itu keduanya berjalan bergantian per task.
