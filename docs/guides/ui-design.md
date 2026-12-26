# Naqel UI Design Guidelines

Modern UI guidelines for the Naqel web app (Vue 3). The goal is an interface that feels fast, calm and trustworthy, and that puts the user's main tasks (adding, watching and managing transfers) in front.

![The design the web UI started from: the downloads list with its header, side bar, banner, rows in every state and a toast](images/ui-mockup.webp)

## How Naqel applies these guidelines

The guidelines and the mockup above are where the web UI's design started; it follows their rules, with values and a layout of its own. Phase 20 is redesigning it page by page ([the plan](../architecture/redesign-plan.md)), and rewrites this guide at its end. Where the web UI differs from the guidelines, and why:

- **Tokens** are in `src/Server/Naqel.Web/src/styles/tokens.css`, named by role rather than the guidelines' names below: the colours for light (`:root`) and for dark (`:root.dark`), the fonts, the type scale, spacing, radius, lines, sizes, layers and motion, and last Nuxt UI's own variables (`--ui-*`), set from them.
  - **The palette:** cool grey-green pages, white sheets with a tinted strip for their heading, one petrol accent, and status colours apart from it. In dark, raised surfaces are lighter than the page.
  - `styles/tokens.test.ts` fails when a colour is missing in dark, when text isn't legible on what it lies on (AA, in both), and when nothing uses a token.
  - Stylelint, in `npm run check`, fails on a colour, a length or a duration written in a component instead of a token.
  - Dark is the class `dark` on `<html>`, set by `composables/useAppearance.ts` from Naqel's setting (`scheme`), and before it arrives from what the browser showed last (`naqel-scheme`), which `index.html` reads before anything draws. *Settings* › *Appearance* has the choice, and the side bar's switch sets light or dark.
- **Components** are Nuxt UI's rather than a library of our own (§4, §7.2), themed by the tokens; icons are Lucide's through Nuxt UI (`i-lucide-*`), bundled. Buttons are chosen by role (`AppButton`: primary, secondary, quiet, danger, danger-quiet, link) and dialogs by size (`AppDialog`: small for a prompt or a confirmation, large, 672px, for a form of two columns, wide, 896px, for two panes or a catalog), as §4.1's variants are, so the same role looks the same everywhere.
- **How Nuxt UI's components are drawn** beyond their colours, such as a control's height and what casts a shadow, is in `styles/theme.ts`.
- **The layout** is a side bar beside the page:
  - **The side bar** (`layout/SideBar.vue`, 248px): Naqel's logo, the transfers and the plugins' pages, the locations, each leading to its files, and at its foot the settings, the connection, light or dark, and signing out. The section shown is raised, white on the side bar's grey.
  - **Below 1024px,** a bar at the bottom (`layout/BottomBar.vue`) has the sections, and the settings' menu is a page of its own, with what the side bar has at its foot. No drawer: every section is one tap away.
  - **The page header** (`layout/PageHeader.vue`): the title, what the page holds, and its actions at the end. On a phone it's a bar at the top, with the logo, or the way back to the page it belongs to; actions that would squeeze the title go below it.
  - **What a page holds** is on sheets (`common/PageSheet.vue`), raised, each with a strip for its title, how many it holds, what it's about and its actions. A sheet the page's title says enough about has no strip.
- **The logo** is three transfers filling up, on a petrol tile: `src/assets/logo.svg`, which is the browser tab's icon too, and which the desktop app draws again for its window and tray (`AppIcon.cs`).
- **Forms and sections use the width they have,** rather than one field below another, and become one column where there's no room, as on a phone:
  - **A page's settings** are rows, a line between them: the label and what it's about on one side, the control on the other.
  - **A dialog's fields** are a grid of two, with what belongs together beside each other, such as a server and its port; a field of several lines, or one left over, takes the whole width.
  - **What to choose and how** are two panes, as in *New*: the links and files, a row each, beside where they go. What's made of several things, and takes a while to put together, is a panel in the page with an accent edge, not a dialog: it stays as it was while another page is open, only its own buttons close it, and the one that finishes it stays in sight at its foot.
  - **An item's options** are a line of chips, each a small control with its name in it, as a video's quality in its row of *New*.
  - **A page's sections** are sheets, one below another, each with its title in its strip.
  - **Facts** are a grid of a small term over its value, as in a transfer's details; a link takes the whole width.
  - **A plugin's table,** such as a torrent's peers, is a table where its sheet has room, numbers at the end of their cells, and on a phone a row below another, each value under its column's title; a running transfer's groups, such as *Peers* and *Trackers*, are tabs of its details beside *Overview*.
  - **A plugin's page,** such as yt-dlp's *Search videos*, is in the side bar below the transfers, with its plugin's title and icon; its view is on one sheet, a form's buttons beside its fields where there's room, at their foot, Enter in a field pressing the first primary one, and a table's buttons at the end of each row, named for screen readers with the row's head. A row's picture is at its start, beside its head. One button is pressed at a time, busy until the plugin responds; what it hands over opens *New* on top of the page.
  - **Lists stay lists:** transfers in their overview, locations and plugins are rows, as their states and sizes are compared down the page; the catalog, which is picked from, has two columns.
