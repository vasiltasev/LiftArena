# LiftArena: Design System

How LiftArena looks, and how one set of components is styled for every gym (white-label). Built for
[#45](https://github.com/vasiltasev/LiftArena/issues/45); screens come from [`screens.md`](screens.md), mockups follow in
[#46](https://github.com/vasiltasev/LiftArena/issues/46).

**Figma:** [LiftArena Design System](https://www.figma.com/design/Dv23JhdXdyCV1h4hy0nCWB) · pages *Foundations*,
*Components*, *Mockups*.

- [Principles](#principles)
- [Token architecture](#token-architecture)
- [Color](#color)
- [Gym brand slots](#gym-brand-slots)
- [Typography](#typography)
- [Spacing, radius, shadow](#spacing-radius-shadow)
- [Icons](#icons)
- [Components](#components)
- [Mapping to code](#mapping-to-code)
- [Figma setup and the free-plan workaround](#figma-setup-and-the-free-plan-workaround)
- [Mockups](#mockups)
- [Decisions](#decisions)

---

## Principles

1. **No hard-coded colors in components.** Components use only semantic and brand tokens. A new gym or dark mode is a
   different set of values, never different component code.
2. **The brand color never carries meaning.** Red, green, amber and blue mean danger, success, warning and info in every
   gym. A gym's brand can be red, so nothing that signals a state (errors, destructive actions, focus) uses the brand
   color.
3. **Readable on any brand.** Gyms choose a few colors; LiftArena computes the rest so text always has enough contrast
   (WCAG AA).
4. **Never color alone.** States are shown with an icon and text too (error icon + message, active tab label, check-in
   result headline).
5. **Macedonian first-class.** Every font supports Cyrillic; layouts leave room for longer Macedonian labels.
6. **Light and dark from day one.**

## Token architecture

Three layers. Components may use only layers 2 and 3.

```mermaid
flowchart LR
    P["1 · Primitives<br/>neutral/50…950, red/600, …<br/>(raw palette, hidden)"]
    S["2 · Semantic (Light | Dark)<br/>bg/surface, text/muted,<br/>status/danger/solid, …"]
    B["3 · Brand (per gym)<br/>brand/primary, brand/on-primary,<br/>brand/font-heading, …"]
    C["Components<br/>Button, Card, Tab bar, …"]
    P -->|aliased by| S
    S --> C
    B --> C
```

- **Primitives** are the raw palette. Only semantic tokens point to them.
- **Semantic tokens** are named by purpose. Light and Dark use the **same names** with different primitive values, so
  dark mode is just a different mapping.
- **Brand tokens** are the gym's values (stored in `GymBranding`, see the ERD) plus values computed from them.

Naming: slash-separated in Figma (`bg/surface`), kebab-case CSS variables in code (`--color-bg-surface`). Every Figma
variable has its CSS variable set as code syntax, so designs and code use identical names.

## Color

### Primitives

| Family | Steps | Used for |
|---|---|---|
| `neutral` | 0 (white), 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950 | Backgrounds, text, borders (zinc-like, slightly cool) |
| `green` | 50, 100, 300, 400, 600, 700, 900, 950 | Success |
| `amber` | 50, 100, 300, 400, 500, 700, 900, 950 | Warning |
| `red` | 50, 100, 300, 400, 600, 700, 900, 950 | Danger |
| `blue` | 50, 100, 300, 400, 600, 700, 900, 950 | Info |

### Semantic tokens

| Token | Light | Dark | Use |
|---|---|---|---|
| `bg/canvas` | neutral/50 | neutral/950 | Screen background |
| `bg/surface` | neutral/0 | neutral/900 | Cards, inputs, sheets, tab bar |
| `bg/surface-raised` | neutral/0 | neutral/800 | Dialogs, menus above surfaces |
| `bg/muted` | neutral/100 | neutral/800 | Pressed states, disabled fills, skeletons |
| `bg/inverse` | neutral/900 | neutral/50 | Toasts, tooltips |
| `text/primary` | neutral/900 | neutral/50 | Main text |
| `text/secondary` | neutral/600 | neutral/300 | Supporting text |
| `text/muted` | neutral/500 | neutral/400 | Hints, timestamps, inactive tabs |
| `text/disabled` | neutral/400 | neutral/600 | Disabled controls |
| `text/inverse` | neutral/0 | neutral/950 | Text on `bg/inverse` |
| `border/default` | neutral/200 | neutral/800 | Card and divider borders |
| `border/strong` | neutral/300 | neutral/700 | Input and secondary button borders |
| `border/focus` | neutral/900 | neutral/50 | Focus ring (deliberately not the brand color) |
| `status/{tone}/subtle` | {tone}/100 | {tone}/950 | Badge and banner backgrounds |
| `status/{tone}/text` | {tone}/700 | {tone}/300 | Status text and icons on subtle or surface backgrounds |
| `status/{tone}/solid` | success: green/700 · warning: amber/400 · danger: red/600 · info: blue/600 (same in both) | | Strong fills (check-in result icon) |
| `status/{tone}/on-solid` | white (warning: neutral/950) | | Text and icons on solid fills |

`{tone}` = `success` (green), `warning` (amber), `danger` (red), `info` (blue). Green uses 700 for `solid` because
white text on green 600 is only about 3.3:1.

## Gym brand slots

What a gym sets in onboarding / Settings → Branding (`GymBranding` table), and what LiftArena computes:

| Slot | Set by | Rules |
|---|---|---|
| `brand/primary` | Gym (color picker) | Main actions (Primary button, Check-in tab button, active tab, links) |
| `brand/secondary` | Gym | Avatars without a photo, secondary highlights, "Premium"-style chips |
| `brand/accent` | Gym | Small highlights only ("NEW" chip) |
| `brand/on-primary`, `on-secondary`, `on-accent` | **Computed** | White or near-black (`neutral/950`), whichever has the higher contrast; must reach 4.5:1 |
| `brand/primary-hover` | **Computed** | Primary darkened about 8 % in OKLCH lightness (lightened in dark mode) |
| `brand/primary` in dark mode | **Computed** | If primary has under 3:1 against `bg/surface` (dark), raise its OKLCH lightness until it reaches 3:1 |
| `brand/font-heading` | Gym (preset list) | Used for `display` and `heading/*` only; body text is always Inter |
| Logo | Gym (upload) | SVG or PNG, at least 512 px, transparent background recommended; shown at 32 px (app header), 64 px (gym picker, kiosk idle), 120 px (public page); the gym name in `heading/3` is the fallback when there is no logo |

**Contrast check when saving branding:** the Branding page shows a live preview (button, tab bar, badge) in light and
dark mode. If `on-primary` can't reach 4.5:1 with either white or near-black (only a narrow band of mid-luminance colors, e.g. grey `#777777`; a mid green like `#4C9A2A` still works with near-black text), the gym
sees a warning and a suggested darker or lighter shade. Saving is still allowed, because the computed dark-mode value
and the "never color alone" rule keep the app usable.

**Heading font presets** (all with Cyrillic, from Google Fonts): Inter (default), Manrope, Montserrat, Roboto, Rubik,
Nunito Sans, IBM Plex Sans, Open Sans.

**Example gyms used in Figma and mockups:**

| | Iron Peak | Zen Flow |
|---|---|---|
| primary / hover | `#B91C1C` / `#991B1B` | `#0F766E` / `#115E59` |
| secondary | `#1F2937` | `#334155` |
| accent | `#F59E0B` | `#F472B6` |
| heading font | Montserrat | Manrope |

Iron Peak is red on purpose: it tests the "brand never carries meaning" rule against the danger color.

## Typography

Inter for everything, except headings, which use the gym's `brand/font-heading`.

| Style | Weight | Size / line height | Letter spacing | Use |
|---|---|---|---|---|
| `display` | Bold | 32 / 40 | −2 % | Big numbers, check-in result, occupancy |
| `heading/1` | Bold | 24 / 32 | −1 % | Screen titles |
| `heading/2` | Semi Bold | 20 / 28 | −0.5 % | Section titles |
| `heading/3` | Semi Bold | 17 / 24 | 0 | Card and list item titles |
| `body/large` | Regular | 17 / 26 | 0 | Lead text |
| `body/default` | Regular | 15 / 22 | 0 | Default text |
| `body/strong` | Semi Bold | 15 / 22 | 0 | Emphasis |
| `label` | Medium | 14 / 20 | 0 | Buttons, inputs, tabs, form labels |
| `caption` | Regular | 13 / 18 | 0 | Helper text, timestamps, badges, tab labels |
| `overline` | Semi Bold | 12 / 16 | +6 %, uppercase | Small section labels |

Sizes are in px (= `pt` in React Native). The web uses the same values in `rem` (15 px = 0.9375 rem) and respects the
browser's font size; mobile respects the system font scale (Dynamic Type / font size), so layouts must not depend on
fixed text heights.

## Spacing, radius, shadow

**Spacing** (4 px grid, same steps as Tailwind):

| Token | `space/0` | `0-5` | `1` | `2` | `3` | `4` | `5` | `6` | `8` | `10` | `12` | `16` |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| px | 0 | 2 | 4 | 8 | 12 | 16 | 20 | 24 | 32 | 40 | 48 | 64 |

Screen side padding on mobile is `space/4` (16 px); cards use `space/4` inside and `space/3` between items.

**Radius:** `none` 0 · `sm` 6 · `md` 10 (buttons, inputs) · `lg` 14 (cards, list rows) · `xl` 20 · `2xl` 24 (sheets,
check-in result) · `full` (badges, avatars, the Check-in tab button).

**Shadow:** `shadow/sm` (cards at rest) · `shadow/md` (raised cards, menus) · `shadow/lg` (sheets, dialogs, toasts).
In dark mode, shadows are barely visible, so raised elements also use the lighter `bg/surface-raised`.

## Icons

[Lucide](https://lucide.dev) (ISC license): `lucide-react` on web, `lucide-react-native` on mobile. 24 px, 2 px stroke,
colored with a `text/*`, `status/*/text` or `brand/*` token. Small icons inside badges and helper text are 16 px.
Icons that are the only content of a button need an accessible label.

## Components

✅ = component exists in Figma (page *Components*). The others are specified here and get Figma components with the
mockups (#46) if needed.

| Component | Variants / states | Tokens and rules |
|---|---|---|
| **Button** ✅ | Variant: Primary, Secondary, Ghost, Destructive · State: Default, Pressed, Disabled, Loading · Size (code): sm 36, md 44, lg 52 px | Primary = `brand/primary` + `brand/on-primary`, pressed `brand/primary-hover`. Secondary = `bg/surface` + `border/strong`. Ghost = no fill, `brand/primary` text. **Destructive = outlined**: `status/danger/text` border and text, pressed `status/danger/subtle` (a filled red button would look like a red brand's Primary). Disabled = `bg/muted` + `text/disabled`. Loading = spinner + label, not clickable. Minimum touch target 44 × 44. |
| **Input** ✅ | Default, Focused, Error, Disabled | Label (`label`), field (`bg/surface`, `border/strong`, radius `md`), helper text (`caption`). Focus = 2 px `border/focus`. Error = 2 px `status/danger/text` border + alert icon + message translated from the API error code. |
| **Select** | Same states as Input | Input look with a chevron. Mobile opens a bottom sheet with options; web uses a popover list (shadcn/ui Select). Selected option shows a check icon. |
| **Badge** ✅ | Tone: Success, Warning, Danger, Info, Neutral, Brand | `status/{tone}/subtle` + `status/{tone}/text`, radius `full`, `caption`. Neutral = `bg/muted` + `text/secondary`. Brand only for gym highlights, never for states. |
| **Card** ✅ (class session) | Default, pressed (when tappable) | `bg/surface`, `border/default`, radius `lg`, `shadow/sm`, padding `space/4`. Class card: title, status badge, time + location, trainer, spots left (updates live), one action. |
| **List row** ✅ (member) | With trailing badge / chevron / switch | Avatar 40, name (`body/strong`) and subtitle (`caption`, one line, ends with "…"), trailing element. Pressed = `bg/muted`. |
| **Avatar** | Photo, initials | Circle; initials on `brand/secondary` / `brand/on-secondary` when there is no photo. Sizes 32, 40, 64, 120 (check-in result). |
| **Tab bar (mobile)** ✅ | Active: Home, Schedule, Workouts, Profile | Member tabs per `screens.md`; Check-in is a 56 px `brand/primary` circle in the centre. Active = `brand/primary` icon + label, inactive = `text/muted`. Labels always visible (and must fit Macedonian: Почетна, Распоред, Пријава, Тренинзи, Профил). Trainer tabs use the same component. |
| **Segmented control / tabs** | Selected, unselected | For Schedule's Classes / Appointments / Facilities and web page tabs. Track `bg/muted`, selected segment `bg/surface` + `shadow/sm` + `text/primary`; unselected `text/secondary`. |
| **Dialog** | Default, destructive confirmation | `bg/surface-raised`, radius `2xl`, `shadow/lg`, scrim neutral/950 at 50 %. Title (`heading/2`), body, actions right-aligned (web) or stacked full width (mobile). Destructive confirmations repeat the action in the button label ("Cancel booking", not "OK"). |
| **Bottom sheet (mobile)** | Peek, expanded | `bg/surface-raised`, top radius `2xl`, drag handle, `shadow/lg`. Used for select options, filters, booking details. |
| **Toast** | Success, Error, Info | `bg/inverse` + `text/inverse`, status icon in its `status/*` color, radius `md`, `shadow/lg`, disappears after 4 s (errors stay until dismissed). Never the only place an important result is shown. |
| **Empty state** | With / without action | Icon (48 px, `text/muted`), title (`heading/3`), one sentence (`body/default`, `text/secondary`), optional Primary button ("Browse classes"). One per main screen, as listed in `screens.md`. |
| **Skeleton** | — | `bg/muted` blocks in the shape of the content, gentle pulse (off when the OS asks for reduced motion). |
| **Banner** | Success, Warning, Danger, Info | Full-width `status/{tone}/subtle` + icon + text + optional action. Used for special states: waiver missing, payment overdue, gym suspended, offline. |
| **QR display (mobile)** | Active, offline, revoked | White card (always white, even in dark mode, so scanners read it) with the QR code at least 240 px, radius `xl`, member photo + name below, a 30-second countdown ring in `brand/primary`, screen brightness raised while shown. Offline still works (code generated on the phone); revoked shows a Danger banner. |
| **Check-in result** ✅ | Allowed, Denied | Full panel in `status/success/subtle` or `status/danger/subtle`, 80 px solid status icon, headline (`display`), member photo (120 px), name, plan or denial reason (translated from the denial code), detail line. Kiosk goes back to idle after 3 s. |
| **Schedule cell** | Available, few spots, full (waitlist), booked, cancelled, past | Time (`label`), class name (`body/strong`), trainer + space (`caption`), status badge: few spots = Warning "3 left", full = Neutral "Waitlist", booked = Success "Booked", cancelled = Danger "Cancelled" + strikethrough name, past = everything `text/muted`. Left edge 4 px in `ClassType.Color` (shown as decoration only, never meaning). |
| **Calendar day cell** | Default, today, selected, has events, disabled | 40 px; today = `border/focus` ring, selected = `brand/primary` fill + `brand/on-primary`, dot below for days with bookings. |

## Mapping to code

Tokens are defined once in `packages/shared` and turned into CSS variables for web and NativeWind for mobile.

```
packages/shared/src/theme/
  tokens.ts          primitives, semantic Light + Dark maps, spacing, radius, type scale
  brand.ts           computeBrand(branding) → { primary, primaryHover, onPrimary, …, darkPrimary }
                     (OKLCH lightness adjustments, WCAG contrast check)
  css.ts             toCssVariables(theme) → { "--color-bg-surface": "…", "--brand-primary": "…" }
```

**Web (Tailwind + shadcn/ui):**

- `apps/web/src/styles/theme.css` declares the semantic variables for `:root` (light) and `[data-theme="dark"]`.
- When a gym loads, its computed brand variables are set on `<html>` (`style.setProperty("--brand-primary", …)`), and
  the heading font is loaded from Google Fonts.
- Tailwind's theme points to the variables, so classes stay semantic:

  ```css
  @theme {
    --color-surface: var(--color-bg-surface);
    --color-fg: var(--color-text-primary);
    --color-fg-muted: var(--color-text-muted);
    --color-primary: var(--brand-primary);
    --color-on-primary: var(--brand-on-primary);
    --color-danger: var(--color-status-danger-text);
    --radius-md: 10px;
    --font-heading: var(--brand-font-heading), Inter, sans-serif;
  }
  ```

  ```tsx
  <button className="bg-primary text-on-primary rounded-md px-5 py-3">Book class</button>
  ```

- shadcn/ui's own variables (`--background`, `--primary`, …) are mapped to these tokens instead of its default palette.
- A lint rule forbids raw colors (`#…`, `bg-red-500`) in components.

**Mobile (NativeWind + Expo):**

- NativeWind supports CSS variables: `tailwind.config.js` uses the same `var(--…)` names, and the root view sets them
  with NativeWind's `vars()` from `computeBrand()` + the light or dark map (`useColorScheme()`), so components use the
  same class names as on web.
- The selected gym's branding is cached (with `GymBranding.Version`), so the app opens already themed and downloads new
  branding only when the version changes.
- Heading fonts are loaded with `expo-font` (Google Fonts packages) for the preset list: only the Bold weight of each preset is bundled (imported from its `700Bold` folder), and only the selected gym's font is loaded, when its theme applies (`apps/mobile/src/theme/headingFonts.ts`). Titles use it; body text stays Inter.

**Dark mode:** follows the system setting, with an override in Profile / Account (System, Light, Dark).

## Figma setup and the free-plan workaround

The Figma file is on the free (Starter) plan, which allows **one mode per variable collection** and three pages. Real
Light / Dark / brand modes aren't available, so:

| Collection | Contents |
|---|---|
| `Primitives` | Raw palette (hidden from pickers) |
| `Color / Light`, `Color / Dark` | Semantic tokens, identical names, aliased to primitives |
| `Brand / Iron Peak`, `Brand / Zen Flow` | Brand tokens, identical names |
| `Spacing`, `Radius` | Number tokens |

Components are bound to `Color / Light` + `Brand / Iron Peak`. Other themes are shown by copying a frame and re-binding
it with a script (same token name, other collection), as in the *Theming demo* on the Components page. If the file
moves to a plan with modes, the collections can be merged into one collection with Light / Dark modes (and one with
brand modes) without redrawing anything. In code, there is no such limit: themes are CSS variable sets.

Text styles (10) and effect styles (`shadow/sm|md|lg`) are Figma styles; variables carry CSS code syntax
(`var(--color-bg-surface)`), so the Figma inspect panel shows the code name.

## Mockups

Key screens for [#46](https://github.com/vasiltasev/LiftArena/issues/46), each in two gym brands, light and dark, English
and Macedonian.

- **Figma:** [Mockups page](https://www.figma.com/design/Dv23JhdXdyCV1h4hy0nCWB?node-id=8-2)
- **In the browser:** open [`mockups/mockups.html`](mockups/mockups.html) (no Figma needed). It is generated by
  [`mockups/gen.mjs`](mockups/gen.mjs): `node design/mockups/gen.mjs design/mockups/mockups.html`.

| Board | Screens |
|---|---|
| Mobile · Iron Peak · Light · English | Home (live occupancy, membership status with remaining usage, next booking) · QR check-in · Schedule + booking sheet · Offer purchase with trainer choice · Workout logging (sets logged by trainer and member) · Trainer "My members" (checked-in members first) |
| Mobile · Zen Flow · Dark · Macedonian | The same six screens |
| Web · Zen Flow · Light · English | Owner dashboard (setup checklist, KPIs, today's classes, alerts) · Front desk with an allowed scan and live feed · Onboarding wizard, branding step with contrast check and live light / dark preview |
| Web · Iron Peak · Dark · Macedonian | Owner dashboard · Front desk with a denied scan ("Record payment") · Onboarding wizard |
| Kiosk · both brands | Idle · Allowed · Denied |

**All other Phase 1 screens** ([#56](https://github.com/vasiltasev/LiftArena/issues/56)): open
[`mockups/mockups-p1.html`](mockups/mockups-p1.html), generated by [`mockups/p1.mjs`](mockups/p1.mjs)
(`node design/mockups/p1.mjs design/mockups/mockups-p1.html`); in Figma:
[Phase 1 screens](https://www.figma.com/design/Dv23JhdXdyCV1h4hy0nCWB?node-id=9-2).

| Board | Screens |
|---|---|
| Mobile · Sign up & join (Light EN, Dark MK) | Welcome + language · Log in · Register (step 2 of 3) · Confirm email · New password · Find a gym (QR poster + search) · Gym preview · Sign waiver (signature, guardian note) |
| Mobile · Membership & profile (Iron Peak Dark MK, Zen Flow Light EN) | My gyms · My membership (freeze, change trainer, cancel) · Offers · Payment sheet · "You're all set" · Receipts · Profile & settings with the Staff / Member view switch |
| Mobile · Special states (Iron Peak Light EN) | No membership · Waiver missing · Payment failed (grace period) · No valid plan at check-in · Loading skeleton · Offline · Error with retry · Gym suspended |
| Web · Public & onboarding (Light EN) | Landing + pricing · Public gym page `/g/zen-flow` · Log in (error state) · Onboarding steps 1, 3, 4, 5, 6, 7 |
| Web · Dashboard (Iron Peak Light EN, Dark MK) | Members list (status filters, pages) · Member detail (tabs, staff notes) · Front desk lookup + "Sell offer" dialog (cash, change) · Services · Offer builder (services + limits, member preview) · Promo codes · Staff + invite dialog |
| Web · Settings & admin (Zen Flow Dark MK) | Gym rules · Payments (Stripe + cash / bank) · Kiosks + pairing code · LiftArena plan with usage · Account / devices · Gym suspended (read-only) · Platform admin · Kiosk pairing |

Before a gym is chosen (welcome, log in, register, find a gym, onboarding, landing), screens use the neutral
**LiftArena** brand (indigo `#4F46E5`), because there are no gym colors yet. The payment sheet is a generic card form
(the real app shows Stripe's Payment Sheet).

**How they were made:** the Figma free plan limits Figma MCP reads to 20 calls per month, so the mockups were written as
HTML/CSS that uses the tokens as CSS variables, then captured into Figma (plain layers, not component instances). The
CSS in `gen.mjs` is a first draft of the real `theme.css` for #15 / #16, and proves the token → CSS variable mapping.

**Cyrillic length check:**

- Fit: all tab labels (Почетна, Распоред, Пријава, Тренинзи, Профил; trainer: Денес, Мои членови, Барања), buttons
  (Резервирај, Продолжи кон плаќање, Евидентирај плаќање), sidebar items (longest: "Дневник на промени").
- Wrap to two lines: list subtitles such as "Полуперсонален · внатре од 17:52" and exercise names such as "Машина за дипс
  (трицепс)". Rule: list subtitles are one line ending in "…"; titles may wrap to two lines.
- Long but fits at its size: kiosk headline "Пријавата не е дозволена" (44 px on a 768 px wide tablet).
- Macedonian text is roughly 15–30 % longer than English: never size buttons, tabs or badges to fit the English text.
- Phase 1 screens: long gender option "Не кажувам" fits a 4-part segmented control only at 13–14 px; receipt titles
  ("Протеинско чоколадо, вода", "Такса за зачленување") wrap next to the amount and method badge (allowed: two lines);
  settings labels such as "Доцното откажување се смета за непојавување" need the full row width, so controls go on
  the right and labels wrap.

**Phase 2 screens** ([#118](https://github.com/vasiltasev/LiftArena/issues/118)): open
[`mockups/mockups-p2.html`](mockups/mockups-p2.html), generated by [`mockups/p2.mjs`](mockups/p2.mjs)
(`node design/mockups/p2.mjs design/mockups/mockups-p2.html`); in Figma:
[Phase 2 screens](https://www.figma.com/design/Dv23JhdXdyCV1h4hy0nCWB?node-id=11-2). 68 screens: every board exists in both brands, light / dark and English / Macedonian.

| Board | Screens |
|---|---|
| Mobile · Member scheduling (Iron Peak Light EN, Zen Flow Dark MK) | Classes (filters, day picker, spots left, "Needs 2 more", cancelled) · Class detail: full → join the waitlist (auto-book until the cutoff, then first to claim) · Class detail: booked, below the minimum, free cancellation until · Appointments (upcoming request, services with approval / instant / not in the plan) · Choose a trainer (profile, next free time) · Free times (taken times crossed out) · Request sent · Facilities (sauna slots with spaces left, walk-in solarium) · My bookings (claim a freed spot, waitlist position, requested) · Booking blocked after no-shows |
| Mobile · Trainer & specialist (Zen Flow Light EN, Iron Peak Dark MK) | Today (clock-in card, timeline, "Run anyway") · Class roster (auto-marked from check-ins, mark here) · Appointment detail (done / no-show / cancel) · My members (in the gym now first, switches at renewal) · Member profile (plans, next session, staff notes) · Requests (approve / decline, time left) · Profile (Staff / Member switch, public profile, services, availability) · Edit availability per location · Clock in / out QR + week's hours · Specialist Today (4 tabs, no "My members") |
| Web · Scheduling & staff (Iron Peak Light EN, Zen Flow Dark MK) | Week calendar per space (today, now line, cancelled, below minimum) · Class schedules + new recurring class with a space conflict · Session detail (roster, waitlist, cancel / change trainer) · Appointments per provider (requests dashed, classes they teach, hours off hatched) · Facility bookings (slots, walk-ins, door kiosk) · Class types + edit dialog · Spaces (Settings → Locations) · Staff detail (profile, services, availability) · Timesheets with "fix an open entry" (reason required, originals kept) · Member bookings with "lift block" (reason required) |
| Kiosk · Facility door & time clock (both brands) | Sauna door idle · Allowed (visit 2 of 4) · Denied (plan has no sauna) · Staff clocked in |

Decisions made in the Phase 2 mockups (easy to change in the issues that build them):

- **Specialists get four tabs** (Today · Check-in · Requests · Profile); the large Check-in button moves to the second place.
- **Clock in / out lives in the Check-in tab** as a second segment (a `TimeClock` QR), with a shortcut card on Today.
- **Below-minimum classes** are shown to members as a neutral info badge ("Needs 2 more"), not a warning: it asks for
  people, it isn't a problem with their booking. Staff see a dashed amber outline on the calendar.
- **Appointment requests** are dashed blocks on the provider calendar; hours outside availability are hatched, so
  colour is never the only signal.
- **Corrections need a reason** (time entries, lifting a no-show block); the dialog says the originals are kept.
- Class colours stay decoration (status is always text), as in Phase 1.

**Cyrillic length check (Phase 2):** "Персонален тренинг" + a status badge doesn't fit one 390 px line, so the badge goes
under the title; "Тениски терен" wraps in the facility picker (allowed: cards grow); 45-minute calendar blocks show one
line ("Spin Марко · 5/12") and end in "…" when a tag is added.

### Phase 3: notifications and live updates (#163)

`design/mockups/p3.mjs` → `mockups-p3.html` (`node design/mockups/p3.mjs design/mockups/mockups-p3.html`): 20 screens
on 4 boards, each in both brands, light / dark, en / mk. Not captured into Figma yet (left for a session the owner
watches; `generate_figma_design` from a local server, as for p1 / p2).

- **Mobile:** Home with the 🔔 unread count and live occupancy · Inbox (Today / Earlier, unread rows bold with a dot) ·
  Inbox empty · Notification settings (push / email toggles; categories that are always sent show a lock, not a
  disabled toggle; quiet hours explained) · Push permission prompt (asked at a sensible moment, says what it's for,
  "never ads") · Class detail with live spots and a "reconnecting" banner.
- **Web:** Bell dropdown in the top bar · Inbox page (All / Unread) · Notification settings on the account page ·
  Front desk feed with a live marker and a "live updates paused, reconnecting" banner.

Decisions made in the mockups (easy to change):
- **"Live" marker** (green dot + word) on anything that updates by itself; when the connection drops a neutral banner
  says so and the screen refetches when it's back (hints, never the source of truth).
- **Unread = bold + dot + tinted row**, never colour alone; "Mark all read" in the header.
- **Always-sent notices** (class cancelled, payment failed) show a lock with "Always sent: important for your
  bookings" instead of a toggle that can't be used.
- The red count badge on the bell is the one place a fixed status red is used for a count (not the brand colour).

### Phase 4: extras (#181)

`design/mockups/p4.mjs` → `mockups-p4.html` (`node design/mockups/p4.mjs design/mockups/mockups-p4.html`): 42 screens
on 4 boards, each in both brands, light / dark, en / mk. Not captured into Figma yet.

- **Mobile:** Workout in progress (shared with the trainer, "last time" per exercise, set rows with who logged them) ·
  Exercise picker (own list, create on the spot) · History calendar · Exercise progress + personal records · Body
  weight · No workouts yet · Trainer logging for a member (own sets editable only) · Conversations · Chat with the gym ·
  Blocked conversation · Weekly series request (conflicting date, allowance warning) · Provider approves a series.
- **Web:** Audit log (filters, before → after with the reason, "can't be changed") · Gym inbox (list + conversation,
  reply as the gym, block) · Announcement composer with filters as chips, mk / en, email toggle, live recipient count ·
  An announcement reaching nobody · Products + stock (low stock badge) · Till (product tiles, sale, cash / terminal /
  card on file, "Not a fiscal receipt") · Closing the cash drawer (expected vs counted, shortfall) · Analytics full tier
  (KPI cards, MRR line, weekday × hour heatmap, revenue by training mode, trainer utilization) · Analytics on Starter
  (KPI cards + an upgrade note, numbers kept).

Decisions made in the mockups (easy to change):
- **Charts use a fixed data colour (info blue), never the gym's brand colour.** Iron Peak's red made every chart and
  the heatmap look like a warning (same rule as Destructive buttons: the brand never carries meaning). Heatmap cells
  vary by opacity and show the number on hover, so it isn't read by colour alone.
- **Workout set rows** say who logged a set (the member or the trainer); a trainer sees a lock note that only their own
  sets can be changed.
- **Exercises are created from the search box** ("Create “dips”"), saved to the person's own list; no preset library.
- **Announcement filters are chips** that all must match; the count updates live and the button says the number
  ("Send to 143 people"); 0 matches disables it with a hint to remove a filter.
- **Series conflicts are shown per date** before sending, with a suggested time, and a warning when the allowance
  doesn't cover every session.
- **Mobile buttons never sit on top of the tab bar**: screens with tabs keep their actions in the content.
- Cyrillic: "Машина за дипс (трицепс)", "Пополнетост на часови", "Дневник на промени" fit; the drawer dialog and
  announcement chips wrap without overflow.

### Phase 5: demo and member web portal (#203)

`design/mockups/p5.mjs` → `mockups-p5.html`: 24 screens on 6 boards (mobile demo entry; web landing with the demo +
dashboard with the demo banner; member web portal), each in both brands, light / dark, en / mk.

- **The demo is always labelled.** A "Demo" info banner sits on every demo screen ("Sample data, reset every night"),
  with "Switch role"; a visitor must never mistake it for a real gym. Phones get a shorter text.
- **Landing: one card per role** (Owner, Front desk, Trainer, Member), each with "Log in as …". The mobile welcome
  offers only Member and Trainer (owners and the desk work on the web) and keeps LiftArena's indigo, since no gym is
  chosen yet.
- **Member portal uses a top navigation, not the staff sidebar**: Home, Schedule, Membership, Check-in, Workouts,
  Messages. It reads as the member's own space, and it collapses to a menu on phones.
- **Workouts are read-only on the web** (history, records); logging stays in the app, said with a neutral badge.
- **The web QR card is the same rotating code** (white card), with a note that the app also works offline.
- Cyrillic: "Најави се како рецепција" and the portal navigation fit at 1440 px; the demo banner wraps to two lines on
  web, one line on phones with the short text.

## Decisions

| Decision | Why |
|---|---|
| Three token layers, components use only semantic + brand | White-label and dark mode without touching component code |
| Brand color never signals a state | A red-branded gym must not make "Book" look like an error. Found while building: Iron Peak's red matched the danger red, so Destructive became outlined and the focus ring became `border/focus` |
| Gyms set 3 colors + heading font; the rest is computed | Gyms aren't designers; computing `on-*`, hover and dark-mode values guarantees readable text on any brand |
| Brand font for headings only, Inter for body | Brand feel without risking readability; Inter has excellent Cyrillic and small-size legibility |
| Fixed status colors across gyms | Members switching gyms see the same meaning; accessibility doesn't depend on brand choices |
| 15 px body text on mobile, system font scaling respected | Compact enough for schedules, scales for users who need larger text |
| Tailwind's spacing scale (4 px grid) | Same numbers in Figma, web and mobile; no custom scale to remember |
| Lucide icons | Open source, consistent stroke style, packages for React and React Native |
| QR card always white | Scanners need high contrast; a dark-mode QR is a common scanning failure |
| One collection per theme in Figma | Free plan allows one mode per collection; same token names keep the code mapping unchanged |
