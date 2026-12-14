# NISKALA — Architecture (Phase 1)

Status: Phase 1 (Security Foundation) selesai implementasi. Dokumen ini mendeskripsikan apa yang ada di kode hari ini, bukan rencana.

## Layer map (dependency rule)

```
Niskala.Desktop (WPF, MVVM)
    → Niskala.Application (use cases, session, delay, idle policy)
    → Niskala.Security    (Argon2id, AES-256-GCM, SecureBuffer, key hierarchy)
    → Niskala.Storage     (vault.header store, audit log)
    → Niskala.Domain      (entities, contracts, enums — tanpa dependensi)
```

- `Application` juga mereferensikan `Security` (konkret `VaultKeyManager`) — kompromi yang disadari;
  kontrak kunci ada di `Domain.Contracts`. Revisit saat DI interface `IVaultKeyManager` diperlukan.
- `Niskala.Media` disiapkan untuk Phase 3 (belum berisi kode).
- `tools/Niskala.Tools` — console operator untuk verifikasi lintas-proses (unlock/recover, exit code, tanpa cetak kunci).

## Key hierarchy

```
Password ──Argon2id(salt 32B, params)──► KEKp ─┐
                                              ├─ AES-256-GCM wrap ──► VMK (32 B acak)
Recovery Key (32 B, Base32 52 char) ─Argon2id─► KEKr ─┘        │
                                                               ▼
                                          (Phase 2) WrapDek: VMK ─► DEK per objek
```

- VMK hanya hidup di `SecureBuffer` (pinned `byte[]`, `CryptographicOperations.ZeroMemory` saat dispose) milik `VaultSession`.
- `Lock()` men-zero VMK, melepas handle eksklusif, dan menolak semua operasi lanjutan (`ObjectDisposedException`).
- Wrap payload: `nonce(12) ‖ ct(32) ‖ tag(16) = 60 B` per slot (tanpa field panjang; VMK 32 B implisit per versi).

## vault.header v1 (biner, little-endian, 260 byte)

| Offset | Ukuran | Field |
|---|---|---|
| 0 | 8 | magic `NISKVLT1` |
| 8 | 4 | headerVersion u32 = 1 |
| 12 | 16 | vaultId (Guid) |
| 28 | 4 | kdfId u32 = 1 |
| 32 | 4 | kdfMemoryKiB u32 |
| 36 | 4 | kdfIterations u32 |
| 40 | 4 | kdfParallelism u32 |
| 44 | 32 | passwordSalt |
| 76 | 32 | recoverySalt |
| 108 | 60 | wrappedVmkPassword (`nonce ‖ ct ‖ tag`) |
| 168 | 60 | wrappedVmkRecovery |
| 228 | 32 | headerSha256 (SHA-256 byte 0..228) |

- `headerPrefix` = byte 0..**108**; AAD wrap = `headerPrefix ‖ purpose` (`vmk:password` / `vmk:recovery`).
- Validasi saat deserialize/unlock: magic, versi, kdfId, panjang slot, checksum, batas KDF
  (memory 1 MiB–1 GiB, iter 1–10, parallelism 1–8) — pelanggaran → `FormatException`, tidak pernah di-clamp.
- Penulisan atomik: `<path>.tmp` + fsync + `File.Move(overwrite:false)`. Selama unlocked, header dipegang
  `FileShare.None`; proses kedua ditolak.

## Alur utama

- **Create**: `VaultService.CreatePending` (VMK + salts di memori, tanpa file) → UI tampilkan Recovery Key sekali
  → user ketik ulang grup 1/4/8 + centang → `CommitCreate` → header ditulis atomik → sesi terbuka → audit `vault.created`.
  Batal/crash sebelum commit = tidak ada vault. Gagal acquire eksklusif SETELAH header tertulis: header dipertahankan
  (memuat satu-satunya VMK terbungkus), operasi gagal jelas.
- **Unlock**: KDF dari parameter header → GCM unwrap → sesi + handle eksklusif → audit `auth.success` / `auth.failure`.
- **Recover**: sama, jalur `vmk:recovery` (Phase 1 = unlock alternatif; reset password = Phase 4).
- **Lock**: tombol / `Ctrl+L` / idle (default 5 mnt, interval timer 1 dtk ≤ batas 15 dtk) / `SessionSwitch.SessionLock`
  → VMK di-zero, audit `vault.locked`.

## Keputusan teknis (ringkas)

| Topik | Keputusan | Alasan |
|---|---|---|
| Argon2id | Konscious 1.3.1 di balik `IKeyDerivation` | tanpa dependensi native; lolos KAT RFC 9106 |
| Header | biner fixed-layout v1 | deterministik, AAD mudah, versi eksplisit |
| Kunci di memori | `SecureBuffer` pinned + zero | zeroing deterministik tanpa GC move |
| Delay login | in-memory, 0/1/2/4/8/16/30 s (password & recovery) | proteksi UI, bukan proteksi offline |
| Audit | hash-chain SHA-256 per baris | tamper terdeteksi (`VerifyChain`) |
| AES-GCM | BCL `AesGcm` (tag 16 B, nonce 12 B acak) | lolos KAT NIST Case 16 |
| UI | WPF MVVM, CommunityToolkit, tema Liquid Glass / iOS Blue | VM testable tanpa dispatcher |

## Struktur solusi

```
Niskala.sln
├─ src/Niskala.Domain | Application | Security | Storage | Media | Desktop
├─ tests/Niskala.UnitTests | IntegrationTests | SecurityTests | PerformanceTests
└─ tools/Niskala.Tools
```

Angka benchmark Argon2id dan batasan keamanan: lihat `docs/SECURITY.md`.
