# NISKALA — Security Notes (Phase 1)

Status kejujuran dulu: **Phase 1 adalah fondasi keamanan lokal**, bukan produk anti-forensik.
Dokumen ini menyatakan apa yang dilindungi, apa yang tidak, dan angka ukur nyata.

## Yang dilindungi (dalam batasnya)

- **Vault at rest**: VMK 256-bit acak dibungkus AES-256-GCM dengan dua KEK terpisah (password & Recovery Key).
  Tanpa kredensial, isi vault (Phase 2+) tidak terbaca. Format header v1 checksum + GCM menolak tamper apa pun
  (salt, wrap, swap slot, pemotongan).
- **Brute-force offline per kredensial**: Argon2id 64 MiB/3 iter/2 paralel (~0,9 s per tebakan di mesin referensi)
  membuat tebakan mahal; parameter tervalidasi batas saat unlock (header tamper tidak bisa memaksa KDF ekstrem).
- **Kunci di memori**: VMK hanya di `SecureBuffer` pinned; `Lock()` (manual/`Ctrl+L`/idle/session-lock) men-zero dan
  menolak operasi lanjutan. Log & audit tidak memuat password/key (diuji dengan canary).
- **Integritas audit**: hash-chain SHA-256 per baris; `VerifyChain` mendeteksi edit/hapus.

## Yang TIDAK dilindungi (klaim jujur)

- **Attacker dengan akses admin/kernel** pada mesin yang sama (keylogger, dump memori, hypervisor) — tidak ada klaim.
- **Pagefile / hibernation / crash dump**: VMK pinned tetap bisa masuk pagefile. Batas diketahui; mitigasi
  (`VirtualLock`, `PROCESS_MODE_BACKGROUND`) dievaluasi di fase berikutnya.
- **GPU/RAM forensik**: `ZeroMemory` adalah zeroing deterministik pada `byte[]` managed — tidak menjamin byte
  tidak pernah terekam di register/stack transient.
- **SSD wear-leveling**: file terhapus tidak dijamin hilang secara fisik; hapus vault = unlink logis.
- **Delay login adalah proteksi UI** (in-memory, reset saat restart), **bukan** proteksi offline; proteksi offline
  datang dari Argon2id + panjang password (min 12) + entropy Recovery Key (256-bit).
- **Recovery Phase 1 = unlock alternatif**; password tidak bisa direset dari recovery (reset = Phase 4 key rotation).
- Satu vault per instalasi pada P1; multi-vault UI menyusul (store sudah mendukung enumerasi).

## Parameter & angka terukur (mesin referensi)

- Argon2id default: **64 MiB / 3 iter / 2 paralel / output 32 B**.
- Benchmark (median 3 run, warm JIT): **≈ 0,86–1,0 s** per derivasi — target test ≤ 3 s (ada margin besar).
  Angka terbaru dilihat dari output `Argon2Benchmark_64MiB3Iter2Parallel_Under3s`.
- AES-256-GCM: KAT NIST Case 16 lulus (test `AesGcm_NistKat_Case16_Matches`); Argon2id KAT RFC 9106 §5.1 lulus
  (test `Argon2id_Rfc9106_Kat_Matches`).

## Verifikasi dua proses & kebocoran (otomatis)

- `TwoProcess_SecondUnlock_Rejected` — proses kedua tidak bisa membuka vault yang sedang dipegang (`FileShare.None`).
- `Recovery_InChildProcess_Succeeds` — recovery bekerja dari proses terpisah (`tools/Niskala.Tools`).
- `SecretsLeak_LogsAndAudit_NoPasswordOrKey` — password canary & recovery key tidak muncul di log maupun audit;
  setengah kunci pun tidak.

## Kelemahan yang diterima secara eksplisit (dengan catatan)

1. Progressive delay in-memory — restart proses menghapus penalti.
2. Audit log Phase 1 di `NiskalaData\audit\audit.log` (global, bukan per-vault).
3. Argon2id managed (Konscious) — bukan libsodium; trade-off dependensi native vs ekosistem.
4. Recovery Key ditampilkan sekali di layar; tangkapan layar/screen-recorder di mesin pengguna di luar kendali app.
