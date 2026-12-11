---
name: NISKALA
description: Calm consumer vault — Apple-style Liquid Glass material over a pale aurora, one committed emerald, native WPF.
colors:
  emerald: "#047857"
  emerald-deep: "#065F46"
  emerald-tint: "#E6F8F1"
  slate: "#1F2A37"
  muted: "#5D6B7C"
  danger: "#DC2626"
  aurora-mint: "#EFF6F1"
  aurora-mist: "#F7F8FA"
  aurora-blue: "#F1F4FA"
  glass-card: "#94FFFFFF"
  glass-strong: "#E6FFFFFF"
  glass-edge: "#A6FFFFFF"
  glass-hairline: "#B37E97AE"
  tile-blue: "#CCDBEAFE"
  tile-purple: "#CCEDE9FE"
  tile-amber: "#CCFEF3C7"
  tile-mint: "#CCD1FAE5"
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
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
  xxl: "24px"
  page-gutter: "24px,20px"
components:
  button-primary:
    backgroundColor: "{colors.emerald-deep}"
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

World: **calm consumer vault in Liquid Glass** — light, pale-aurora ground,
translucent glass surfaces with specular rims, one committed emerald (the only
tinted glass), pastel tile roles, real state instead of dead placeholders. Not a
grey admin panel, not a dark "premium" console, not clear glass so transparent
that text drowns in the backdrop. The material emulates Apple's Liquid Glass
natively in WPF XAML (the referenced React/WebGL library is a web artifact and
is never copied into this desktop app).

---

## 1. Color

All colors are declared once in `src/Niskala.Desktop/Themes/Theme.xaml` as
`Color` keys, exposed as `SolidColorBrush` keys of the same name + `Brush`.
Never hardcode a hex value in a view.

### Ground & text

| Role | Token | Value | Use |
|---|---|---|---|
| App ground | `BackgroundBrush` | `#FAFBFC` | legacy solid ground (kept for small functional fills) |
| Aurora ground | `AuroraBrush` | `#EFF6F1 → #F7F8FA → #F1F4FA` diagonal | window background (`WindowBaseStyle`) — the pale field glass floats over |
| Surface | `SurfaceBrush` | `#FFFFFF` | small opaque functional fills only (chips, rings) — never a card |
| Well | `SurfaceAltBrush` | `#B3F3F5F8` (70% slate-white) | input wells, inset areas, tile fills |

### Liquid Glass material

Glass is a **layered alpha gradient + specular rim + hairline**, never opacity
alone. Alphas are solved for the contrast band: every text pair below was
measured over the worst backdrop (strongest aurora blob under the lowest-alpha
layer) and stays ≥ 4.5:1.

| Token | Value | Use |
|---|---|---|
| `GlassBrush` | `#D9FFFFFF → #94FFFFFF (58%) → #BFF0F7EF` | cards (`SurfaceCardStyle`, `CardButtonStyle`) — bright top, translucent middle the aurora bends through, mint-white caustic foot |
| `GlassStrongBrush` | `#E6FFFFFF → #D2FFFFFF` (90%→82%) | rail, topbar, popups, small glass discs — chrome that carries text stays near-opaque |
| `GlassWellBrush` | `#9EFFFFFF` (62%) | search well |
| `GlassSpecularBrush` | white 85%→35%→0→20%→35% top-to-bottom | specular overlay inside button/input templates (top rim + lower caustic) |
| `GlassSpecularTintedBrush` | white 28%→8%→0→18% | specular over the emerald tint (kept weak so the label band stays dark) |
| `GlassEdgeBrush` | `#A6FFFFFF` (65% white) | rim on colored glass (primary button, logo, floating tiles) |
| `GlassHairlineBrush` | `#B37E97AE` (70% slate-blue) | outer definition hairline where white rim would vanish on the pale aurora: cards, rail/topbar edges, search, icon buttons, arrow discs |
| `GlassEmeraldTintBrush` | `#D9E6F8F1 → #BFE6F8F1` | emerald-tinted lens: active nav capsule (`EmeraldDeepBrush` on it ≈ 6.9:1) |
| `GlassPrimaryBrush` | `#F2075F46 → #EB047857` (95%→92%) | tinted-glass primary core; alpha never below 0.92 — white label measures **4.96:1** at 0.94 over the worst blob |
| `BannerGradientBrush` | `#D9E1F7EE → #BFEFFAF5 → #D9F7FCFA` | welcome banner as tinted lens (85% mint glass) |

