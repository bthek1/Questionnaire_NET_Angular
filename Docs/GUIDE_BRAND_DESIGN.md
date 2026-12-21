# Inform Brand Style Guide

## Brand Identity

**Inform** is a healthcare SaaS platform for mental health and allied health practices.
The brand communicates clinical trust, data confidence, and professional warmth.

This repo holds the Inform form builder, an Angular SPA. Items marked **legacy** describe the older Django-template Inform app. They are kept for brand consistency, but that code is not in this repo.

---

## Logo

### Assets

| File | Usage |
|---|---|
| `Frontend/public/logo.svg` | Mark plus "Inform" wordmark in Deep Navy - use on white or light backgrounds |
| `Frontend/public/logo-dark.svg` | Mark plus wordmark in Warm White - use on dark navy or dark backgrounds |
| `Frontend/public/favicon.svg` | Mark only (navy tile, teal checked box, form rows) - favicon, navbar, tight spaces |
| `Backend/src/FormBuilder.FormApi/Pdf/logo-mark.svg` | Copy of `favicon.svg`, embedded in the PDF header. Keep the two in sync |

The wordmark is SVG `<text>` with a system sans-serif stack, so it renders in the viewer's font. The mark uses only Deep Navy `#002738`, Warm White `#FFF4E5` and the PDF accent teal `#20B2AA`.

### Usage Rules

- Minimum display height: **16px** for the mark, **32px** for the full logo (navbar mark is `h-8`, 32px)
- Maintain aspect ratio at all times - never stretch or distort
- Do not recolor the logo
- Use the light logo on dark backgrounds; use the dark/primary logo on white or light backgrounds
- Clear space: maintain at least the logo height as white space around the logo on all sides
- Do not place the logo on busy photographic backgrounds

---

## Color Palette

### Primary Brand Colors

| Name | Hex | HSL | Usage |
|---|---|---|---|
| Deep Navy | `#002738` | `198 100% 11%` | Primary text, sidebar, brand color, buttons |
| Dark Teal | `#00354D` | ~`198 100% 15%` | Footer background, darker accents |
| Light Blue-Gray | `#e0e6e7` | `188 13% 88%` | Navbar background, secondary surfaces, muted |
| Warm White | `#FFF4E5` | - | Footer text, text on dark backgrounds |
| Neutral Gray | `#F5F5F5` | `0 0% 96%` | Page background |

### Secondary / UI Colors

| Name | Hex | Usage |
|---|---|---|
| Slate Gray | `#5b6268` | Navbar link text, subdued labels, dropdown backgrounds |
| Dark Charcoal | `#333333` | Hover text (navbar, dropdowns) |
| White | `#ffffff` | Cards, hover surfaces, dropdown hover background |

### Functional / State Colors

| Name | Usage |
|---|---|
| Destructive (red) | Errors, delete actions - Bootstrap `danger` / `hsl(0 84.2% 60.2%)` |
| Success (green) | Confirmations - Bootstrap `success` |
| Warning (yellow) | Warnings - Bootstrap `warning` |

### Dark Mode Tokens (SPA)

The form builder has no dark mode yet: `Frontend/shared/styles/theme.css` defines light tokens only. These are the reference values for one.

| Token | HSL | Description |
|---|---|---|
| `--background` | `198 100% 7%` | Very dark navy page background |
| `--foreground` | `0 0% 98%` | Near-white primary text |
| `--primary` | `198 80% 45%` | Lighter navy-teal for dark backgrounds |
| `--muted` | `198 30% 18%` | Dark muted surface |
| `--muted-foreground` | `215 20.2% 65.1%` | Muted gray text |

### Color Usage Principles

1. **Deep Navy (`#002738`)** is the brand anchor - use for headings, key CTAs, and brand moments
2. **Never** use pure black (`#000`) for body text - use Deep Navy instead
3. **Neutral gray (`#F5F5F5`)** as the page canvas keeps layouts airy and clinical
4. **Warm white (`#FFF4E5`)** only on dark navy/teal backgrounds for contrast
5. Reserve red/destructive tones strictly for error states and destructive actions

---

## Typography

### Scale

| Context | Size | Notes |
|---|---|---|
| Base (mobile) | `14px` | Legacy: applied to `html` element. The SPA keeps the browser default `16px` |
| Base (desktop >= 768px) | `16px` | Legacy: responsive breakpoint on `html` |
| Body text | inherit (16px) | Legacy: from Bootstrap 5 defaults |
| Small/labels | `text-sm` / `0.875rem` | Used in form labels, secondary info |