- **A row that leads somewhere,** such as a location to its files or a plugin to its settings, has an arrow at its end and leads there from anywhere on it that isn't a button, rather than from a button in words. What's compared down the list, such as how much room each location has, stands at the rows' ends, and below their text on a phone.
- **The first run:** while there are no transfers at all, their page is one sheet with *No transfers yet*, the bar a new one starts from, and a line for each type of transfer, what it's from and where it goes. It's never about downloads alone.
- **A server without a password** says so in one line above every page, in the colours of what needs attention, with *Set password* at its end.
- **What's off or not chosen** has an edge as clear as a field's: a switch, a box, a choice.
- **Units are decimal** (KB, MB, GB, dividing by 1000), in the web UI and the desktop app alike.
- **Fonts:** Funnel Display for titles, Funnel Sans for text, with figures of one width, and Readex Pro for Arabic in both. They're bundled with the UI, not loaded from a font service, as Naqel sends nothing anywhere the user didn't ask for.
- **The counts:** the side bar's *Transfers* counts everything not completed, and each group's heading how many it has.
- **The groups** are the transfers by what they need, each a sheet with an icon and a tint of its own in its strip: *Needs attention* in the danger colour, *In progress* in the accent, *Queue* in blue, and *Completed* plain. The strip has what's done with all of them, and a sheet its first few rows, with *Show all* at its foot, which leads to the group by itself.
- **A group by itself** is a table (`TransferTable`): a box to select each, its name, type, from and to, state and size, and its actions, a line each. Its columns are as wide as they say, whatever is in them, as other rows are drawn while it scrolls, and go as the sheet gets narrower; on a phone the state is below the name. The heading's strip becomes *3 selected* with what can be done with those, in the accent's tint, and stays at the top of the window.
- **Rows** are of three kinds, by what's asked of them, with the app's real states (queued, preparing, checking, transferring, response required, paused, finishing, seeding, completed, failed):
  - **One that needs attention** (`AttentionRow`): the reason in words and the button for it, in the danger colour, the only filled one of a row. Three or more that failed alike are one row (`AlikeRow`).
  - **One in progress** (`TransferRow`): its speed large, as that's what's watched, and its parts as its progress (`ProgressLine` with `segments`); one line each (`TransferLine`) from the sixth on.
  - **One that waits or is over** (`TransferLine`): one line, a small bar only where it's paused partway, none where it's completed.
  - **What a row has no room for** goes as its sheet gets narrower: the size, then where from and to; on a phone what's left is below the name.
- **The details** are beside the list from 1280px, 400 to 560px wide, their strip in the tint of the transfer's group, and over it as a slideover below that.
- **The graph** of the speed is one line over the last five minutes, now at its end, without axes, as the speed beside it is its scale; the pointer reads any moment of it.
- **Not yet built:** the command palette (§4.12) and shortcuts besides N for New.

The guidelines as given:


---

## 1. Principles

1. **Action first.** Every screen has one obvious main action. On the transfers it is "New".
2. **Show state, not decoration.** Color, motion and icons tell the user what is happening (active, done, failed). Nothing is colored just to look nice.
3. **Density with breathing room.** Lists are compact enough to scan 20+ items without scrolling, but use consistent spacing so they never feel cramped.
4. **One system.** Every color, size, radius and shadow comes from a design token. No hard-coded values in components.
5. **Fast feedback.** Every click gets a visible response within 100 ms (pressed state, spinner, optimistic update, toast).
6. **Keyboard and screen reader friendly by default.** Accessibility is part of "done", not a later task.
7. **Light and dark are equal.** Both themes are designed and tested, not just inverted.

---

## 2. Design tokens

Define all tokens as CSS custom properties in one file (`src/styles/tokens.css`) and import it once in `main.ts`. Components only ever use `var(--…)`.

### 2.1 Color

Use **one accent color**. Status colors are used only for status.

