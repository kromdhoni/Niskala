---
name: NISKALA
description: Calm consumer vault — Apple-style Liquid Glass material over a pale blue aurora, one committed iOS-blue accent, native WPF.
colors:
  accent: "#0B63CE"
  accent-deep: "#0847A6"
  accent-tint: "#E9F1FE"
  accent-soft: "#D2E3FC"
  slate: "#1F2A37"
  muted: "#5D6B7C"
  danger: "#C81E1E"
  aurora-light: "#F1F5FC"
  aurora-mist: "#F7F9FD"
  aurora-blue: "#EDF2FB"
  glass-card: "#94FFFFFF"
  glass-strong: "#E0FFFFFF"
  glass-edge: "#A6FFFFFF"
  glass-hairline: "#A68FA2BF"
  tile-blue: "#CCDBEAFE"
  tile-purple: "#CCEDE9FE"
  tile-amber: "#CCFEF3C7"
  tile-slate: "#CCE6EBF3"
typography:
  title:
    fontFamily: "Segoe UI Variable Display, Segoe UI"
    fontSize: "24px"
    fontWeight: 600
  body:
    fontFamily: "Segoe UI Variable Display, Segoe UI"
    fontSize: "14px"
    fontWeight: 400
  caption:
    fontFamily: "Segoe UI Variable Display, Segoe UI"
    fontSize: "12px"
    fontWeight: 400
  mono-secret:
    fontFamily: "Consolas, Cascadia Mono, Courier New"
    fontSize: "17px"
    fontWeight: 400
rounded:
  card: "20px"
  capsule: "20px"
  input: "14px"
  tile: "12px"
  rail: "26px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
  xxl: "24px"
  page-gutter: "24px,20px"
  shell-gutter: "12px"
components:
  button-primary:
    backgroundColor: "{colors.accent-deep}"
    textColor: "#FFFFFF"
    rounded: "{rounded.capsule}"
    padding: "20px 10px"
  button-ghost:
    backgroundColor: "{colors.glass-card}"
    textColor: "{colors.slate}"
    rounded: "{rounded.capsule}"
    padding: "20px 10px"
  card:
    backgroundColor: "{colors.glass-card}"
    rounded: "{rounded.card}"
    padding: "18px 16px"
  input:
    backgroundColor: "{colors.glass-card}"
    textColor: "{colors.slate}"
    rounded: "{rounded.input}"
    padding: "12px 9px"
---

# NISKALA — DESIGN.md

Design system for the NISKALA desktop shell (WPF, .NET 10). Source of truth for
every UI file under `src/Niskala.Desktop`. Direction contract:
`.impeccable/surfaces/src-niskala-desktop-views-shellwindow-xaml.md`.
Product record: `PRODUCT.md`.

World: **calm consumer vault in Liquid Glass** — light, pale-blue aurora ground,
translucent glass surfaces with specular rims, one committed iOS blue (the only
tinted glass), pastel tile roles, real state instead of dead placeholders. Not a
grey admin panel, not a dark "premium" console, not clear glass so transparent
that text drowns in the backdrop. The material emulates Apple's Liquid Glass
natively in WPF XAML (the referenced React/WebGL library is a web artifact and
is never copied into this desktop app).

The palette swapped from emerald to iOS blue in the 2026-12-14 pass. Blue is
the only accent hue; every green token is gone (`Emerald*` → `Accent*`,
`GlassEmeraldTintBrush` → `GlassAccentTintBrush`, `DotGreenBrush` →
`DotActiveBrush`, `TileMint*` → `TileCyan*`/`TileSlate*`).

---

## 1. Color

All colors are declared once in `src/Niskala.Desktop/Themes/Theme.xaml` as
`Color` keys, exposed as `SolidColorBrush` keys of the same name + `Brush`.
Never hardcode a hex value in a view.

### Ground & text

| Role | Token | Value | Use |
|---|---|---|---|
| App ground | `BackgroundBrush` | `#F5F7FB` | legacy solid ground (kept for small functional fills) |
| Aurora ground | `AuroraBrush` | `#F1F5FC → #F7F9FD → #EDF2FB` diagonal | window background (`WindowBaseStyle`) — the pale field glass floats over |
| Surface | `SurfaceBrush` | `#FFFFFF` | small opaque functional fills only (chips, rings) — never a card |
| Well | `SurfaceAltBrush` | `#B8EFF3F9` (72% blue-white) | input wells, inset areas, tile fills |

### Liquid Glass material

