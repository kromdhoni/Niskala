# Product

<!-- impeccable:product-schema 1 -->

## Platform

desktop

Windows desktop application (WPF, .NET 10). Not web, not mobile; no adaptive OS design language. Platform token recorded as `desktop` because the schema's four values (web/ios/android/adaptive) do not cover Windows desktop — future work should read this note rather than assume `web`.

## Users

Personal desktop users (UI in Bahasa Indonesia) who store sensitive photos and videos and want them separated from the public gallery: private, password-protected, organized by category, with encrypted backup and self-controlled recovery. Situations: personal privacy at home/work devices, sharing a machine with others, protecting intimate or sensitive media.

## Product Purpose

NISKALA stores, manages, views, and protects personal photos and videos with modern encryption (AES-256-GCM, Argon2id). Success means: media encrypted at rest with no plaintext copies on disk, seamless unlock→browse→import→export workflow, and an interface calm and trustworthy enough for daily use.

## Positioning

Local-first zero-knowledge private vault: no external NISKALA server ever receives the password, keys, or media content; authenticated encryption with per-object data keys; hash-chained local audit log. (Zero-knowledge here means no external server — not immunity against malware or a device administrator while the app is open.)

## Operating Context

- Offline-first, no network dependency; Windows 11 primary target.
- Workflow: create vault → unlock (password / recovery key) → import media → browse & view → categorize → trash/restore → export/encrypted backup → change password → idle auto-lock (Ctrl+L, panic Ctrl+Shift+L).
- Single-window shell with sidebar navigation; separate modal windows for vault create/pick/unlock/recovery and the media viewer.
- Data lives in `%LOCALAPPDATA%\NiskalaData` (vaults, audit log, logs).

## Capabilities and Constraints

- Features: Dashboard (stats + activity + quick actions), Media Saya (gallery), Impor, Eksport (encrypted backup), Keamanan (security center/integrity), Ganti Password, Trash, Pengaturan.
- Constraints: password never stored in plaintext; metadata sensitive fields encrypted; Argon2id KDF; audit log entries contain no secrets or filesystem paths; UI copy in Bahasa Indonesia.
- Confirmed decisions (user, 2026-12-11): light theme following the uploaded dashboard mockup (supersedes PRD §2 "Dark Premium" for the UI); ALL navigation and features enabled and functional — Import/Export/Settings nav, dashboard auto-load, real activity list, working search, wired quick actions.

## Brand Commitments

- Name: NISKALA; monogram "N" logo; primary color iOS Blue (#0B63CE) — the 2026-12-14 UI pass replaced PRD's Emerald Green with blue at the user's request; light Liquid Glass theme per the 2026-12-11 mockup.
- UI language: Bahasa Indonesia (English expandable later).
- Footer tagline per approved mockup: "Your Private Vault, Your Control." (PRD's older tagline "Your Memories. Your Privacy. Your Sanctuary." stays in docs, not in the shell UI).
- Version label derives from the assembly version (currently v1.0.17), never the mockup's illustrative "v2.0.0".

## Evidence on Hand

- `docs/PRD.md` v1.1 — full product spec (security model, features, principles).
- Uploaded dashboard mockup (2026-12-11) — the pinned visual target for this upgrade.
- `docs/ARCHITECTURE.md`, `docs/SECURITY.md`, `docs/USER_GUIDE.md`, `docs/KNOWN_LIMITS.md`, superpowers specs/plans.
- Runnable WPF app under `src/Niskala.Desktop`; xUnit tests under `tests/`.
- Absences future work must not fabricate: no real usage metrics, no testimonials/customers, no server backend.

## Product Principles

1. Privacy by design and security by default — the vault never weakens protection for convenience.
2. Local-first: everything works offline; no external service learns user data.
3. Minimal data exposure — no plaintext media or secrets on disk, redacted logs.
4. Transparent security limitations — honest copy about what the app does and does not protect against.
5. The interface must never block the vault workflow — every advertised control works or is absent.
