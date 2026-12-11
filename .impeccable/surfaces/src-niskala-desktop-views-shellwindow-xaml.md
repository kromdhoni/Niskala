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

THESIS: A private vault that reads as a sheet of Apple Liquid Glass over a calm aurora — translucent controls float above the work instead of boxed white panels; it refuses the grey admin panel and refuses glass so clear that text drowns in it.

OWN-WORLD: Pale aurora wash ground (mint → mist → powder blue) with blurred pastel fields behind the shell; glass surfaces are translucent white gradients (cards ~78% white, rail/topbar ~88%) carrying a specular top rim and a white edge, so the aurora bends through them without ever sitting under body text at full strength. Emerald stays the one committed color and the only tinted glass: nav selection, status pill, and primary actions are emerald-tinted lenses (core kept near-opaque #065F46→#047857 so white text stays ≥4.5:1), while pastel tile roles (blue/purple/amber/mint) become translucent tints of the same hues. Slate #1F2A37 / muted #5D6B7C / danger #DC2626 unchanged, on glass alphas chosen to keep every text pair ≥4.5:1 (donor discipline: acetate-manual challenger — solve alpha for the contrast band, never decorate with opacity). Segoe UI Variable Display unchanged. Signature: pressable glass that swells under the pointer and settles with a short spring (donor discipline: consumer-app challenger — the accent color appears only where something can be pressed, and press is a spring, not a bounce on entry); the emerald gradient banner with floating glass media tiles around the N monogram survives, now as a tinted lens.

STORY: The vault is open, protected, and healthy; every control shown works. First read: status, then stats, then today's activity, then the next action — now read through glass, with the rail and topbar floating over the aurora field.

FIRST VIEWPORT: 240 px glass rail (logo block + Private Vault caption, Vault Terbuka glass pill, 8 nav items whose active item is an emerald-tinted glass capsule, version + tagline footer) | floating glass topbar (wide glass search with Ctrl+K hint, glass theme/bell/avatar capsules) above: emerald-tinted glass banner + glass Vault Aman card, four glass stat cards with translucent pastel tiles and glass arrow capsules, glass activity list beside translucent quick actions.

FORM: Side-rail shell with topbar and card-grid dashboard — structure unchanged (Operate: the world lends material, palette, density, and the spring-press signature; navigation and controls stay the standard WPF ones). Replacement material world pinned by the user (Apple Liquid Glass; bilalgursen/liquid-glass is React/WebGL and is emulated natively in WPF XAML, not copied). Seed roll (run 2026-12-11): `seed:532af0a4017099d8`, mode operate, source api, approved pool c3b204a1eed6 (306/564 human-approved), assigned candidate 3; the brief-pinned direction beats the roll, and the roll's challengers were weighed: consumer-app surface competitive (kept: action-only accent + spring press), acetate manual competitive (kept: alpha solved for contrast), exposure record / orienteering / doujin catalog / Crouwel specimen declined (photo-darkroom, map, newsprint, and poster grammars cannot carry a vault's clarity).

FINISH: unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance.

## Memorable moment

The emerald gradient banner with floating media tiles — and the fact that behind it, every previously dead control now works.

## Unresolved decisions

- Sun/theme toggle stays visible per mockup but light-only (dark mode explicitly deferred by user).
- Version label derives from the assembly version (single source: Desktop csproj `<Version>` bumped together with WiX Product Version), not the mockup's illustrative v2.0.0.