Glass is a **layered alpha gradient + specular rim + hairline**, never opacity
alone. Alphas are solved for the contrast band: every text pair below was
measured over the worst backdrop (strongest aurora blob under the lowest-alpha
layer) and stays ≥ 4.5:1.

| Token | Value | Use |
|---|---|---|
| `GlassBrush` | `#EBFFFFFF → #94FFFFFF (58%) → #BFEFF5FD` | cards (`SurfaceCardStyle`, `CardButtonStyle`) — bright top, translucent middle the aurora bends through, cool blue-white caustic foot |
| `GlassStrongBrush` | `#F2FFFFFF → #E0FFFFFF` (95%→88%) | rail, topbar, popups, small glass discs — chrome that carries text stays near-opaque |
| `GlassWellBrush` | `#A6FFFFFF` (65%) | search well |
| `GlassSpecularBrush` | white 88%→35%→0→18%→30% top-to-bottom | specular overlay inside button/input templates (top rim + lower caustic) |
| `GlassSpecularTintedBrush` | white 28%→8%→0→18% | specular over the blue tint (kept weak so the label band stays dark) |
| `GlassRimBrush` | white 96%→70%→35%→slate 40%, top-to-bottom | 1 px **gradient rim** on every glass surface: bright crown, cool slate foot; replaces the flat white edge where a solid line looked pasted on |
| `GlassSheenBrush` | radial, origin `0.18,0`, white 50%→15%→0 | soft light source pooled in the upper-left of the rail, topbar and modals |
| `GlassEdgeBrush` | `#A6FFFFFF` (65% white) | flat rim on colored glass (primary button, logo) |
| `GlassHairlineBrush` | `#A68FA2BF` (65% slate-blue) | outer definition hairline where the rim would vanish on the pale aurora: cards, rail/topbar edges, search, icon buttons |
| `GlassAccentTintBrush` | `#D9E9F1FE → #BFE9F1FE` | blue-tinted lens: active nav capsule (`AccentDeepBrush` on it ≈ 7.8:1) |
| `GlassPrimaryBrush` | `#F20A56B8 → #EB0B63CE` (95%→92%) | tinted-glass primary core; alpha never below 0.92 — white label measures **5.0:1** over the worst blob |
| `BannerGradientBrush` | `#E6DCEBFE → #D9EDF4FE → #F2F7FCFF` | welcome banner as a tinted lens (90% blue glass) |
| `PopupSurfaceBrush` | `#FAFFFFFF → #F2F7FAFF` | dropdown/popover surface (near-opaque so menu text stays crisp) |

Measured worst cases (text over the 58% glass middle over the strongest blob):
Slate 13.24:1, Muted 4.96:1, `AccentBrush` 5.18:1, `AccentDeep` 7.77:1,
Danger 4.91:1. On plain white: `AccentBrush` 5.69:1, `AccentDeep` 8.53:1,
Danger 5.74:1. Lowering any glass alpha without re-measuring against this
table is a breaking change.

| Primary text | `SlateBrush` | `#1F2A37` | headings, body, numbers |
| Secondary text | `MutedBrush` | `#5D6B7C` | captions, hints, status, footer |
| Border | `BorderBrush` | `#E4E9F2` | card and input hairlines (1 px) |
| Danger | `DangerBrush` | `#C81E1E` | errors, destructive actions (5.74:1 on white, ≥4.9 on glass) |

### Blue (the one committed color)

| Token | Value | Use |
|---|---|---|
| `AccentBrush` | `#0B63CE` | accent text, active nav, focus border, links — white on it is **5.69:1** |
| `AccentDeepBrush` | `#0847A6` | gradient start, pressed states, active nav label |
| `AccentTintBrush` | `#E9F1FE` | active nav fill, selected pill, empty-state icon tile |
| `AccentSoftBrush` | `#D2E3FC` | banner wash, badge fill, hover border |
| `AccentGradientBrush` | `#0A56B8 → #0B63CE`, 0,0 → 1,1 | logo monogram, status dot ring |
| `BannerGradientBrush` | `#DCEBFE → #EDF4FE → #F7FCFF` | welcome banner field (light, not the primary button) |
| `TextOnAccentBrush` | `#FFFFFF` | text/icon on blue only |

> **Why not `#007AFF`.** Apple's system blue fails on text-bearing surfaces:
> 4.02:1 on white. The hue family is kept and the lightness is solved so the
> accent can carry 12–14 px labels; do not lighten `AccentBrush` without
> re-measuring white-on-it and slate-on-glass.

### State dots & warnings

