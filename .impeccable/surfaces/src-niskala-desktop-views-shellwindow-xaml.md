---
version: 1
slug: "src-niskala-desktop-views-shellwindow-xaml"
primary_target: "src/Niskala.Desktop/Views/ShellWindow.xaml"
related_targets: ["src/Niskala.Desktop/Themes/Theme.xaml","src/Niskala.Desktop/Views/DashboardView.xaml"]
---

# Surface brief — NISKALA unlocked shell (WPF desktop)

Mode: **Operate**. Primary target: `src/Niskala.Desktop/Views/ShellWindow.xaml`; related: `Themes/Theme.xaml`, `Views/DashboardView.xaml`, all inner views.

## Scope & job

The whole unlocked application shell (sidebar, topbar, dashboard) plus a consistency pass over every inner view. The user opens the vault to import, browse, protect, and back up private media; they must read vault state and reach any feature in one glance and one click. The uploaded dashboard mockup (2026-12-11) is the pinned visual target for this round.

## Audience / task / constraints

Owner-user of a personal encrypted vault, daily use, Bahasa Indonesia UI. Must not break: idle auto-lock, panic lock, encrypted storage pipeline, viewer windows. Confirmed 2026-12-11: light theme per mockup; ALL nav items and placeholder features (search, quick actions, dashboard stats, activity list) enabled and functional.

## Direction contract

THESIS: A private vault that reads as calm consumer software — the shell leads with living vault state (status pill, real stats, real activity) instead of a menu of dead placeholders; it refuses the grey admin panel with disabled buttons.

OWN-WORLD: White ground (#FAFBFC) over white surfaces (#FFFFFF) and soft slate wells (#F3F5F8); emerald as the one committed color, doing state and accent jobs — darkened from the mockup's #10B981/#2ECC9B to #047857 (accent, white-on-emerald 5.5:1) and #065F46 (gradient start) because the craft floor requires ≥4.5:1 and white on #10B981 measures 2.5:1; slate #1F2A37 text, muted #5D6B7C, danger #DC2626; pastel icon tiles (blue/purple/amber/mint) on 12–16 px-radius bordered cards; Segoe UI Variable Display. Signature: the emerald gradient welcome banner with floating media-glyph tiles around the N monogram, echoed by the pill-shaped "Vault Terbuka" state in the rail.

STORY: The vault is open, protected, and healthy; every control shown works. First read: status, then stats, then today's activity, then the next action.

FIRST VIEWPORT: 240 px rail (logo block + Private Vault caption, Vault Terbuka pill, 8 icon+label nav items with emerald active state, version + tagline footer) | topbar (wide search with Ctrl+K hint, theme, bell with dot, avatar menu) above: gradient banner + Vault Aman card, four stat cards with pastel tiles and arrow affordances, activity list beside quick actions.

FORM: Side-rail shell with topbar and card-grid dashboard — position 1 of 1; the user-pinned mockup is the only candidate. Seed roll (run 2026-12-11): key afdca09e6e5791daa8094c14d4192be3, mode unscoped, source api, approved pool c3b204a1eed6 (306/564 human-approved), dealt indices 7, 3, 1 (index 7 leads) — the dealt structures informed the card-grid dashboard composition. Reproduce with `impeccable concept-seed --scope surface --from afdca09e6e5791daa8094c14d4192be3 --candidate-count 7`.

FINISH: unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance.

## Memorable moment

The emerald gradient banner with floating media tiles — and the fact that behind it, every previously dead control now works.

## Unresolved decisions

- Sun/theme toggle stays visible per mockup but light-only (dark mode explicitly deferred by user).
- Version label keeps the real build version (v1.0.7), not the mockup's illustrative v2.0.0.
