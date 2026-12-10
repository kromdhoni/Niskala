# NISKALA Phase 3 — Media Experience: Implementation Plan

> **Mode CEPAT:** tanpa review per-task, satu final review di akhir Phase 3.

**Goal:** Pengalaman media lengkap — dashboard, gallery, image viewer, video streaming (LibVLC Jalur A), category management, search. Semua media terenkripsi di objek, tidak ada plaintext di disk.

**Spec:** docs/PRD.md §6 (fitur utama), §7.4 (memory/clipboard/cache), §9.1 (format object), §11 (UI), §15 (Phase 3 roadmap).

**Tech Stack:** Niskala.Media (classlib, net10.0-windows), Niskala.Desktop (WPF MVVM), ObjectStorageService (Phase 2), LibVLCSharp (spike T5, Jalur A).

**Dependency:** Phase 1 & 2 selesai. Media project bergantung ke Niskala.Storage + Niskala.Security.

## Global Constraints
- Tidak ada file media plaintext di folder vault (PRD §6.4, §6.6, §12).
- Dekripsi ke buffer memori, streaming untuk file besar (PRD §6.4, §7.2).
- Video via LibVLC over DecryptedObjectStream (Jalur A, disetujui).
- Thumbnail tidak disimpan plaintext di disk.
- UI tidak freeze saat impor (async).
- TDD wajib per task.

## Tasks

| Task | Isi |
|------|-----|
| 3.1 | Niskala.Media project + MediaItem/Category entities + MediaStreamingService |
| 3.2 | Desktop Views/ViewModels: Dashboard + Gallery (grid) |
| 3.3 | Image viewer (WPF BitmapSource dari stream) + Video player (LibVLC) |
| 3.4 | Category management (tambah/ubah/hapus/pindah) + Search |

## Execution Order
3.1 → 3.2 → 3.3 → 3.4. Setiap task: test (RED) → implement (GREEN) → build 0/0 → test → commit → berikutnya.

## After Phase 3
Phase 4 — Advanced Security (Security Center, Panic Lock, Backup & Restore, Key rotation, Integrity scanner, Secure Trash).