`DotActiveBrush #0B63CE` (vault open/healthy), `AmberWarnBrush #B45309`
(warning text), `SilverBrush #6B7688` (inactive glyph). These are non-text or
large-glyph only.

### Pastel tile roles

Icon tiles are **translucent tinted glass + darker icon of the same hue**
(tint at 80% alpha, `#CC…`, so the card glass shows through). The pair is
a unit — never swap the icon color onto a different tint.

| Tint (background) | Icon | Role |
|---|---|---|
| `TileBlueBrush #CCDBEAFE` | `TileBlueIconBrush #2563EB` | Foto |
| `TilePurpleBrush #CCEDE9FE` | `TilePurpleIconBrush #7C3AED` | Video |
| `TileAmberBrush #CCFEF3C7` | `TileAmberIconBrush #B45309` | Ubah Password / warning roles |
| `TileSlateBrush #CCE6EBF3` | `TileSlateIconBrush #475569` | Ekspor Data |

Rule: a role keeps its hue forever (Foto = blue, Video = purple, Ekspor =
slate, Ubah Password = amber). Reassigning a hue to a new role is a breaking
change.

---

## 2. Type

`Segoe UI Variable Display, Segoe UI` everywhere. Monospace only for secrets
(recovery key, hashes): `Consolas, Cascadia Mono, Courier New`.

| Style key | Size / weight | Foreground | Use |
|---|---|---|---|
| `TitleTextStyle` | 24 / SemiBold | Slate | page title ("Selamat Datang…", "Media Saya") |
| `StatNumberTextStyle` | 26 / Bold | Slate | dashboard stat numbers |
| `SectionTitleTextStyle` | 15 / SemiBold | Slate | card and section headings |
| `BaseTextStyle` | 14 / Regular | Slate | body, list rows, button-adjacent copy |
| `CaptionTextStyle` | 12 / Regular | Muted | labels, hints, timestamps, footer |
| `ErrorTextStyle` | 13 / Regular | Danger | inline validation, wrapped |
| `MonospaceTextStyle` | 17 / Regular | Accent | recovery key, fingerprint, hash |

Scale is four steps (12 · 14 · 15 · 24 with 26 for numbers). Do not introduce a
fifth size. Hierarchy comes from weight and color, not from adding sizes.

---

## 3. Icons

- **Author:** `src/Niskala.Desktop/Icons.cs` — frozen `Geometry` strings,
  24×24 viewBox, used via `{x:Static icons:Icons.<Name>}`.
- **Render:** `IconStyle` (`TargetType="Path"`) — `Stretch=Uniform`,
  `StrokeThickness=1.7`, round joins and caps, `Fill=Transparent`. Set
  `Width`/`Height` on the element (14 small, 16 nav, 18–20 button, 22–24 tile).
- **Color:** `Foreground` on the container, or `Stroke` for an override. Never
  `Fill` — filled and stroked icons must not mix in one row.
- **Sizes in use:** 14 (inline/meta), 16 (nav rail, buttons), 18–20 (card
  actions), 22–24 (stat and quick-action tiles).

**Refuse list:** emoji, text glyphs (✓ ★ ⚠), Segoe UI Symbol, Wingdings, and
icon fonts of any kind. A pictogram is a `Path`, always.

---

## 4. Shape, depth, spacing

- **Radius:** 14 (inputs, nav rows), 12 (small tiles), 18 (popups, quick
  actions, icon capsules), 20 (cards, banner, capsule controls), 26 (floating
  rail). Round corners, no sharp cards. **Capsule rule:** a pill's radius equals
  half its height (≈20 px at the standard 40 px control height) — never 999:
  WPF clamps an oversized radius to half the width and renders an ellipse/leaf,
  not a capsule (verified in the Unlock window capture, 2026-12-11).
- **Border:** 1 px hairline/gradient rim. On glass the outer line is
  `GlassRimBrush` (bright crown → slate foot) or `GlassHairlineBrush` where a
  neutral definition is wanted; the flat white `GlassEdgeBrush` goes on colored
  glass only. Cards are hairlined + shadowed; do not stack a heavy border on a
  heavy shadow.
- **Shadow:** `GlassShadowEffect` (blur 30, depth 6, 9% navy) for every floating
  glass surface; `GlassShadowHoverEffect` (44 / 10, 13%) on hover;
  `CardShadowEffect`/`TileShadowEffect` remain for legacy small tiles. Every
  shadow has an offset and a soft blur — no hard-offset neobrutalist shadows,
  no glow.