```css
:root {
  /* Neutrals (light) */
  --color-bg:            #ffffff;
  --color-bg-subtle:     #f7f8fa;   /* sidebar, toolbar */
  --color-bg-muted:      #eef0f3;   /* hover, progress track */
  --color-border:        #e4e7ec;
  --color-border-strong: #d0d5dd;
  --color-text:          #101828;
  --color-text-muted:    #475467;
  --color-text-subtle:   #98a2b3;

  /* Accent (one hue only) */
  --color-accent:        #0e9f6e;
  --color-accent-hover:  #0b8a5f;
  --color-accent-soft:   #e7f6ef;   /* selected nav item, soft badges */
  --color-accent-text:   #ffffff;   /* text on accent */

  /* Status */
  --color-success:       #12b76a;
  --color-success-soft:  #ecfdf3;
  --color-warning:       #f79009;
  --color-warning-soft:  #fffaeb;
  --color-danger:        #f04438;
  --color-danger-soft:   #fef3f2;
  --color-info:          #2e90fa;
  --color-info-soft:     #eff8ff;

  --color-focus-ring:    color-mix(in srgb, var(--color-accent) 45%, transparent);
}

:root[data-theme="dark"] {
  --color-bg:            #0c111d;
  --color-bg-subtle:     #121826;
  --color-bg-muted:      #1d2433;
  --color-border:        #252d3d;
  --color-border-strong: #333d52;
  --color-text:          #f2f4f7;
  --color-text-muted:    #a3acbd;
  --color-text-subtle:   #6b7589;

  --color-accent:        #2fbf8a;
  --color-accent-hover:  #4ccc9c;
  --color-accent-soft:   rgba(47, 191, 138, 0.14);
  --color-accent-text:   #04140d;

  --color-success-soft:  rgba(18, 183, 106, 0.14);
  --color-warning-soft:  rgba(247, 144, 9, 0.14);
  --color-danger-soft:   rgba(240, 68, 56, 0.14);
  --color-info-soft:     rgba(46, 144, 250, 0.14);
}
```

Rules:
- Text on background must reach **WCAG AA contrast** (4.5:1 for body text, 3:1 for large text and UI borders that carry meaning).
- Never use color alone to show state. Always pair it with an icon or a word ("Failed", ✕).
- In dark mode, avoid pure black (`#000`) and pure white text on large areas. Use the off-black and off-white values above.
- Status "soft" colors are for backgrounds (badges, banners); the full color is for icons, text and borders.

### 2.2 Typography

```css
:root {
  --font-sans: "Inter", "Geist", system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
  --font-mono: "JetBrains Mono", ui-monospace, "SFMono-Regular", Consolas, monospace;

  --text-xs:   0.75rem;   /* 12px  – meta, badges */
  --text-sm:   0.875rem;  /* 14px  – default UI text */
  --text-base: 1rem;      /* 16px  – inputs, body copy */
  --text-lg:   1.125rem;  /* 18px  – section titles */
  --text-xl:   1.375rem;  /* 22px  – page titles */
  --text-2xl:  1.75rem;   /* 28px  – empty-state headlines */

  --leading-tight:  1.25;
  --leading-normal: 1.5;

  --weight-regular: 400;
  --weight-medium:  500;
  --weight-semibold: 600;
}

body {
  font-family: var(--font-sans);
  font-size: var(--text-sm);
  line-height: var(--leading-normal);
  color: var(--color-text);
  -webkit-font-smoothing: antialiased;
}

/* Numbers that change (sizes, %, speed, counts) must not jump */
.tabular { font-variant-numeric: tabular-nums; }
```

Rules:
- Use at most **three sizes on one screen** plus meta text.
- Hierarchy comes from **weight and color** first, size second. Page title: `--text-xl` + semibold. Filename: `--text-sm` + medium. Meta line: `--text-xs` + `--color-text-muted`.
- Use `--font-mono` only for technical values (URLs, hashes, file paths).
- Long filenames: truncate in the middle (`very-long-name…part2.zip`) so the extension stays visible. Show the full name in a tooltip.
- Inputs use at least 16px on mobile so iOS doesn't zoom in.

### 2.3 Spacing

Use a 4px base scale. Only these values are allowed:

```css
:root {
  --space-1: 4px;   --space-2: 8px;   --space-3: 12px;
  --space-4: 16px;  --space-5: 20px;  --space-6: 24px;
  --space-8: 32px;  --space-10: 40px; --space-12: 48px;
}
```

- Inside components: 4–12px.
- Between related elements: 12–16px.
- Between sections: 24–32px.
- Page padding: 24px desktop, 16px mobile.

### 2.4 Radius, borders, shadows

```css
:root {
  --radius-sm: 6px;    /* badges, checkboxes */
  --radius-md: 8px;    /* buttons, inputs, list rows */
  --radius-lg: 12px;   /* cards, dialogs, menus */
  --radius-full: 9999px;

  --shadow-sm: 0 1px 2px rgba(16, 24, 40, 0.06);
  --shadow-md: 0 4px 12px rgba(16, 24, 40, 0.08);
  --shadow-lg: 0 12px 32px rgba(16, 24, 40, 0.14);  /* dialogs, menus */
}
```

