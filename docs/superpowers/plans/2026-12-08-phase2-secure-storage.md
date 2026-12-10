# NISKALA Phase 2 — Secure Storage Engine: Implementation Plan

> **Mode CEPAT:** tanpa review per-task, satu final review di akhir Phase 2. Eksekusi task-by-task.

**Goal:** Engine penyimpanan aman: SQLite untuk metadata, object storage untuk media terenkripsi, atomic import, dan integrity verification. Tidak ada file media plaintext di folder vault.

**Spec:** docs/PRD.md §5 (key hierarchy), §6.4 (media import), §7.2 (chunked streaming), §9 (struktur penyimpanan + format object), §15 (Phase 2 roadmap).

**Tech Stack:** Microsoft.Data.Sqlite (SQLite) di Niskala.Storage; objek terenkripsi di `objects/`; DEK wrap via VaultKeyManager (P3); chunked crypto via ChunkedEncryptor/DecryptedReadStream (spike).

**Dependency:** P1–P6 selesai. P2 menunggu P1.

## Global Constraints

- .NET 10, net10.0-windows.
- AES-256-GCM, Argon2id (via P2/P3).
- DEK per object, wrap by VMK (AAD = objectId || "dek").
- Chunk 4 MiB, nonce unik per chunk, manifest terautentikasi.
- Tidak ada plaintext media di folder vault.
- Semua metadata sensitif di-enkripsi sebelum masuk SQLite.
- WAL/journal/temp file SQLite dilindungi (tidak boleh bocorkan metadata sensitif).
- Atomic import: objek + DB record sebagai satu transaksi; crash = tidak ada objek setengah jadi.
- TDD wajib per task.

## Tasks

| Task | Isi |
|------|-----|
| 2.1 | SQLite DB + metadata terenkripsi: DbContext/schema, objects table, sensitive field encryption, WAL mode, DB di `NiskalaData/database/vault.db` |
| 2.2 | Object storage service: write/read objek terenkripsi ke `objects/<xx>/<objectId>`, DEK wrap by VMK, object manifest |
| 2.3 | Atomic import transaction: import flow sebagai satu transaksi (objek + DB), crash recovery, tidak ada plaintext sisa |
| 2.4 | Object CRUD + integrity verification: daftar/ambil/hapus objek, verifikasi chunks + manifest |

## Execution Order

2.1 → 2.2 → 2.3 → 2.4. Setiap task: test (RED) → implement (GREEN) → build 0/0 → test → commit → berikutnya.

## After Phase 2

Phase 3: Media Experience (Dashboard, Gallery, Image Viewer, Video Streaming dengan LibVLC Jalur A, Category, Search).
