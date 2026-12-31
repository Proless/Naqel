# UI design guide

How Naqel's UI looks, behaves and speaks. There is one UI, the web UI in `src/Server/Naqel.Web`: the server shows it in a browser, the desktop app in its window. How its code is written is in the [coding guide](coding.md#typescript-and-vue).

## Principles

1. **Transfers come first.** Naqel moves data from a source to a destination, and download, upload, copy and move are types of that. A page, a word or an icon never speaks of downloads where the others are meant too.
2. **What needs the user is on top,** then what's moving, what waits, and what's done.
3. **Colour has a meaning.** One accent for what can be done and what's moving, and status colours only for a status, always with a word or an icon beside them.
4. **Few words.** The UI names things and actions. It doesn't explain how Naqel works.
5. **It works with five transfers and with five thousand.**
6. **Light and dark, both writing directions, a phone and the keyboard are part of done.**

## Tokens

Every colour, size, duration and shadow is a CSS variable in `src/styles/tokens.css`, and components use only those, as `var(--…)`. If none fits, add one there rather than a value in a component. `npm run check` fails on a value written in a component, and `styles/tokens.test.ts` on a colour missing in dark, on text that can't be read on its background, and on a token nobody uses.

| Tokens | For |
|---|---|
| `--color-surface-page`, `-side`, `-raised`, `-strip`, `-muted` | the page, the side bar, a sheet, a sheet's heading, and what's under the pointer |
| `--color-text`, `-muted`, `-subtle` | names, what's said about them, and placeholders |
| `--color-border`, `-strong`, `-field`, `--color-divider` | the edge of a sheet, a button and a field, and the line between rows |
| `--color-accent`, `-hover`, `-strong`, `-soft`, `--color-on-accent` | the accent, petrol: a fill, under the pointer, as text, behind what's selected, and text on it |
| `--color-success`, `-warning`, `-danger`, `-info` | a status; most have a `-soft` one for behind it |
| `--color-moving`, `--color-track` | progress, and the track it runs on |
| `--text-2xl`, `-lg`, `-base`, `-md`, `-sm`, `-xs` | a page's title, a sheet's title, a thing's name, text, controls, and the least |
| `--space-1` to `--space-8` | steps of 4px: up to 12px inside a component, 16px between what belongs together, 24px between sheets |
| `--radius-md`, `--radius-lg`, `--radius-full` | buttons and fields, sheets and dialogs, pills |
| `--duration-…`, `--ease-…` | motion, which is short, explains a change, and stops where the system asks for less of it |

Titles are in Funnel Display, text in Funnel Sans, and Arabic in Readex Pro. All come with Naqel.

## Layout

- **From 1024px** a side bar has the sections, and the page is beside it, at most 1180px wide. A transfer's details are a third column from 1280px, and lie over the page below that.
- **Below 1024px** the sections are a bar at the bottom, five at most, and the rest is under *More*. Nothing scrolls sideways at 375px.
- **A page** starts with its title and its actions (`PageHeader`). All it holds is on sheets (`PageSheet`), whose heading has a title, a count and the sheet's own actions.
- **What's on a sheet goes by the sheet's width,** not the window's (`@container sheet`).
- **A dialog** is for a decision or a short form. What takes longer, such as *New transfer*, is a panel in the page that stays while another page is open.
- **A new section** is added in `composables/useSections.ts`, which every layout draws.

### Right to left

In Arabic the whole layout is mirrored.

- **Sides are the start and the end of a line,** never left and right: `margin-inline-start`, `text-align: end`. `npm run check` fails on the others.
- **An icon that points along the line is mirrored** (`rtl:-scale-x-100`), such as an arrow. One that shows a thing isn't, such as play or a clock.
- **Links, paths and names keep their own direction:** in a template they're in a `<bdi>` around the text alone, and a field for them has `dir="auto"`.

## Components

They're Nuxt UI's, themed by the tokens in `styles/theme.ts`. For buttons and dialogs use ours, which `common/roles.test.ts` checks, so the same role looks the same everywhere.

**`AppButton`**, by its `kind`:

| Kind | For |
|---|---|
| `primary` | the one main action of a page, a form or a dialog |
| `secondary` | any other action |
| `quiet` | the actions in a row or a heading |
| `attention` | what the user is needed for, such as *Retry* |
| `danger`, `danger-quiet` | what deletes: in the dialog that asks, and where that's opened from |
| `link`, `accent-link` | a name that opens something, and an action inside text |

**`AppDialog`**, by its `size`: `sm` for a question, `md` for a short form, `lg` for a form of two columns, `xl` for two panes.

- **A button says what it does,** *Remove 3 transfers* rather than *OK*. One with only an icon has an `aria-label`.
- **A dialog's title says what happens,** its text what follows from it, once. The button that does it is at the end, *Cancel* before it. *Escape* closes it.
- **Ask only before what can't be undone.** Otherwise do it, and offer *Undo*.

### Forms

- **Fields stand beside each other** where there's room, and below each other where there isn't. `FieldGroup` does both: `layout="rows"` for a page of settings, `layout="grid"` for a dialog.
- **A choice of two to four** that need a word of explanation is shown whole, not in a menu.
- **What's wrong is said below the field,** once it's left or the form is sent, and starts with what to do: *Enter a name*.
- **What's missing can be made on the spot:** a choice of a location ends with *New location…*.
- **A switch or a choice takes effect at once;** fields have one *Save*.

### Lists

- **Things that are compared are rows** (`ItemList`, `ItemRow`), with what's compared at their ends.
- **A row that leads somewhere** does so from anywhere on it, and has an arrow at its end.
- **A long list draws only what's in view,** and nothing in it goes through every transfer for each transfer.
- **A long name loses its middle,** so a file keeps its extension, and shows whole as a title.