- Prefer **borders over shadows** for structure. Use shadows only for floating layers (menus, popovers, dialogs, toasts).
- Use one border width: 1px.

### 2.5 Motion

```css
:root {
  --ease-out: cubic-bezier(0.2, 0.8, 0.2, 1);
  --duration-fast: 120ms;   /* hover, press */
  --duration-base: 180ms;   /* menus, toasts */
  --duration-slow: 260ms;   /* dialogs, sidebar collapse */
}

@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after {
    animation-duration: 0.01ms !important;
    transition-duration: 0.01ms !important;
  }
}
```

- Animate only `opacity` and `transform` for smooth performance.
- Motion explains a change (an item appears, a menu opens). Never just for decoration.
- Progress bars animate `transform: scaleX()` or `width` with a short linear transition so live updates look smooth.

### 2.6 Z-index layers

```css
:root {
  --z-sticky: 10;
  --z-dropdown: 50;
  --z-overlay: 90;
  --z-dialog: 100;
  --z-toast: 200;
}
```

---

## 3. App layout

```
┌───────────────────────────────────────────────────────────────┐
│ Header: Logo · version        [Search ⌘K]   ● 2 active 4.3MB/s │
├──────────────┬────────────────────────────────────────────────┤
│ Sidebar      │ Page title                  [+ New]            │
│              │ Toolbar: search · filter · sort · view         │
│ MAIN         │ ────────────────────────────────────────────── │
│ Transfers  2 │ List                                           │
│ BitTorrent 1 │                                                │
│ Direct     1 │                                                │
│ MANAGEMENT   │                                                │
│ Locations    │                                                │
│ Plugins      │                                                │
│ Accounts     │                                                │
│ Access       │                                                │
│ ──────────── │                                                │
│ Settings     │                                                │
│ About        │                                                │
└──────────────┴────────────────────────────────────────────────┘
```

