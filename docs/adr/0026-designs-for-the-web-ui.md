# 0026. The web UI has designs to choose from, each in light and dark, built from tokens and CSS on shared components

- **Status:** Accepted
- **Date:** 2026-12-12
- **Requirements:** FR-WEB-08, FR-WEB-15

## Context

The web UI has one look, the Kufic ledger ([ADR-0025](0025-kufic-ledger-look-for-the-web-ui.md)), and light or dark within it. Naqel should offer several designs, the Kufic ledger being one of them, and each has to work in light and in dark. A design is more than colours: the Kufic ledger is parchment and lapis, but also a star-shaped seal for a transfer's state, a ledger's margin, a progress line with a nib, and a girih pattern in the frame.

Today the look is in the components themselves:

- `tokens.css` is the Kufic ledger. General roles (text, borders, spacing) sit beside its own ideas (`--color-spine`, `--girih`, `--khatam`, `--margin-width`), and components use those names directly.
- Components draw the ledger: `TransferRow.vue` has the seal, the nib and the ledger's grid in 245 lines of styles, `TransferList.vue` the margin, `AppShell.vue` the spine in 262 lines, and their comments speak of the ledger.
- Nuxt UI is set up again where it's used: 118 buttons, each choosing its own variant, 16 dialogs, each with its own width, and 19 one-off `:ui` overrides; and 67 pixel values in components' styles, against the rule that every value is a token.
- Light and dark is the class `dark` on `<html>`, kept in each browser.

Other apps theme in three ways:

1. **Tokens only:** every theme is a set of values on the same components, as GitHub's Primer (light, dark, dimmed, high contrast), VS Code's colour themes, Radix Themes and Ant Design. Nothing breaks, but themes differ only in colour, fonts and radius; the Kufic ledger couldn't be one.
2. **Tokens and CSS against stable hooks:** a theme sets the values and styles parts the app promises to keep, as Obsidian's themes (classes and variables) and Web Awesome's (`::part()`). Themes can differ a lot, in shapes, ornaments and spacing, while the markup and behaviour stay shared; the hooks become a contract.
3. **Templates or components replaced:** as WordPress's themes, Discourse's template overrides and Material UI's component overrides. The most freedom, but every theme repeats the UI, and Discourse's overrides break whenever the app changes.

Nuxt UI's settings for its components (variants, slots' classes) are given to its Vite plugin, so they're fixed when the UI is built and can't change with a design chosen while it runs. It marks its components' parts with `data-slot`, which CSS can reach at any time. The web UI can't run a plugin's code ([ADR-0024](0024-a-page-per-engine-with-facts-as-data.md)), but a plugin could hand it data.

## Decision

Designs follow the second way, with a short, named list of the third.

- **Two choices:** a *design* (the Kufic ledger, and others) and its *scheme* (light, dark, or as the system is). Every design has both schemes.
- **A token contract:** tokens are named by their role, not by a design's ideas: surfaces (`--surface-page`, `--surface-raised`), text, borders, the accent and status colours, the side bar's (`--nav-…`), fonts by use (`--font-heading`, `--font-body`, `--font-numeric`), radius, density and motion, and slots for ornaments (`--ornament-pattern`, `--marker-shape`, `--list-gutter`) that a design may leave empty. Components use only the contract.
- **Components know no design:** behaviour stays in the stores and `src/lib`, and what a part shows and does goes into composables (such as `useTransferRow` or `useNavMenu`); the parts that repeat become shared components with variants by role, not by look: a dialog with sizes, buttons by role (primary, secondary, quiet, danger), the side bar's menu with nested sections, a list's sheet and row, a status marker (an icon and a word), a progress line, a count, the page's header and a section. Pages are put together from them and style nothing of their own. Components mark their parts with `data-part`, as Nuxt UI's carry `data-slot`.
- **A design is a folder**, `src/designs/<id>/`: a manifest (its id, name and a preview), its tokens for light and for dark, one stylesheet that styles the parts through `data-part` and `data-slot`, its fonts, and its own versions of named parts where CSS can't draw them. Those parts are few, and each has a default: the status marker, the progress line, the list's row and the wordmark. A design never replaces a page.
- **The Kufic ledger moves into `src/designs/kufic/`** as it is, with no visible change; a second, plain and neutral design, without ornaments, proves the contract.
- **Kept as a Naqel setting:** the design and the scheme are in Naqel's settings, so every browser and the desktop app's window show the same, and they change for all of them at once through the settings' event. The page remembers the last design and scheme it showed only to start in them, before the settings arrive.
- **Checked, not trusted:** a unit test fails when a design leaves a token of the contract undefined in light or in dark, the browser tests take their screenshots in every design and both schemes, and Stylelint fails `npm run check` on a colour or a length written in a component instead of a token.

## Consequences

- A design changes how Naqel looks without changing what it does, and a new one is a folder, its tokens and its stylesheet; one could later come from a plugin as data, as an engine's facts do.
- Every page is rebuilt on the shared components, one area at a time: the frame and the side bar, the lists, then the dialogs and buttons. The Kufic ledger looks the same after each step, which its screenshots show.
- The `data-part` names and the token contract become promises: renaming one changes every design, and the test of the tokens and the screenshots are what keep them.
- A design can't rearrange a page; a layout no part allows, such as a table instead of a ledger, is a new variant of a shared component, not a design's own.
- `NaqelSettings` gains the design and the scheme, with the OpenAPI description, the generated types and the contract tests; light and dark move from each browser (`naqel-theme`) into the settings.
- Stylelint is a new development dependency of the web UI.
- ADR-0025 stays, as the Kufic ledger design; the UI design guide describes the contract and how to make a design, and the Kufic ledger's values move to its folder.

## Alternatives considered

- **Tokens only:** the least work and nothing can break, but the Kufic ledger's seal, margin and girih aren't values, so it couldn't be a design.
- **Designs that replace components or pages freely:** the most freedom, but every design repeats every page, and each change to the UI has to be made in each design, which is how Discourse's overrides break.
- **Nuxt UI's settings per design:** they're fixed when the UI is built, so the design couldn't change while it runs without building the UI once per design and reloading.
- **Kept in each browser,** as light and dark are now: nothing changes in Naqel's settings, but each browser and the desktop app's window could show a different design, and choosing one wouldn't follow you.
- **A second design with its own character** instead of a plain one: it shows more of what designs can do, but it needs design work before the contract can be proven, and a plain one finds the Kufic ledger's assumptions left in the components just as well.
- **The token rule in reviews only,** without Stylelint: no new dependency, but the 67 pixel values show that reviews alone don't keep it.