### Font Stack

- **Legacy (Django templates)**: Bootstrap 5 system font stack:
  `system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif`
- **Angular SPA**: the same system font stack, set as `--font-sans` in `Frontend/shared/styles/theme.css`

### Text Color

- Body text: **Deep Navy `#002738`**
- Muted/secondary text: **Slate Gray `#5b6268`**
- Text on dark surfaces: **Warm White `#FFF4E5`** or near-white `#fafafa`

### Hierarchy Principles

- Use **font weight** and **size** to establish hierarchy, not color alone
- Headings: bold weight, Deep Navy
- Labels: `text-sm font-medium` (SPA) or Bootstrap `.form-label`
- Never use more than three distinct type sizes on a single screen

---

## Spacing and Layout

### Page Structure (legacy)

```
+---------------------------------------+
| Navbar (.navbar-custom, #e0e6e7)      |
+----------+----------------------------+
| Sidebar  | Main Content Area          |
| #002738  | (container-fluid, p-4)     |
|          |                            |
+----------+----------------------------+
| Footer (.footer, #00354D, 60px tall)  |
+---------------------------------------+
```

### Key Dimensions

| Element | Value |
|---|---|
| Navbar logo height | `50px` (legacy); `32px` (`h-8`) in the SPA |
| Sidebar background (legacy) | `#002738` with `transition: 0.3s ease` |
| Footer height | `60px` |
| Footer line-height | `60px` |
| Body margin-bottom | `60px` (reserves footer space) |
| Max container width (legacy) | `960px` |
| Default border radius | `0.5rem` |

### Angular SPA Layout

| Element | Tailwind Classes |
|---|---|
| App shell | `flex min-h-screen flex-col`: sticky navbar, then the sidebar next to `main` and the footer |
| Navbar | full width, `h-14 px-4` |
| Sidebar | `w-56`, from the `lg` breakpoint; a drawer below it |
| Main content width | `mx-auto max-w-5xl px-4` |
| Main content padding | `py-8` |
| Form pages max-width | `max-w-md` (deploy, new battery type), `max-w-xl` (battery type editor), `max-w-2xl` (new form type) |
| Card shadow | `shadow-sm` |
| Inner card padding | `p-6` on form sections, `px-4 py-3` on rows |

### Spacing Scale

Follow Tailwind / Bootstrap 5 spacing scale (multiples of `4px`/`0.25rem`):

| Token | Value |
|---|---|
| `p-1` / `spacing-1` | `4px` |
| `p-2` / `spacing-2` | `8px` |
| `p-3` / `spacing-3` | `12px` |
| `p-4` / `spacing-4` | `16px` |
| `p-6` / `spacing-6` | `24px` |
| `p-8` / `spacing-8` | `32px` |

---

## Components

### Buttons

- All buttons use Bootstrap 5 variants or `appButton` directive variants
- Global hover: `filter: brightness(85%)` darkens on hover (legacy CSS). The SPA uses `hover:brightness-90`
- Primary CTA: `btn-primary` / `variant="default"` - Deep Navy background
- Destructive: `btn-danger` / `variant="destructive"` - Red
- Secondary: `btn-secondary` / `variant="secondary"` - Light Blue-Gray
- SPA only: `variant="outline"` (bordered, transparent), `variant="ghost"` and `variant="link"`

**SPA button sizes**

| Size | Classes |
|---|---|
| Default | `h-9 px-4 py-2` |
| Small | `h-8 px-3 text-xs` |
| Large | `h-10 px-8` |
| Icon | `h-9 w-9` |

### Navbar

- Background: `#e0e6e7` (Light Blue-Gray)
- Content (SPA): logo, and the email and Sign out when signed in. Page links are in the sidebar
- Link color: `#5b6268`, hover text `#333333`. Legacy links also take a `#ffffff` hover background
- Logo: mark (`favicon.svg`, 32px) plus "Inform" text; below the `sm` breakpoint only the mark shows
- Dropdown background: `#5b6268`, dropdown text: `#fff4e5` (legacy; the SPA has no dropdowns)
- All transitions: `0.3s ease` (legacy). The SPA uses Tailwind `transition-colors`
- Position (SPA): sticky at the top, with a bottom border and `shadow-sm`

### Sidebar (SPA)