- **Header (56px):** logo and version on the left, global search / command palette in the middle, live status (connection, active count, total speed) and user/theme menu on the right.
- **Sidebar (224px, fixed):** the sections with icons, in labelled groups: *Main* (Transfers) and *Management* (Locations, Plugins, Accounts, Access). A group's sections hang from its label on a fine rule; the section shown marks its stretch of the rule in copper. Every engine's transfers are in the one list: what an engine says about a transfer is in its row and details, and about itself on its plugin's row in *Plugins*, never on pages of its own that repeat the list. Settings and About live at the bottom. It doesn't fold or resize, so nothing about it is remembered. What's missing is made where it's needed (a *New location…* in a location's choice) rather than only in its section.
- **Content:** max width 1120px for every page, the transfers included, so lines stay readable on wide screens.
- **Page header:** title on the left, main action on the right. A toolbar row sits below it and stays sticky when scrolling.

### Responsive breakpoints

| Name | Width | Behavior |
|---|---|---|
| `sm` | < 640px | Sidebar becomes a drawer (hamburger in header). Row actions move into a "⋯" menu. Main action becomes a floating button. |
| `md` | 640–1024px | Sidebar is a drawer, as below 640px. |
| `lg` | > 1024px | Full sidebar. |

Make touch targets at least 40×40px (44px on mobile).

### Right to left

In a language written right to left, such as Arabic, the whole layout mirrors (`<html dir="rtl">`, set with the language): the side bar on the right, a row's number at its right, progress filling from the right, a side panel opening on the left.

- **Sides are the start and the end of a line,** never left and right: `margin-inline-start`, `padding-inline`, `inset-inline-end`, `border-inline-start`, `text-align: start`. Stylelint fails on `margin-left`, `left`, `text-align: right` and the like in a component. A design's own drawing that CSS can't turn (a gradient's direction, a background's position) gets a rule under `:root[data-design='<id>'][dir='rtl']`.
- **A Nuxt UI component that takes a side** takes it from the language's direction: a slideover opens at the end (`side` by `useLanguage().dir`), the toasts at the bottom end.
- **Icons that point the way a line reads mirror;** those that show a thing in the world don't. An arrow through a door (`log-in`, `log-out`) mirrors with `rtl:-scale-x-100`; an icon that names a side (`panel-right-open`) takes its other; download arrows, play and a clock's rotation stay as they are.
- **Data keeps its own direction:** a link, a path or a name inside a line of the UI's words is isolated, so `location://downloads/` doesn't come out as `/location://downloads`. A message's text arguments are isolated for you; text in a template is `<bdi>`, and parts of a line joined by hand use `joinParts(...)` from `src/i18n`, which applies `bidiIsolate` to each. A field the user types data into (links, names, keys, searches) is `dir="auto"`.
- **Vue's `:global()`** makes the whole selector global and drops what follows it, so `:global([dir='rtl']) .row` is `[dir='rtl']` alone; write `[dir='rtl'] .row`, whose scope goes on `.row` only. Stylelint fails on `:global`.

---

## 4. Components

Build a small internal component library in `src/components/ui/` (prefix `Base…` or `Ui…`). Feature components in `src/components/transfers/` etc. use only these.

### 4.1 Buttons

| Variant | Use |
|---|---|
| `primary` | The one main action per view (New, Save) |
| `secondary` | Other actions (Cancel, Export) – border, neutral background |
| `ghost` | Toolbar and row actions – no border until hover |
| `danger` | Destructive actions (Delete files) |

Sizes: `sm` 32px, `md` 36px, `lg` 44px high. Icon-only buttons are square and **must** have `aria-label` and a tooltip.

States every button needs: default, hover, active (pressed, slightly darker or `scale(0.98)`), focus-visible (ring), disabled (50% opacity, no pointer), loading (spinner replaces icon, width stays the same).

```css
.btn:focus-visible {
  outline: none;
  box-shadow: 0 0 0 3px var(--color-focus-ring);
}
```

### 4.2 Inputs

- Height 36px (md), radius `--radius-md`, 1px border, placeholder in `--color-text-subtle`.
- Label above the field (not placeholder-only). Help text below in `--text-xs`, error text in `--color-danger` with an icon.
- Validate on blur and on submit, not on every keystroke.
- The "add download" URL field accepts paste, drag & drop of links, and multiple URLs (one per line).

### 4.3 Navigation item (sidebar)

- 36px high, icon (18px) + label + count on the right.
- Hover: `--color-bg-muted`. Selected: `--color-accent-soft` background, accent text, semibold.
- Counts: neutral by default. "Failed" count turns red when > 0. "Active" shows a small pulsing accent dot while something is downloading.
- Use `<router-link>` with `aria-current="page"` (Vue Router sets it automatically on the exact active link).

### 4.4 Download list row (the core component)

```
[☐] [📦]  ubuntu-24.04-desktop.iso                          [⏸] [⋯]
          releases.ubuntu.com · 1.2 GB of 5.8 GB · 12.4 MB/s · 6 min left
          ███████████░░░░░░░░░░░░░░░░░░░░░░░  21%
```

| State | Icon / badge | Meta line | Progress bar | Actions on hover |
|---|---|---|---|---|
| Queued | clock, neutral | "Waiting · position 3" | hidden or striped | Start now, Remove |
| Active | file type icon, accent dot | size done / total · speed · time left | accent, animated | Pause, Cancel |
| Paused | pause, neutral | "Paused at 42%" | grey | Resume, Cancel |
| Completed | check, success | size · "finished 3 min ago" | **hidden** | Open, Show in folder, Copy link, Remove |
| Failed | ✕, danger | short error ("Server returned 403") | red, at failed position | Retry, Details, Remove |

Rules:
- Row height 64px (comfortable) or 48px (compact view, single line).
- Rows are separated by a 1px divider, not individual cards with borders.
- Checkbox appears on hover or when at least one row is selected. Selection shows a bulk-action bar (Pause, Resume, Retry, Remove).
- Clicking the row opens a details panel (side drawer) with full URL, path, headers, log, and checksum.
- A progress bar at 100% must fill the full track. Clamp values: `Math.min(100, Math.max(0, pct))`.
- Times are relative ("3 min ago") with the absolute time in a tooltip. Use `Intl.RelativeTimeFormat` and `Intl.DateTimeFormat`.
- Sizes use binary units consistently (KiB, MiB, GiB) or decimal (KB, MB, GB) – pick one and use it everywhere.

### 4.5 Badges / status pills

- Height 20–22px, `--text-xs`, medium weight, `--radius-full`.
- Soft background + full-color text (e.g. `--color-success-soft` / `--color-success`).
- Optional leading dot or icon.

### 4.6 Progress

- Track: 6px high, `--color-bg-muted`, fully rounded.
- Fill: accent (active), grey (paused), danger (failed).
- Unknown total size: indeterminate shimmer animation.
- Use `role="progressbar"` with `aria-valuenow`, `aria-valuemin`, `aria-valuemax`, and `aria-label` = filename.

### 4.7 Banners (inline alerts)

- Full width of the content area, `--radius-lg`, soft status background, 1px border in a slightly stronger tone, icon on the left.
- Always actionable: a button that fixes the problem ("Set password") and, where it makes sense, a close button.
- Security warnings (like "no password set") can only be dismissed by fixing the problem.

### 4.8 Toasts

- Bottom right (bottom center on mobile), stacked, max 3 visible.
- Auto-hide after 4–6 s; errors stay until dismissed. Pause the timer on hover.
- Can include one action ("Undo", "Show").
- Use `role="status"` (info/success) or `role="alert"` (errors).
- Use them for events the user didn't directly trigger on screen: "ubuntu.iso finished", "3 transfers failed".
- Several of the same are one toast that counts them, not a stack.
- None lies over a dialog's buttons: while one is open, what happens elsewhere waits, and the dialog's own answers show at the top.

### 4.9 Dialogs

- Use for confirmations and short forms only. Long forms are pages or drawers.
- Width 440px (confirm) or 560px (form). Radius `--radius-lg`, `--shadow-lg`, dimmed backdrop.
- Title says what happens ("Remove 3 transfers?"), body explains consequences, buttons named by action ("Remove", not "OK"). The destructive option is the danger variant.
- Focus trap, close on `Esc`, return focus to the trigger after closing. Use a headless library for this (see §7).

### 4.10 Menus, popovers, tooltips

- Menus: `--radius-lg`, `--shadow-lg`, items 32px high with icon + label + shortcut hint on the right.
- Tooltips: dark background in both themes, `--text-xs`, delay ~400 ms, never contain the only copy of important information.

### 4.11 Empty, loading and error states

| State | Pattern |
|---|---|
| Empty list | Icon or simple illustration, one headline ("No transfers"), one sentence, the main action button. Per filter: "Nothing has failed. 🎉" |
| Loading (first load) | Skeleton rows that match the real row layout. No full-page spinner. |
| Loading (refresh) | Keep old data, show a thin progress line in the toolbar. |
| Error | Explain what happened in plain words + "Try again" button. Keep technical details behind "Show details". |
| Disconnected | Header pill turns amber/red ("Reconnecting…"), list stays visible but dimmed, actions disabled with tooltip explaining why. |

### 4.12 Command palette

- Opens with `Ctrl/⌘ + K`. Searches transfers, pages and actions ("New transfer", "Pause all", "Toggle dark mode").
- Arrow keys to move, `Enter` to run, `Esc` to close.

---

## 5. Icons

- Use one icon set: **Lucide** (`lucide-vue-next`) – clean outline style that fits this design.
- Sizes: 16px inline/in buttons, 18px navigation, 20px headers, 40–48px empty states.
- Stroke width consistent (default 2, or 1.75 for a lighter look) across the whole app.
- Icons inherit color via `currentColor`.
- Decorative icons get `aria-hidden="true"`; icon-only buttons need an `aria-label`.

---

## 6. Accessibility checklist

- [ ] All interactive elements reachable and usable with keyboard only, in a logical order.
- [ ] Visible focus ring (`:focus-visible`) on every interactive element.
- [ ] Contrast meets WCAG AA in both themes.
- [ ] Semantic HTML: `<nav>`, `<main>`, `<header>`, `<button>` for actions, `<a>` for navigation. No clickable `<div>`s.
- [ ] Form fields have real `<label>`s; errors linked via `aria-describedby`.
- [ ] Live updates (download finished/failed) announced through an `aria-live="polite"` region – but **don't** announce every progress tick.
- [ ] Respects `prefers-reduced-motion` and `prefers-color-scheme`.
- [ ] Works at 200% browser zoom without horizontal scrolling.
- [ ] Page `<title>` updates per route and can show progress ("(2) Naqel – 43%").

---

## 7. Vue.js implementation

### 7.1 Recommended stack

| Need | Recommendation |
|---|---|
| Framework | Vue 3 with `<script setup lang="ts">` and the Composition API |
| Build | Vite |
| Styling | CSS custom properties (tokens above) + either scoped CSS or Tailwind CSS mapped to the same tokens |
| Accessible primitives | **Reka UI** (formerly Radix Vue) – unstyled dialogs, menus, popovers, tooltips, checkboxes, with focus handling built in |
| Icons | `lucide-vue-next` |
| Utilities | **VueUse** – `useDark`, `useMagicKeys`, `useLocalStorage`, `useIntervalFn`, `useEventListener` |
| State | Pinia (download store, settings store, UI store) |
| Routing | Vue Router, one route per sidebar view (`/transfers`, …) |
| Lists | `@tanstack/vue-virtual` once lists can exceed a few hundred rows |

### 7.2 Folder structure

```
src/
  styles/
    tokens.css        # all design tokens
    base.css          # reset, body, typography defaults
  components/
    ui/               # BaseButton, BaseInput, BaseBadge, BaseProgress,
                      # BaseDialog, BaseMenu, BaseToast, BaseTooltip, EmptyState
    layout/           # AppHeader, AppSidebar, PageHeader, Toolbar
    transfers/        # TransferGroup, TransferRow, TransferLine, TransferDetails, NewTransferBar, NewTransferPanel
  composables/
    useTheme.ts
    useToasts.ts
    useShortcuts.ts
    useFormat.ts      # bytes, speed, relative time
  stores/
    transfers.ts
    settings.ts
  views/
```

### 7.3 Example: tokenized button

```vue
<!-- src/components/ui/BaseButton.vue -->
<script setup lang="ts">
withDefaults(defineProps<{
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger'
  size?: 'sm' | 'md' | 'lg'
  loading?: boolean
  disabled?: boolean
}>(), { variant: 'secondary', size: 'md' })
</script>

<template>
  <button
    class="btn"
    :class="[`btn--${variant}`, `btn--${size}`]"
    :disabled="disabled || loading"
    :aria-busy="loading || undefined"
  >
    <span v-if="loading" class="btn__spinner" aria-hidden="true" />
    <slot v-else name="icon" />
    <slot />
  </button>
</template>

<style scoped>
.btn {
  display: inline-flex; align-items: center; justify-content: center;
  gap: var(--space-2);
  height: 36px; padding: 0 var(--space-4);
  border-radius: var(--radius-md);
  border: 1px solid transparent;
  font: inherit; font-weight: var(--weight-medium);
  cursor: pointer;
  transition: background-color var(--duration-fast) var(--ease-out),
              transform var(--duration-fast) var(--ease-out);
}
.btn:active:not(:disabled) { transform: scale(0.98); }
.btn:focus-visible { outline: none; box-shadow: 0 0 0 3px var(--color-focus-ring); }
.btn:disabled { opacity: 0.5; cursor: not-allowed; }

.btn--sm { height: 32px; padding: 0 var(--space-3); }
.btn--lg { height: 44px; padding: 0 var(--space-5); }

.btn--primary   { background: var(--color-accent); color: var(--color-accent-text); }
.btn--primary:hover:not(:disabled) { background: var(--color-accent-hover); }
.btn--secondary { background: var(--color-bg); border-color: var(--color-border-strong); color: var(--color-text); }
.btn--secondary:hover:not(:disabled) { background: var(--color-bg-subtle); }
.btn--ghost     { background: transparent; color: var(--color-text-muted); }
.btn--ghost:hover:not(:disabled) { background: var(--color-bg-muted); color: var(--color-text); }
.btn--danger    { background: var(--color-danger); color: #fff; }

.btn__spinner {
  width: 14px; height: 14px; border-radius: 50%;
  border: 2px solid currentColor; border-right-color: transparent;
  animation: spin 0.7s linear infinite;
}
@keyframes spin { to { transform: rotate(360deg); } }
</style>
```

### 7.4 Example: theme switching

```ts
// src/composables/useTheme.ts
import { useDark, useToggle } from '@vueuse/core'

export function useTheme() {
  // Follows the OS by default, stores the user's choice in localStorage
  const isDark = useDark({
    attribute: 'data-theme',
    valueDark: 'dark',
    valueLight: 'light',
  })
  const toggle = useToggle(isDark)
  return { isDark, toggle }
}
```

### 7.5 Example: formatting helpers

```ts
// src/composables/useFormat.ts
const units = ['B', 'KB', 'MB', 'GB', 'TB']

export function formatBytes(n: number, digits = 1): string {
  if (!Number.isFinite(n) || n <= 0) return '0 B'
  const i = Math.min(units.length - 1, Math.floor(Math.log10(n) / 3))
  return `${(n / 1000 ** i).toFixed(i === 0 ? 0 : digits)} ${units[i]}`
}

export const formatSpeed = (bytesPerSec: number) => `${formatBytes(bytesPerSec)}/s`

const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })
export function formatRelative(date: Date): string {
  const sec = Math.round((date.getTime() - Date.now()) / 1000)
  const abs = Math.abs(sec)
  if (abs < 60) return rtf.format(sec, 'second')
  if (abs < 3600) return rtf.format(Math.round(sec / 60), 'minute')
  if (abs < 86400) return rtf.format(Math.round(sec / 3600), 'hour')
  return rtf.format(Math.round(sec / 86400), 'day')
}

export const clampPercent = (p: number) => Math.min(100, Math.max(0, p))
```

### 7.6 Example: keyboard shortcuts

```ts
// src/composables/useShortcuts.ts
import { useMagicKeys, whenever } from '@vueuse/core'
import { useActiveElement } from '@vueuse/core'
import { computed } from 'vue'

export function useShortcuts(actions: {
  openPalette: () => void
  newDownload: () => void
  focusSearch: () => void
}) {
  const keys = useMagicKeys()
  const active = useActiveElement()
  const typing = computed(() =>
    ['INPUT', 'TEXTAREA'].includes(active.value?.tagName ?? '') ||
    active.value?.isContentEditable)

  whenever(keys['Meta+K'], actions.openPalette)
  whenever(keys['Ctrl+K'], actions.openPalette)
  whenever(() => keys.n.value && !typing.value, actions.newDownload)
  whenever(() => keys['/'].value && !typing.value, actions.focusSearch)
}
```

### 7.7 Lists and transitions

```vue
<TransitionGroup name="row" tag="ul" class="transfer-list">
  <TransferRow v-for="job in jobs" :key="job.id" :job="job" />
</TransitionGroup>

<style>
.row-enter-from, .row-leave-to { opacity: 0; transform: translateY(-4px); }
.row-enter-active, .row-leave-active {
  transition: opacity var(--duration-base) var(--ease-out),
              transform var(--duration-base) var(--ease-out);
}
.row-move { transition: transform var(--duration-base) var(--ease-out); }
</style>
```

### 7.8 Performance for live updates

- Throttle progress updates to the UI to ~2–4 per second per download, even if the server sends more.
- Keep each row a separate component and pass only that download's data, so one update re-renders one row, not the list.
- Use `shallowRef` / `markRaw` for large arrays of raw server objects, and update items by id.
- Virtualize the list when it can contain hundreds of items.
- Pause polling or lower the rate when the tab is hidden (`useDocumentVisibility`).

---

## 8. Writing (microcopy)

The UI names things and actions; it doesn't explain how Naqel works. Write as a professional app does: short, standard, the same word for the same thing ([glossary](../glossary.md)).

- **Labels are names or actions,** not sentences: *Simultaneous transfers*, *Color mode*, *Create key*. Sentence case for everything ("New download", not "New Download").
- **A description only where the label can't stand alone,** in one short sentence, and never one that repeats the label or the title. A section, a field or a dialog has none by default.
- **Never how it works inside:** no API, contracts, engines' internals, addresses such as `location://`, headers, ids, "absolute", "subscribe" or "the catalog searches…". A user needs what to choose and what happens to them, not the mechanism; the docs explain the rest.
- **Standard terms:** *Built-in* for what comes with Naqel, *Enable* and *Disable* (and *Disabled*), *Default*, *System* and *Browser default*, *Create*, *Choose*, *Unlimited*. A field's empty value is its placeholder (*Unlimited*, *Default*), not a help line.
- **Empty states:** a title (*No failed transfers*), and a description only when it offers something to do.
- **Buttons say what they do:** *Set password*, *Remove from list*, *Clear filters*. *Done* only closes a dialog.
- **Errors say what happened and what to do,** in a few words: *Incorrect password*, *Enter a name*, *Enter a full link, such as https://…*. Field errors start with a verb (*Enter*, *Choose*, *Use*); technical details, such as versions, go behind *Details*.
- **Confirmations say the consequence,** once: "Files are kept unless you delete them.", "Apps using this key lose access immediately."
- Keep numbers consistent: "2 MB of 5.8 GB", "12.4 MB/s", "6 min left".

---

## 9. Naqel-specific to-do list

1. Add a **"+ New download"** primary button and a paste/drag-and-drop URL field.
2. Rebuild the download row per §4.4: file icon, meta line, state-dependent progress, hover actions, details drawer.
3. Hide the progress bar for completed items and fix the bar not filling at 100%.
4. Unify accent: selected nav item and progress bar use the same token.
5. Add icons to the sidebar, move Settings and the collapse control to the bottom, color Failed/Active counts.
6. Add a toolbar: search, sort, compact/comfortable toggle, bulk-action bar on selection.
7. Make the password banner actionable ("Set password" → settings field).
8. Header: show live total speed and active count next to the connection pill.
9. Add dark mode via tokens + `useDark`.
10. Add toasts for completed and failed transfers and a `Ctrl/⌘ + K` command palette.
11. Add empty, skeleton, error and disconnected states for every list view.
12. Run the accessibility checklist (§6) before release.

---

## 10. Review checklist for every new screen

- [ ] Is there one clear main action?
- [ ] Only tokens used (no hard-coded colors, sizes, shadows)?
- [ ] Looks right in light **and** dark mode?
- [ ] Empty, loading, error states designed?
- [ ] Works with keyboard only, focus visible?
- [ ] Does it use its width, with no fields or sections stacked that would fit beside each other?
- [ ] Works at 375px width?
- [ ] Mirrors right to left: sides by start and end, links and paths kept whole?
- [ ] Numbers use tabular figures and consistent units?
- [ ] Copy is short, specific, sentence case?
