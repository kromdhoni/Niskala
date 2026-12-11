# NISKALA — DESIGN.md

Design system for the NISKALA desktop shell (WPF, .NET 10). Source of truth for
every UI file under `src/Niskala.Desktop`. Direction contract:
`.impeccable/surfaces/src-niskala-desktop-views-shellwindow-xaml.md`.
Product record: `PRODUCT.md`.

World: **calm consumer vault** — light, white-ground, one committed emerald,
pastel tile roles, real state instead of dead placeholders. Not a grey admin
panel, not a dark "premium" console.

---

## 1. Color

All colors are declared once in `src/Niskala.Desktop/Themes/Theme.xaml` as
`Color` keys, exposed as `SolidColorBrush` keys of the same name + `Brush`.
Never hardcode a hex value in a view.

### Ground & text

| Role | Token | Value | Use |
|---|---|---|---|
| App ground | `BackgroundBrush` | `#FAFBFC` | window / shell background |
| Surface | `SurfaceBrush` | `#FFFFFF` | cards, rail, topbar, panels |
| Well | `SurfaceAltBrush` | `#F3F5F8` | input wells, inset areas, tile fills |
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

Icon tiles are **tinted background + darker icon of the same hue**. The pair is
a unit — never swap the icon color onto a different tint.

| Tint (background) | Icon |
|---|---|
| `TileBlueBrush #DBEAFE` | `TileBlueIconBrush #2563EB` |
| `TilePurpleBrush #EDE9FE` | `TilePurpleIconBrush #7C3AED` |
| `TileAmberBrush #FEF3C7` | `TileAmberIconBrush #B45309` |
| `TileMintBrush #D1FAE5` | `TileMintIconBrush #059669` |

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

- **Radius:** 8 (inputs, buttons, pills), 10–12 (nav item, stat card),
  14–16 (cards, banner, quick action). Round corners, no sharp cards.
- **Border:** 1 px `BorderBrush`. Cards are bordered + shadowed; do not stack a
  heavy border on a heavy shadow.
- **Shadow:** `CardShadowEffect` (2/16, 6%), `CardShadowHoverEffect` (5/24,
  10%), `TileShadowEffect` (3/12, 16%). Every shadow has an offset and a soft
  blur — no hard-offset neobrutalist shadows, no glow.
- **Spacing scale:** 4 · 8 · 12 · 16 · 20 · 24 · 32. Page gutter is
  `Margin="24,20"`; card padding is 16–20; between a heading and its body is 6–8.

---

## 5. Components

Defined in `Theme.xaml`; consume by key, never restyle per view.

| Key | Kind | Notes |
|---|---|---|
| `NavItemStyle` | RadioButton (rail) | 8 nav items, `GroupName="MainNav"`. Rest = transparent + `MutedBrush`; Hover = `SurfaceAltBrush`; Checked = `EmeraldTintBrush` fill, emerald icon + label, 3 px emerald bar. **Never ship a disabled nav item.** |
| `IconButtonStyle` | Button | 32–36 square, transparent, hover `SurfaceAltBrush`. Bell, theme, close, expand. |
| `CardButtonStyle` | Button | 36 high, `SurfaceAltBrush` fill, `BorderBrush` hairline — the default in-card action. |
| `GhostButtonStyle` | Button | transparent, hairline border — secondary action (Muat Ulang, Batal). |
| `PillButtonStyle` | Button | 8 radius, emerald fill, white label — primary action (Buka, Simpan, Impor). |
| `SurfaceCard` | Border | white, 14 radius, hairline, `CardShadowEffect`. The page's default container. |
| `PillBadge` | Border | 999-ish radius (12/14), tinted fill — status ("Vault Terbuka"), counts. Variants: `PillBadge`, `PillBadgeMint`, `PillBadgeDanger`. |
| `QuickAction` | Border | 12 radius, pastel tile + 40 px icon square + title + caption + chevron. 2×2 grid on the dashboard. |
| `SearchPill` / `SearchBox` | TextBox | pill or 8-radius well, leading search glyph, `Ctrl+K` hint inside the shell topbar. |
| `StatCard` | Border | pastel tile, big number, caption, arrow affordance bottom-right. |
| `InputBoxStyle` / `InputBoxPasswordStyle` | PasswordBox/TextBox | `SurfaceAltBrush` well; focus border switches to `EmeraldBrush` — focus is always visible, never removed. |

Hover lift: cards swap `CardShadowEffect` → `CardShadowHoverEffect`. Keep the
transition ≤ 150 ms; no bouncy or looping motion.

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
exported images: the banner field is `BannerGradientBrush`, the monogram and all
pictograms are authored `Geometry` in `Icons.cs`, and shadows are WPF effects.
Any future raster added here must be listed in this file with its source and
licence before it ships.

Locale: all user-facing strings are Bahasa Indonesia, except the fixed brand
words (`NISKALA`, `Private Vault`, nav labels `Dashboard/Gallery/Backup/...`).

---

## 10. Don't

- Don't hardcode a color, radius, or font size in a view — add a token.
- Don't reintroduce `#10B981`/`#2ECC9B` as an accent on text-bearing surfaces.
- Don't use emoji or glyph characters as icons.
- Don't add a kicker/eyebrow line above a heading.
- Don't render a nav item or feature button that does nothing.
- Don't add a fifth type size, a hard-offset shadow, or a second accent hue.
- Don't put a card inside a card unless the inner one is a real well (input,
  stat, badge).
