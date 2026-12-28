# UI design guide

How Naqel's web UI looks and behaves, and why, for anyone changing it. It's the UI of the server and of the desktop app. What it does is in the [requirements](../requirements/srs.md), how it's built in [the architecture](../architecture/app.md#610-the-web-ui-in-naqelweb) and [its CLAUDE.md](../../src/Server/Naqel.Web/CLAUDE.md), and the words it uses in the [glossary](../glossary.md).

![The transfers' page: the side bar with the locations and their free space, the bar a new transfer starts from, and the transfers in four groups](images/transfers-light.webp)

![The same page in dark](images/transfers-dark.webp)

## 1. Principles

1. **It's about transfers.** The main page, its words and its icons never speak of downloads alone: each transfer shows whether it's a download, an upload, a copy or a move, where it's from and where it goes.
2. **What needs the user comes first.** Then what's moving, what waits, and last what's over. Each has as much room as it's looked at: a running transfer shows its speed large, a completed one is a line.
3. **Colour means something.** One accent for what can be done and what's moving, and status colours only for status, always with a word or an icon beside them. Nothing is coloured to look nice.
4. **Sections can be told apart.** Raised sheets on a tinted page, each with a heading strip, rather than one white surface with lines, and rather than heavy bands and strong contrasts.
5. **It says what's asked for, in few words.** The UI names things and actions; it doesn't explain how Naqel works.
6. **Long lists stay usable.** Everything works with five transfers and with five thousand.
7. **Light and dark, both directions of writing, a phone and the keyboard are part of done,** not something for later.

## 2. Tokens

Every value the UI is drawn with is a CSS custom property in `src/Server/Naqel.Web/src/styles/tokens.css`, and only there; components use `var(--…)`. Its values aren't repeated here, so they can't differ.

- Stylelint, in `npm run check`, fails on a colour, a length or a duration written in a component.
- `styles/tokens.test.ts` fails when a colour is missing in dark, when text isn't legible on what it lies on, in both schemes, and when nothing uses a token. A new pair of a text colour and a surface goes into it.
- Nuxt UI's own variables (`--ui-*`) are set from the tokens at the end of the file. What they don't cover, such as a control's height, a field's edge or a dialog's shadow, is in `styles/theme.ts`.

### Colour

| Tokens | For |
|---|---|
| `--color-surface-page`, `-side`, `-raised`, `-strip`, `-muted` | the page, the side bar, a sheet, a sheet's heading strip, and what's muted, such as a button under the pointer |
| `--color-border`, `-strong`, `-field`, `--color-divider` | a sheet's edge, a button's, a field's, and the line between rows |
| `--color-text`, `-muted`, `-subtle` | names and what's read, what's said about them, and placeholders |
| `--color-accent`, `-hover`, `-strong`, `-soft`, `--color-on-accent` | the one accent, petrol: as a fill, under the pointer, as text, behind what's selected, and text on it |
| `--color-moving`, `--color-track` | progress and its track |
| `--color-success`, `-warning`, `-danger`, `-info`, each with `-soft` | status, and behind it |
| `--color-danger-strip`, `-accent-strip`, `-info-strip` | a heading strip in the tint of what's below it |

- **In dark, what's raised is lighter than the page,** and shadows count for less. There's no pure black and no pure white text.
- **A field's edge is stronger than a button's or a sheet's,** and so is that of a switch, a box or a choice that's off, so it's seen without being on (3:1).
- **Danger is a burnt orange, not a red,** used for what needs attention and what deletes. A plain button beside it is always there to leave things as they are.

### Type

*Funnel Display* for titles, *Funnel Sans* for everything else, and *Readex Pro* for Arabic in both. They come with the UI, as Naqel asks nothing of a font service. Figures are all as wide as each other, so numbers that change don't jump.

| Token | Size | For |
|---|---|---|
| `--text-2xl` | 26px | a page's title |
| `--text-lg` | 18px | a sheet's title, a dialog's, a running transfer's speed |
| `--text-base` | 16px | the name of a thing in a list |
| `--text-md` | 15px | text |
| `--text-sm` | 14px | buttons, fields, and what's said about something |
| `--text-xs` | 13px | the least: a count, a unit |

What matters more is bolder and darker before it's bigger. On a phone, fields have at least 16px, so the browser doesn't zoom in on them.

### Space, corners and shadows

- **Space** goes by 4px (`--space-1` to `--space-8`): 4 to 12 inside a component, 12 to 16 between what belongs together, 16 to 24 between sheets.
- **Corners:** 8px for buttons and fields, 12px for sheets and dialogs, round for pills and dots.
- **Shadows:** a faint one under a sheet or a button, one large one under what's over the page.

### Motion

Motion explains a change, and is short (120 to 260 ms). A page's parts settle in one after another as it opens, once; after that only what changes moves: progress, a dot that pulses while something goes on, a menu, a dialog. With `prefers-reduced-motion`, all of it stops.

## 3. Layout

```
┌───────────┬──────────────────────────────────────────────┬──────────────┐
│ Naqel     │ Transfers                                    │ (a transfer's│
│           │ ┌ From ─────── → To ────── [New transfer] ┐  │  details,    │
│ Transfers │ └─────────────────────────────────────────┘  │  from 1280px)│
│ Search …  │ ┌ Needs attention 2 ──────────────────────┐  │              │
│           │ │ a row, and what to do about it          │  │              │
│ Locations │ └─────────────────────────────────────────┘  │              │
│ downloads │ ┌ In progress 3 ──── graph 12.4 MB/s ─────┐  │              │
│ nas       │ │ …                                       │  │              │
│           │ └─────────────────────────────────────────┘  │              │
│ Settings  │                                              │              │
│ Connected │                                              │              │
└───────────┴──────────────────────────────────────────────┴──────────────┘
```

- **The side bar,** 248px wide: the logo, *Transfers* with how many aren't completed, the plugins' pages, *Locations*, and at the foot *Settings*, *About*, the connection, light or dark, and signing out. The page that's open is raised, white on the side bar's grey. It doesn't fold.
- **A section** has an icon and leads to a page. What's on its page and has a page of its own is listed below it, set in along a line, as each location with its free space and how full it is; a plus beside the section adds one more. A new section with things of its own is drawn the same way, never as a heading that happens to be a link.
- **Below 1024px** a bar at the bottom has the sections, five at most, and the rest under *More*. There's no drawer: every section is one tap away. The settings' menu is then a page of its own, with what the side bar has at its foot.
- **The page's header** is its title, a line about it and its actions at the end. On a phone it's a bar at the top with the logo, or the way back to the page it belongs to; actions that would squeeze the title go below it.
- **A sheet** (`PageSheet`) has everything a page holds. Its strip has its title, how many it holds, what it's about and its actions; the button that adds to a list is in that list's strip. A sheet the page's title says enough about has no strip.
- **A sheet's content goes by the sheet's width,** not the window's (`@container sheet`), as the details beside it take some of it.
- **Pages** are at most 1180px wide.

### What opens over the page

- **A dialog** is for a form or a decision that's soon over. What takes a while to put together, such as a new transfer, is a panel in the page, with an accent edge: it stays as it was while another page is open, only its own buttons close it, and the one that finishes it stays in sight at its foot.
- **A transfer's details** are beside the list from 1280px, and over it, from the end, below that.
- **Whatever opens lies over all of the page,** the bar at the bottom of a phone too (`#app` is a stacking context of its own).

### Right to left

In a language written right to left, such as Arabic, the whole layout mirrors (`<html dir="rtl">`, set with the language): the side bar on the right, a row's actions at its left, progress filling from the right.

- **Sides are the start and the end of a line,** never left and right: `margin-inline-start`, `padding-inline`, `inset-inline-end`, `border-inline-start`, `text-align: start`. Stylelint fails on `margin-left`, `left`, `text-align: right` and the like.
- **A Nuxt UI component that takes a side** gets it from the language's direction (`useLanguage().dir`), such as a slideover.
- **Icons that point the way a line reads mirror** (`rtl:-scale-x-100`): an arrow, a chevron, one through a door (`log-in`, `log-out`). Those that show a thing in the world don't: a download's arrow, play, a clock.
- **Data keeps its own direction:** a link, a path or a name inside a line of the UI's words is isolated, so `location://downloads/` doesn't come out as `/location://downloads`. A message's text arguments are isolated for you; text in a template is in a `<bdi>`, and parts of a line joined by hand use `joinParts(...)` from `src/i18n`.
- **A `<bdi>` is only around the text,** never a box itself, with no class on it (`roles.test.ts`): a box's start would be its text's, and an English name in an Arabic list would lie at the wrong end of its row. One that's shortened when there's no room is a box as wide as its text, with `dir="auto"`, so it loses its end and not its start.
- **A field for data** (links, names, keys, searches) is `dir="auto"`.
- **Vue's `:global()`** makes the whole selector global and drops what follows it, so `:global([dir='rtl']) .row` is `[dir='rtl']` alone; write `[dir='rtl'] .row`, whose scope goes on `.row` only. Stylelint fails on `:global`.

## 4. Components

They're Nuxt UI's, themed by the tokens. Buttons and dialogs are chosen by what they're for, so the same role looks the same everywhere; `roles.test.ts` fails on Nuxt UI's own used directly.

### Buttons

`AppButton`, by its `kind`:

| Kind | For |
|---|---|
| `primary` | the one main action of a page, a sheet's form or a dialog: *New transfer*, *Save* |
| `secondary` | any other, with an edge: *Add source*, *Test* |
| `quiet` | the actions of a row or a strip, without an edge until the pointer is on it: a pencil, *Pause all* |
| `attention` | what the user is needed for: *Retry*, *Respond*, *Set password* |
| `danger`, `danger-quiet` | what deletes: in the dialog that asks, and where that's opened from |
| `link`, `accent-link` | a name that opens something, and an action inside text |

- They say what they do (*Remove 3 transfers*, not *OK*). One that's busy shows it, can't be pressed twice, and has the focus again after.
- One with only an icon has an `aria-label`, and a title where the icon alone doesn't say it.

### Dialogs

`AppDialog`, by its `size`: `sm` for a prompt or a confirmation, `md` for a short form, `lg` (672px) for a form of two columns, `xl` (896px) for two panes or a catalog. On a phone it takes nearly the screen's width. One that opens lies over whatever was open before, such as a transfer's details: `useOpenDialog` gives the key that has it drawn anew, which a slideover used directly needs too.

- The title says what happens (*Delete notes.txt permanently?*), the text what follows from it, once. The button that does it is at the end, *Cancel* before it.
- *Escape* closes it, and the focus goes back to where it was.
- What can be undone isn't asked about: deleting a file moves it to the trash, and its notice has *Undo*.

### Forms

Forms use the width there is, rather than one field below another, and become one column where there's no room.

- **A page's settings** are rows with a line between them: the label and what it's about on one side, the control on the other (`FieldGroup layout="rows"`).
- **A dialog's fields** are a grid of two, with what belongs together beside each other, such as a server and its port. A field of several lines, or one left over, takes the whole width. Labels beside each other end on one line, so the controls stand on one too, however long a label is in a language: `FieldGroup` sees to it, and `.fields-beside` (`base.css`) in a grid of its own.
- **Buttons in a line of their own** keep their places whatever their words: try it with German's longest. What there's no room for becomes an icon with a name, by the width of what it's in, rather than wrapping.
- **A thing's options in a list** are a line of chips, each a small control with its name in it, such as a video's quality in its row of *New transfer*.
- **A choice of two to four, each with something to say about it,** is shown whole, not behind a menu: *If the file exists*, *Color mode*.
- **What's wrong with a field** is said below it, once it's left or the form is sent, and starts with what to do: *Enter a name*.
- **A choice ends with making what's missing,** such as *New location…*, so nobody has to leave the form for it.

### Lists

- **Things that are compared are rows,** with a line between them: transfers, files, locations, plugins. What's picked from, such as the plugins available, may be cards beside each other.
- **What's compared down a list is a column** at the rows' ends, such as a file's size or how much room a location has. On a phone it goes below the name.
- **A row that leads somewhere** has an arrow at its end and leads there from anywhere on it that isn't a button, rather than from a button in words.
- **The settings' short lists,** such as the rules or the API keys, are `SmallRow`s flush on their sheet.
- **A table** (`ViewTable`, `TransferTable`) where the sheet has room for its columns, numbers at the end of their cells; on a phone each row is a few lines.
- **Names too long for their place** lose their middle, so a file keeps its extension, and show whole as a title.

### Progress

- A bar is accent while it moves, grey while it's paused and danger where it failed. A completed transfer has none.
- A running transfer's bar is its real parts, each as wide as the part is big. One whose size nobody knows moves without a share.
- How much of a location is taken is a bar too, thinner and in grey, as nothing moves there; its words are beside it.

### Status

A state is its word, with a dot or an icon in the colour of its status (`StatusMarker`), never the colour alone. *Connected*, a plugin's *Running* and a transfer's *Paused* are said the same way.

### Notices

- **On the page:** a banner in a soft status colour with an icon, for what stays true until something's done, with the button that does it. *This server has no password* is one line above every page, and goes only with a password.
- **Over the page:** toasts, for what ended or was done elsewhere, with one action at most (*Show*, *Undo*). Several of the same are one that counts them. Those that failed stay until they're dismissed. None lies over a dialog's buttons: while one is open, they're at the top, or wait.

### Empty, loading and wrong

| State | What shows |
|---|---|
| Nothing there | An icon, what isn't there (*The trash is empty*), and a sentence only where it helps. The button that adds something is where it always is |
| Nothing found | What nothing was found for, and *Clear filters* |
| Loading for the first time | Rows in grey, as high as the real ones. Later the old content stays while the new comes |
| It failed | What happened, in plain words, with *Try again* |
| No connection | *Reconnecting…* where *Connected* was; what's shown stays |

### Icons

Lucide's, through Nuxt UI (`i-lucide-*`), bundled. One icon means one thing everywhere, such as a transfer's three types or a plugin's category. One beside a word is hidden from screen readers.

### The logo

Three transfers filling up, on a petrol tile: `src/assets/logo.svg`, also the browser tab's icon. The desktop app draws the same for its window and tray (`AppIcon.cs`), so a change to one is a change to both.

## 5. The pages

### Transfers

- **The bar at the top** is where a new transfer starts: *From* something *To* somewhere. On a phone it's a button above the bar at the bottom.
- **The groups** are the transfers by what they need: *Needs attention* in danger's tint, *In progress* in the accent's, *Queue* in blue, and *Completed* plain. One without any transfers isn't shown. Each has its first few rows and *Show all*, and in its strip what can be done with all of them.
- **The rows** are of three kinds:

| Row | For | What stands out |
|---|---|---|
| `AttentionRow` | one that waits for a response or failed | why, in words, and the button for it. Three or more that failed alike are one (`AlikeRow`) |
| `TransferRow` | one in progress | its speed, and its parts as its progress. From the sixth on they're lines |
| `TransferLine` | one that waits or is over | its name; a small bar only where it's paused partway |

- **What a row has no room for** goes as its sheet gets narrower: the size first, then where from and to. On a phone what's left is below the name.
- **The speed's graph** is one line over the last five minutes, now at its end, without axes, as the speed beside it is its scale; the pointer reads any moment of it.
- **The order of the queue can't be changed by hand.** That's decided, not missing.

**A group by itself** is a table with a line for each transfer, and draws only the rows in view, so its columns are as wide as they say, whatever is in them. Selecting some turns its heading into *3 selected* with what can be done with those, and it stays at the top of the window.

**Without any transfers** the page is one sheet: *No transfers yet*, the bar a new one starts from, and what each type goes from and to.

### A transfer's details

Its name and what can be done with it in the tint of its group, then its progress, *Overview*, *Limits* and *Labels*, and the tabs its engine brings, such as a torrent's *Peers*. Facts are a grid of a small term over its value.

### New transfer

The links and files on one side, a row each with what it is, its type and its size, and where they go and how on the other. What decides whether something is a download, an upload or a copy is where it's from and where it goes, and nobody has to choose it; only files of a location that go to one have a choice, *Copy* or *Move*. At the foot is how many transfers it makes, how much they are and what that leaves free. What couldn't be added stays, saying why.

### Locations

A row for each, with its room, leading to its files: one sheet with the folder's path in its strip, folders first, and what can be done with those selected in the strip's place.

### A plugin's page

Data the UI draws, on one sheet ([plugin views](../../src/Plugins/README.md)): a form with its buttons beside its fields where there's room, and a table with buttons at the rows' ends. Enter in a field presses the first primary button. A plugin has no look of its own.

### Settings

A menu beside its pages. A page is sheets of settings that belong together; those with fields have one *Save*, those with a choice or a switch take effect at once. Plugins are listed by category, and a plugin's row leads to its settings.

## 6. Accessibility

`e2e/accessibility.spec.ts` has axe look at every page and each kind of dialog, wide in light and on a phone in dark, so a new one is added there. It finds missing names, weak contrast and headings out of order, but not whether a page makes sense with the keyboard or read aloud; that's for whoever changes it.

- [ ] Everything can be reached and used with the keyboard alone, in the order it's read, and the focus is always seen.
- [ ] Text has a contrast of 4.5:1, large text and what has to be seen to be used 3:1, in light and dark.
- [ ] What it is says so: `<nav>`, `<main>`, `<button>` for actions, `<a>` for what leads somewhere, one `<h1>` on each page and headings in order.
- [ ] Every field has a label, and what's wrong with it belongs to it.
- [ ] A transfer that ends is announced; its progress isn't.
- [ ] It works at 200% zoom and at 375px without scrolling sideways.
- [ ] What can be touched is at least 36px high, or has room around it.

## 7. Speed

- Progress comes at most a few times a second, and events that come together are drawn once.
- Each row draws itself from its own transfer, so one that changes doesn't draw the list.
- Nothing goes through all transfers for each of them. A list that may have thousands draws only what's in view.
- The libraries should stay under 200 KB as sent to the browser, with Brotli (NFR-PRF-02): look at the `.br` files in the image's `/app/wwwroot/assets` before adding one, as `npm run build` says the size with gzip, about a quarter more.

## 8. Writing

Short, standard, and the same word for the same thing ([glossary](../glossary.md)).

- **Labels are names or actions,** not sentences: *Simultaneous transfers*, *Color mode*, *Create key*. Sentence case everywhere: *New transfer*, not *New Transfer*.
- **A description only where the label can't stand alone,** in one short sentence, and never one that repeats the label. A section, a field or a dialog has none by default.
- **Professional and neutral, as in other software:** say what an option does or what happened, in a full, plain sentence or the usual term, never as if talking to someone, and never have Naqel, a link or an engine act like a person.

  | Not | But |
  |---|---|
  | *It takes only the links it knows; the others aren't added, saying why.* | *Accepts supported links only. Other links are not added.* |
  | *No rules yet: every transfer goes to the default location unless you choose another.* | *No rules. All transfers are saved to the default location unless another is selected.* |
  | *soon isn't a time in the video, such as 1:30* | *“soon” isn't a valid time. Example: 1:30* |
  | *At most*, *Since*, *Leave out* | *Maximum videos*, *Published since*, *Exclude* |

  The same goes for plugins' texts, errors, German and Arabic: use each language's own standard terms, not a translation word for word.
- **Never how it works inside:** no API, contracts, addresses such as `location://`, headers or ids. Someone using Naqel needs what to choose and what happens then; the docs explain the rest.
- **Standard terms:** *Built-in*, *Enable* and *Disable*, *Default*, *System*, *Create*, *Choose*, *Unlimited*. A field's empty value is its placeholder (*Unlimited*), not a line of help.
- **Errors say what happened and what to do,** in a few words: *Incorrect password*, *Enter a full link, such as https://…*.
- **Confirmations say what follows,** once: *Files are kept unless you delete them.*
- **Sizes are decimal** (KB, MB, GB, dividing by 1000), and numbers are written one way: *2 MB of 5.8 GB*, *12.4 MB/s*, *6 min left*.
- **Three languages:** no text is written in a component, and each new one is in all three catalogs.

## 9. Checklist for a new page

- [ ] Is there one clear main action?
- [ ] Only tokens, no values of its own?
- [ ] Right in light and in dark?
- [ ] Are empty, loading and failed designed?
- [ ] Usable with the keyboard alone, the focus seen?
- [ ] Is it in `accessibility.spec.ts`?
- [ ] Does it use its width, with nothing stacked that would fit beside each other?
- [ ] Right at 375px, with what matters in sight?
- [ ] Right in Arabic: sides by start and end, names at their row's start, links and paths whole?
- [ ] Does German's length fit?
- [ ] Right with one thing and with thousands?
- [ ] Is every word short, specific and the glossary's?