Measured worst cases (glass over strongest blob): Muted on `GlassBrush` 5.05:1,
Slate 13.5:1, `EmeraldDeep` 7.1:1, Danger 4.6:1. Lowering any glass alpha
without re-measuring against this table is a breaking change.
| Primary text | `SlateBrush` | `#1F2A37` | headings, body, numbers |
| Secondary text | `MutedBrush` | `#5D6B7C` | captions, hints, status, footer |
| Border | `BorderBrush` | `#E6EBF1` | card and input hairlines (1 px) |
| Danger | `DangerBrush` | `#DC2626` | errors, destructive actions (4.5:1 on white) |

### Emerald (the one committed color)

| Token | Value | Use |
|---|---|---|
| `EmeraldBrush` | `#047857` | accent text, active nav, focus border, links — white on it is **5.5:1** |
| `EmeraldDeepBrush` | `#065F46` | gradient start, pressed states |
| `EmeraldTintBrush` | `#E6F8F1` | active nav fill, selected pill |
| `EmeraldSoftBrush` | `#CFF0E3` | banner wash, badge fill |
| `EmeraldGradientBrush` | `#065F46 → #047857`, 0,0 → 1,1 | primary buttons, status dot ring |
| `BannerGradientBrush` | `#E1F7EE → #EFFAF5 → #F7FCFA` | welcome banner field (light, not the primary button) |
| `TextOnAccentBrush` | `#FFFFFF` | text/icon on emerald only |

> **Why the emerald is dark.** The mockup's `#10B981`/`#2ECC9B` fail the craft
> floor: white on `#10B981` is 2.5:1. The hue and the gradient signature are
> kept; only the lightness moves. Do not lighten `EmeraldBrush` without
> re-measuring white-on-it.

### State dots & warnings

`DotGreenBrush #16A34A` (healthy), `AmberWarnBrush #B45309` (warning text),
`SilverBrush #6B7688` (inactive glyph). These are non-text or large-glyph only.

### Pastel tile roles

Icon tiles are **translucent tinted glass + darker icon of the same hue**
(tint at 80% alpha, `#CC…`, so the card glass shows through). The pair is
a unit — never swap the icon color onto a different tint.

| Tint (background) | Icon |
|---|---|
| `TileBlueBrush #CCDBEAFE` | `TileBlueIconBrush #2563EB` |
| `TilePurpleBrush #CCEDE9FE` | `TilePurpleIconBrush #7C3AED` |
| `TileAmberBrush #CCFEF3C7` | `TileAmberIconBrush #B45309` |
| `TileMintBrush #CCD1FAE5` | `TileMintIconBrush #059669` |

Rule: a role keeps its hue forever (Video = blue, Foto = mint, Dokumen = amber,
Kategori = purple). Reassigning a hue to a new role is a breaking change.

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
| `MonospaceTextStyle` | 17 / Regular | Emerald | recovery key, fingerprint, hash |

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

- **Radius:** 14 (inputs), 12 (small tiles), 20 (cards, banner, capsule
  controls, active nav), 18 (quick actions, icon capsules). Round corners, no
  sharp cards. **Capsule rule:** a pill's radius equals half its height (≈20 px
  at the standard 40 px control height) — never 999: WPF clamps an oversized
  radius to half the width and renders an ellipse/leaf, not a capsule
  (verified in the Unlock window capture, 2026-12-11).
- **Border:** 1 px hairline. On glass the outer line is `GlassHairlineBrush`;
  the white `GlassEdgeBrush` rim goes on colored glass only. Cards are
  hairlined + shadowed; do not stack a heavy border on a heavy shadow.
- **Shadow:** `GlassShadowEffect` (8/32, 10% slate-blue), `GlassShadowHoverEffect`
  (12/40, 14%) for floating glass; `CardShadowEffect`/`TileShadowEffect` remain
  for legacy small tiles. Every shadow has an offset and a soft blur — no
  hard-offset neobrutalist shadows, no glow.
- **Aurora field:** the shell paints three blurred pastel ellipses (mint, blue,
  purple; `BlurEffect` radius 70) behind the rail/topbar/cards in
  `ShellWindow.xaml` — vector shapes, not raster assets. They are the backdrop
  the glass alphas were measured against; do not saturate them without
  re-measuring §1.
- **Press spring (signature motion):** pressable glass swells under the pointer
  — template `Bd` scales to 0.92–0.98 on press (180 ms `BackEase` EaseOut) and
  springs back to 1 on release (320 ms, amplitude 0.7). RenderTransform only:
  layout never moves, nothing depends on the motion to be understood, and
  there is no entrance/bounce animation anywhere else.
- **Spacing scale:** 4 · 8 · 12 · 16 · 20 · 24 · 32. Page gutter is
  `Margin="24,20"`; card padding is 16–20; between a heading and its body is 6–8.

---

## 5. Components

Defined in `Theme.xaml`; consume by key, never restyle per view.