- **Aurora field:** the shell paints three blurred ellipses (blue `AccentSoft`
  85%, sky `TileBlue` 80%, violet `TilePurple` 70%; `BlurEffect` radius 70)
  behind the floating rail/topbar/cards in `ShellWindow.xaml` — vector shapes,
  not raster assets. They are the backdrop the glass alphas were measured
  against; do not saturate them without re-measuring §1.
- **Floating chrome:** the rail and topbar are inset glass panels with 12 px
  gutters on all sides, each with its own rounded corners and shadow. The aurora
  continues behind them on every edge — chrome is not a solid column glued to
  the window frame.
- **Press spring (signature motion):** pressable glass swells under the pointer
  — template `Bd` scales to 0.92–0.98 on press (180 ms `BackEase` EaseOut) and
  springs back to 1 on release (320 ms, amplitude 0.7). RenderTransform only:
  layout never moves, nothing depends on the motion to be understood, and
  there is no entrance/bounce animation anywhere else.
- **Spacing scale:** 4 · 8 · 12 · 16 · 20 · 24 · 32. Page gutter is
  `Margin="24,20"`; card padding is 16–24; between a heading and its body is
  6–8.

---

## 5. Components

Defined in `Theme.xaml`; consume by key, never restyle per view.

| Key | Kind | Notes |
|---|---|---|
| `NavItemStyle` | RadioButton (rail) | 8 nav items, `GroupName="MainNav"`. Rest = transparent; Hover = `GlassBrush`; Checked = blue-tinted glass capsule (`GlassAccentTintBrush` + specular + hairline), `AccentDeepBrush` icon + label. Keyboard focus = 1 px `AccentBrush` rim. **Never ship a disabled nav item.** |
| `IconButtonStyle` | Button | 36 square clear-glass capsule (`GlassBrush` + specular + rim), hover = `GlassStrongBrush`. Bell, theme, close, expand. |
| `CardButtonStyle` | Button | frosted glass card (`GlassBrush` + specular overlay), 20 radius, `GlassShadowEffect` — stat cards, Vault Aman. |
| `GhostButtonStyle` | Button | clear glass capsule, gradient rim — secondary action (Muat Ulang, Batal). |
| `PillButtonStyle` / `PrimaryButtonStyle` | Button | tinted-glass capsule (`GlassPrimaryBrush` core + tinted specular), white label ≥5:1 — primary action (Buka, Simpan, Impor). Hover clarifies to the opaque `AccentGradientBrush`. |
| `SurfaceCardStyle` | Border | static glass card (`GlassBrush` gradient, 20 radius, rim, `GlassShadowEffect`). The page's default container. |
| `PillBadgeStyle` | Border | glass capsule (16 radius = half height), rim — status ("Vault Terbuka"), counts. |
| `QuickActionStyle` | Button | 18 radius translucent pastel tint + specular overlay + white glass rim; 2×2 grid on the dashboard. |
| `SearchPillStyle` / `SearchBoxStyle` | TextBox | glass well (`GlassWellBrush`, hairline), leading search glyph, `Ctrl+K` hint inside the shell topbar; focus = `GlassStrongBrush` + accent border. |
| `StatCard` | Border | translucent pastel tile, big number, caption, glass arrow capsule bottom-right. |
| `InputBoxStyle` / `InputTextBoxStyle` | PasswordBox/TextBox | glass well (`SurfaceAltBrush` + specular overlay), 14 radius; focus border switches to `AccentBrush` — focus is always visible, never removed. Selection/caret are blue. |
| `CheckBoxStyle` | CheckBox | 20 px blue-filled rounded box with a white tick, glass rim; unchecked = white well + hairline. |
| `ToolTip` / `PopupSurfaceStyle` | Popup surface | near-opaque glass, 18 radius, rim, shadow. |
| `ScrollBar` (implicit) | ScrollBar | 10 px track, translucent capsule thumb (slate; blue while dragging). Unthemed platform scrollbars are a defect. |

Hover lift: cards swap `GlassShadowEffect` → `GlassShadowHoverEffect` and
clarify to `GlassStrongBrush`; the rim brightens. Press uses the §4 spring; no
entrance or looping motion exists anywhere.

---

## 6. Layout

**Shell** (`ShellWindow.xaml`) — one aurora field with three floating zones,
all inset by a 12 px gutter:

1. **Rail, 248 px fixed, radius 26** — logo block (monogram + `NISKALA` +
   "Private Vault" caption), `Vault Terbuka` pill, 8 nav items, footer (real
   build version + "Your Private Vault, Your Control."). Its own shadow; the
   aurora shows to its left, top, bottom and right.