### What a page shows when there's nothing to show

| State | What shows |
|---|---|
| Empty | an icon and what isn't there: *The trash is empty* |
| Nothing found | what nothing was found for, and *Clear filters* |
| Loading for the first time | rows in grey, as high as the real ones; later the old content stays until the new comes |
| Failed | what happened, in plain words, with *Try again* |

A status is a word with a dot or an icon (`StatusMarker`). What stays true until something's done is a banner on the page. What just happened is a toast, and one about a failure stays until it's dismissed.

Icons are Lucide's (`i-lucide-*`). One icon means one thing everywhere. The logo is in `src/assets/logo.svg` and drawn again in the desktop app's `AppIcon.cs`, so a change to one is a change to both.

## Accessibility

- Everything can be reached and used with the keyboard, in the order it's read, and the focus is always seen.
- Text has a contrast of 4.5:1 with what's behind it; large text, and what must be seen to be used, 3:1.
- Elements say what they are: `<button>` for an action, `<a>` for what leads somewhere, one `<h1>` on a page and headings in order.
- Every field has a label, and its error belongs to it.
- What can be touched is at least 36px high, or has room around it.
- It works at 200% zoom.

## Words

- **Sentence case, and short:** *New transfer*, not *New Transfer*. A label is a name or an action, not a sentence.
- **A description only where the label can't stand alone,** in one short sentence that doesn't repeat it.
- **Plain and neutral,** as in other software. Say what an option does or what happened, and don't have Naqel speak like a person:

  | Not | But |
  |---|---|
  | *It takes only the links it knows; the others aren't added, saying why.* | *Accepts supported links only. Other links are not added.* |
  | *soon isn't a time in the video, such as 1:30* | *“soon” isn't a valid time. Example: 1:30* |
  | *At most*, *Since*, *Leave out* | *Maximum videos*, *Published since*, *Exclude* |

- **Nothing about how it works inside:** no ids, no API, no headers.
- **An error says what happened and what to do:** *Incorrect password*, *Enter a full link, such as https://…*
- **Numbers** are written by the language's own rules, and sizes are decimal: *2 MB of 5.8 GB*, *12.4 MB/s*.
- **Every text is a message in all three catalogs** (`src/locales`): English, Arabic and German, the last with *Sie* and with infinitives on buttons. Use each language's own usual word rather than translating word for word.

### One word for each thing

The same thing has the same word everywhere, in the UI, its errors and the documentation. The code uses the same words, and has its own names for a few. `src/locales/catalog.test.ts` has the words that are never used, and fails on them.

| Word | Means | Not | In code | Arabic | German |
|---|---|---|---|---|---|
| transfer | moving data from a source to a destination, one file or many | job, task | `TransferInfo` | نقل | Übertragung |
| source | what a transfer reads: a link, something in a location, or files of the user's device | origin | `Reference` | مصدر | Quelle |
| destination | where a transfer goes: a location, a folder in it, or a link | target | `Destination` | وجهة | Ziel |
| download | a transfer from a link to a location | fetch | `'download'` | تنزيل | Download |
| upload | a transfer from a location or a file to a link, or from the user's device | send | `'upload'` | رفع | Upload |
| copy, move | a transfer between locations that keeps the original, or deletes it | duplicate | `'copy'`, `'move'` | نسخ، نقل | Kopie, Verschieben |
| type | which of these four a transfer is | direction | `typeOf()` | النوع | Typ |
| location | a place to save to and read from: a folder, or a service's storage | storage location, drive | `LocationInfo` | موقع | Speicherort |
| folder | a folder | directory | | مجلد | Ordner |
| link | an address on the web or of another service, such as `https:` or `magnet:`, as a source or a destination | URL, address | | رابط | Link |
| engine | what moves a transfer's bytes | backend | `ITransferEngine` | محرّك | Engine |
| plugin | what adds protocols, sites, services or engines | extension, add-on | `PluginInfo` | إضافة | Plugin |
| prompt | what a plugin asks the user | question | `PromptRequest` | مطالبة | Eingabeaufforderung |
| label | a word a transfer is tagged with | tag, category | `Labels` | وسم | Label |
| *Needs attention*, *In progress*, *Queue*, *Completed* | the four groups of transfers | *Finished*, *Active* | `Group` | يحتاج إلى انتباه، قيد التنفيذ، قائمة الانتظار، مكتمل | Handlungsbedarf, In Bearbeitung, Warteschlange, Abgeschlossen |
| pause, resume, retry | stop for now, go on, try a failed one again | stop, restart | `PauseAsync`, `ResumeAsync` | إيقاف مؤقت، استئناف، إعادة المحاولة | Pausieren, Fortsetzen, Erneut versuchen |
| remove | take off the list, leaving the files | clear | `RemoveAsync` | إزالة | Entfernen |
| delete | throw away the files | erase | `deleteData` | حذف | Löschen |
| sign in, sign out | start and end using a service or a server | log in, log out | `SignInAsync` | تسجيل الدخول، تسجيل الخروج | Anmelden, Abmelden |

A new word goes into this table when it stands for a new kind of thing.

## Before a page is done

- [ ] There's one clear main action.
- [ ] Empty, loading and failed look as intended.
- [ ] It's right in light and in dark, and at 375px.
- [ ] It's right in Arabic, and German's longer words fit.
- [ ] It works with the keyboard alone.
- [ ] It works with one thing and with thousands.
- [ ] Every word is short, and the one the table above has.
- [ ] It's in `e2e/accessibility.spec.ts`.
