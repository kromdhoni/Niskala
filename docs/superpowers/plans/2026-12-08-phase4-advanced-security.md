# NISKALA Phase 4 — Advanced Security: Implementation Plan

> **Mode CEPAT:** tanpa review per-task, satu final review di akhir Phase 4.

**Goal:** Security Center, Panic Lock, Backup & Restore, Key rotation, Integrity scanner, Secure Trash.

**Spec:** docs/PRD.md §8 (Security Center, Panic Lock, Integrity Scanner, Recovery Key, Encrypted Backup, Key Rotation, Secure Trash), §6.9 (Backup & Restore), §7.5 (Integrity Monitoring), §14.2/14.3 (two-process, chaos).

**Tech Stack:** Niskala.Desktop (WPF MVVM), Niskala.Storage (SQLite + ObjectStorageService), Niskala.Security (existing crypto).

## Global Constraints
- .NET 10, net10.0-windows.
- Tidak ada file media plaintext di folder vault.
- Backup terenkripsi, restore teruji.
- Panic Lock: Ctrl+Shift+L, menutup viewer, menghentikan operasi, mengunci aplikasi.
- Tidak ada klaim production-ready tanpa review independen.

## Tasks

| Task | Isi |
|------|-----|
| 4.1 | Security Center view + ViewModel (enkripsi status, integrity scanner trigger, key management) |
| 4.2 | Panic Lock (Ctrl+Shift+L, shell-wide, menghentikan playback/viewer, lock) |
| 4.3 | Backup & Restore (encrypted backup file, verify, restore) |
| 4.4 | Key rotation (password change → rewrap DEKs, tidak perlu re-encrypt media) |
| 4.5 | Integrity scanner (scan semua objek, laporan kerusakan) |
| 4.6 | Secure Trash (hapus sementara, restore, hapus permanen) |

## Execution Order
4.1 → 4.2 → 4.3 → 4.4 → 4.5 → 4.6.

## After Phase 4
Phase 5 — Quality & Release (integration tests, security tests, performance tests, dependency audit, installer, code signing, documentation, release acceptance).