2. **Topbar, radius 20** — search pill (`Ctrl+K` → Gallery filter), theme
   toggle (info only, light-only), bell with dot, avatar menu.
3. **Content area** — one view at a time; `ContentArea.Content` holds the view,
   with the page gutter inside.

Navigation is **centralized**: views raise `NavigateRequested`, the shell
answers in `ShellWindow.Navigate(string key)` and calls `SetActiveNav`. Never
set a nav `RadioButton.IsChecked` from a view, and never construct a view
outside `Navigate`.

**Dashboard** (`DashboardView.xaml`) — banner + `Vault Aman` card stay
side-by-side at every width; four stat cards below (4-up wide, 2×2 compact);
activity list beside a 2×2 quick-action grid. Below 920 DIP the banner
illustration is hidden and the banner/card padding tightens instead of stacking,
so no empty hole opens beside the banner. Reading order is status → stats →
activity → next action.

**Inner pages** share one skeleton: `Margin="24,20"`, row 0 = title + one-line
purpose, row 1 = content, row 2 = status/empty line. Gallery, Trash, Backup,
Security, Settings, Import all follow it. Forms (Backup, Change Password) cap
their card at ~620–780 px and top-align it: a glass card never stretches to the
window bottom just to fill a `*` row. Settings keeps a 240 px category rail and
a 780 px pane.

---

## 7. States — every control ships all of them

- **Empty:** a real sentence in the page's own language ("Tong sampah kosong —
  objek yang dihapus akan muncul di sini."), not a blank panel and not a spinner.
  Empty states pair a tinted icon tile with a 15 px headline and one caption;
  the redundant "0 item dimuat." line is hidden while the empty state is shown.
- **Loading:** `IsLoading` on the view model; show the well, not a full-screen
  overlay.
- **Error:** `StatusMessage` / `ErrorTextStyle` in `DangerBrush`, wrapped, with
  the failing name. Never a bare "Error".
- **Disabled:** only on a control whose action is genuinely unavailable *right
  now* (e.g. a submit with an empty required field), and it must explain itself
  in adjacent copy. **No permanently disabled navigation or feature button has
  shipped** — if a feature is not implemented, do not render its control.
- **Focus:** visible blue border/rim on every input, button and nav row; never
  suppressed. Mouse selection also shows it because the checked capsule under
  the rim is the primary state.

---

## 8. Accessibility floor

- Text contrast ≥ **4.5:1** (body and captions), verified for every token pair
  above. Icons/graphics ≥ 3:1.
- All controls are reachable and operable; no emoji-as-icon; no text rendered
  as a picture.
- Keyboard: `Ctrl+K` search, `Ctrl+L` lock, `Ctrl+Shift+L` panic lock — listed
  in the shell footer and in Settings › Pintasan.
- Motion is decorative only; nothing depends on it to be understood.

---

## 9. Assets & provenance

**This world ships no raster assets.** There are no photographs, textures, or
exported images: the aurora field is three blurred XAML ellipses in
`ShellWindow.xaml`, the banner field is the tinted-glass `BannerGradientBrush`,
the monogram and all pictograms are authored `Geometry` in `Icons.cs`, and
shadows are WPF effects. Any future raster added here must be listed in this
file with its source and licence before it ships.

Locale: all user-facing strings are Bahasa Indonesia, except the fixed brand
words (`NISKALA`, `Private Vault`, the nav labels `Dashboard` and `Trash`).

---

## 10. Don't

- Don't hardcode a color, radius, or font size in a view — add a token.
- Don't reintroduce green (`#047857`, `#059669`, `#10B981`, `#2ECC9B`) or a
  second accent hue; `#007AFF` is also refused on text-bearing surfaces
  (4.02:1).
- Don't lower a glass alpha (or saturate an aurora blob) without re-measuring
  the §1 contrast band — the alpha IS the accessibility token.
- Don't use a capsule radius above half the control height (999 renders an
  ellipse in WPF); radius = height/2.
- Don't copy web glass (WebGL/`backdrop-filter`) into this WPF app — emulate
  the material with tokens: translucent gradient, specular rim, hairline.
- Don't use emoji or glyph characters as icons.
- Don't add a kicker/eyebrow line above a heading.
- Don't render a nav item or feature button that does nothing.
- Don't add a fifth type size, a hard-offset shadow, or a second accent hue.
- Don't put a card inside a card unless the inner one is a real well (input,
  stat, badge).