- Background: `--color-card` (white), with a right border
- Link: `#5b6268`, hover text `#333333` on a `--color-muted` background
- Active link: Deep Navy, `font-medium`, `--color-muted` background
- Below `lg` it is a drawer that the menu button in the navbar opens

### Sidebar (legacy)

- Background: `#002738` (Deep Navy)
- Transition: `background-color 0.3s ease`

### Footer

- Background: `#00354D` (Dark Teal)
- Text: `#FFF4E5` (Warm White)
- Height: `60px`. Legacy centers text with `line-height: 60px`; the SPA uses `h-[60px]` with flex centering
- Position: legacy uses `absolute bottom-0 width-100%`. In the SPA the footer is the last child of a `min-h-screen` flex column, so it sits at the bottom without absolute positioning

### Cards (SPA)

- Background: `bg-card` (`#ffffff`)
- Border: `--color-border` token (`#d4d8d9`)
- Border radius: `rounded-lg` (`0.5rem`); larger form sections use `rounded-xl`
- Shadow: `shadow-sm`

### Form Inputs

- Height: `h-9` (`input[appInput]`); textareas start at `min-h-[80px]`
- Border radius: `rounded` (`0.25rem`)
- Full width by default
- Focus ring: 1px Deep Navy (`--color-primary`) on `:focus-visible`

### Toast Notifications (legacy)

The SPA has no toasts. It shows inline status text, for example "Copied!" on the copy-link button and error lines under forms.

- Position: fixed top-right (`top-0 end-0 p-3`)
- Component: Bootstrap Toast
- Trigger via `setToast(message, type)` in `static/app/js/toast.js`

### Tables (legacy)

The SPA uses plain Tailwind tables inside a bordered card, without sorting or search.

- Component: DataTables 1.13.x with Bootstrap 5 theme
- Sortable and searchable by default
- Initialised via `static/app/js/tables.js`

### Charts (legacy)

The SPA has no charts. Results are metric cards (`text-3xl` value on a white card).

- Library: Plotly 3.0.1
- Used for interactive dashboards and outcome tracking visualisations

---

## Iconography

| Library | Usage |
|---|---|
| `@lucide/angular` | Icon set in the Angular SPA (`<svg lucideStar>` and similar) |
| Bootstrap Icons 1.10.5 | Primary icon set on Django-template pages (legacy) |
| Font Awesome 5.15.3 | Supplemental icons where Bootstrap Icons lacks coverage (legacy) |

- Use icons at consistent sizes within a context (e.g. all nav icons 1rem)
- Icons must have accessible labels (`aria-label` or accompanying visible text)

---

## Brand Voice and Tone

| Principle | Description |
|---|---|
| Clinical but warm | Professional enough for healthcare; approachable for practitioners |
| Data confident | Clear, precise language around metrics, outcomes, and reports |
| Reassuring | Privacy and security language should be calm, not alarming |
| Concise | Short sentences; avoid jargon where plain language works |

---

## Accessibility

- **Color contrast**: All text must meet WCAG AA minimum (4.5:1 for body, 3:1 for large text)
  - Deep Navy `#002738` on `#F5F5F5` passes AA
  - Warm White `#FFF4E5` on `#00354D` passes AA
- **Focus rings**: All interactive elements use the Deep Navy focus ring (`:focus-visible`)
- **Icons**: Always pair decorative icons with visible text or `aria-label`
- **Forms**: All inputs must have associated `<label>` elements
- **Disabled states**: Use `opacity-50` (Tailwind) or Bootstrap `.disabled` - never remove focus styling

---

## File References

| Asset | Path |
|---|---|
| Logo (light backgrounds) | `Frontend/public/logo.svg` |
| Logo (dark backgrounds) | `Frontend/public/logo-dark.svg` |
| Mark and favicon | `Frontend/public/favicon.svg` |
| PDF header mark | `Backend/src/FormBuilder.FormApi/Pdf/logo-mark.svg` |
| Base CSS (legacy, not in this repo) | `static/css/base.css` |
| SPA design tokens | `Frontend/shared/styles/theme.css` |
| SPA UI primitives | `Frontend/shared/ui/`, `Frontend/forms/src/app/ui/` |
| Toast JS utility (legacy, not in this repo) | `static/app/js/toast.js` |
| Tables JS utility (legacy, not in this repo) | `static/app/js/tables.js` |
| Full design system docs (legacy, not in this repo) | `docs/UI/STYLE_AND_DESIGN.md` |
| SPA primitives rules | `.github/instructions/ui-primitives.instructions.md` |