| Key | Kind | Notes |
|---|---|---|
| `NavItemStyle` | RadioButton (rail) | 8 nav items, `GroupName="MainNav"`. Rest = transparent; Hover = `GlassBrush`; Checked = emerald-tinted glass capsule (`GlassEmeraldTintBrush` + specular + hairline), emerald icon + label. **Never ship a disabled nav item.** |
| `IconButtonStyle` | Button | 36 square clear-glass capsule (`GlassBrush` + specular + hairline), hover = `GlassStrongBrush`. Bell, theme, close, expand. |
| `CardButtonStyle` | Button | frosted glass card (`GlassBrush` + specular overlay), 20 radius, `GlassShadowEffect` — stat cards, Vault Aman. |
| `GhostButtonStyle` | Button | clear glass capsule, white specular rim — secondary action (Muat Ulang, Batal). |
| `PillButtonStyle` / `PrimaryButtonStyle` | Button | tinted-glass capsule (`GlassPrimaryBrush` core + tinted specular), white label ≥4.5:1 — primary action (Buka, Simpan, Impor). Hover clarifies to the opaque `EmeraldGradientBrush`. |
| `SurfaceCardStyle` | Border | static glass card (`GlassBrush` gradient, 20 radius, hairline, `GlassShadowEffect`). The page's default container. |
| `PillBadgeStyle` | Border | glass capsule (16 radius = half height), hairline — status ("Vault Terbuka"), counts. |
| `QuickActionStyle` | Button | 18 radius translucent pastel tint + specular overlay + white glass rim; 2×2 grid on the dashboard. |
| `SearchPillStyle` / `SearchBoxStyle` | TextBox | glass well (`GlassWellBrush`, hairline), leading search glyph, `Ctrl+K` hint inside the shell topbar; focus = `GlassStrongBrush` + emerald border. |
| `StatCard` | Border | translucent pastel tile, big number, caption, glass arrow capsule bottom-right. |
| `InputBoxStyle` / `InputTextBoxStyle` | PasswordBox/TextBox | glass well (`SurfaceAltBrush` 70% + specular overlay), 14 radius; focus border switches to `EmeraldBrush` — focus is always visible, never removed. Selection/caret are emerald. |
| `ScrollBar` (implicit) | ScrollBar | 10 px track, translucent capsule thumb (slate; emerald while dragging). Unthemed platform scrollbars are a defect. |

Hover lift: cards swap `GlassShadowEffect` → `GlassShadowHoverEffect` and
clarify to `GlassStrongBrush`. Press uses the §4 spring; no entrance or
looping motion exists anywhere.

---

## 6. Layout

**Shell** (`ShellWindow.xaml`) — three zones:

1. **Rail, 240 px fixed** — logo block (monogram + `NISKALA` + "Private Vault"
   caption), `Vault Terbuka` pill, 8 nav items, footer (real build version +
   "Your Private Vault, Your Control.").
2. **Topbar, ~64 px** — search pill (`Ctrl+K` → Gallery filter), theme toggle
   (info only, light-only), bell with dot, avatar menu.
3. **Content area** — one view at a time; `ContentArea.Content` holds the view.

Navigation is **centralized**: views raise `NavigateRequested`, the shell
answers in `ShellWindow.Navigate(string key)` and calls `SetActiveNav`. Never
set a nav `RadioButton.IsChecked` from a view, and never construct a view
outside `Navigate`.

**Dashboard** (`DashboardView.xaml`) — banner + `Vault Aman` card on row 1,
four stat cards on row 2, activity list beside a 2×2 quick-action grid on
row 3. Reading order is status → stats → activity → next action.

**Inner pages** share one skeleton: `Margin="24,20"`, row 0 = title + one-line
purpose, row 1 = content, row 2 = status/empty line. Gallery, Trash, Backup,
Security, Settings, Import all follow it.

---

## 7. States — every control ships all of them

- **Empty:** a real sentence in the page's own language ("Tong sampah kosong —
  objek yang dihapus akan muncul di sini."), not a blank panel and not a spinner.
- **Loading:** `IsLoading` on the view model; show the well, not a full-screen
  overlay.
- **Error:** `StatusMessage` / `ErrorTextStyle` in `DangerBrush`, wrapped, with
  the failing name. Never a bare "Error".
- **Disabled:** only on a control whose action is genuinely unavailable *right
  now* (e.g. a submit with an empty required field), and it must explain itself
  in adjacent copy. **No permanently disabled navigation or feature button has
  shipped** — if a feature is not implemented, do not render its control.
- **Focus:** visible emerald border on every input and button; never suppressed.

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
words (`NISKALA`, `Private Vault`, nav labels `Dashboard/Gallery/Backup/...`).

---

## 10. Don't

- Don't hardcode a color, radius, or font size in a view — add a token.
- Don't reintroduce `#10B981`/`#2ECC9B` as an accent on text-bearing surfaces.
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
