# NISKALA Phase 5 — Quality & Release: Implementation Plan

> **Mode CEPAT:** tanpa review per-task, satu final review di akhir Phase 5.

**Goal:** Aplikasi siap release: comprehensive integration tests, security tests, performance benchmarks, dependency audit, MSIX installer, code signing, documentation (USER_GUIDE.md), release acceptance criteria.

**Spec:** docs/PRD.md §12 (Non-Functional), §14 (Testing & QA), §16 (Release Acceptance Criteria), §11 (UI/Design)

**Tech Stack:** Niskala.Desktop (WPF MVVM), MSIX/WiX installer, code signing certificate.

## Global Constraints
- .NET 10, net10.0-windows.
- 190+ existing tests must remain green.
- Installer must install app to Program Files, create shortcuts, register file associations.
- Code signing must use valid certificate (or self-signed for testing).
- USER_GUIDE.md must cover all user-facing features.

## Tasks

| Task | Isi |
|------|-----|
| 5.1 | Comprehensive integration tests (end-to-end flows) |
| 5.2 | Security tests (penetration, tamper detection, two-process) |
| 5.3 | Performance benchmarks (dashboard <3s, thumbnail <500ms, Argon2 benchmark) |
| 5.4 | Dependency audit (vulnerable packages, license check) |
| 5.5 | Installer (MSIX/WiX) with code signing |
| 5.6 | Documentation (USER_GUIDE.md) |
| 5.7 | Release acceptance criteria verification |

## Execution Order
5.1 → 5.2 → 5.3 → 5.4 → 5.5 → 5.6 → 5.7.

## After Phase 5
Project is release-ready. Hand off to human partner for independent security review (PRD §16.17).