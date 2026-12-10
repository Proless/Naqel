# 0025. The web UI looks like a Kufic ledger

- **Status:** Accepted
- **Date:** 2026-12-10
- **Supersedes:** the values of [ADR-0017](0017-own-components-on-reka-ui-with-design-tokens.md)'s design tokens (its colours, Inter and the radii) and the side bar's 200px of phase 9d; the tokens themselves, Nuxt UI ([ADR-0019](0019-nuxt-ui-for-the-web-ui.md)) and the guidelines' rules stay
- **Requirements:** NFR-USA-01, NFR-USA-05, NFR-USA-06, NFR-PRF-02

## Context

The web UI, which is also the desktop app's ([ADR-0018](0018-one-web-ui-for-desktop-and-server.md)), followed the design guidelines' sample values: Inter, a stock green accent on grey neutrals and the layout of a generic dashboard. That's clean, but it looks like every other app and says nothing about Naqel. Naqel's name is Arabic, ناقل, "carrier", and the app is a register of what moves where, which suggests a character of its own. The user chose one from three directions (Kufic ledger, a dark "night freight" console, and a "shipping manifest"), and chose to rework the layout with it.

What may not change: colour shows state only, with a word or an icon beside it; every value comes from a token; light and dark are designed equally and meet WCAG AA contrast; and Naqel asks nothing of any host but its own, so fonts are bundled.

## Decision

The web UI takes the look of a Kufic ledger.

- **Colours:** parchment pages with lighter sheets on them, lapis ink for text, and one copper accent; at night, a lapis page with parchment text and a lighter copper. The status colours are malachite green, ochre, carmine and lapis blue, apart from the copper, and every pair meets AA (4.5:1 or more).
- **Type:** Reem Kufi (OFL) for the wordmark, page titles, chapter titles, dialog titles and the figures that matter; Readex Pro (OFL) for text; Martian Mono (OFL) for links, sizes, speeds and numbers. All three have Arabic. They're bundled through Fontsource, as Inter was.
- **The frame:**
  - **The spine:** the side bar is lapis in both themes, 224px wide and fixed. It has the wordmark (a khatam, the eight-pointed star of two squares, carrying an arrow, beside ناقل in Kufi and "Naqel" in small capitals) and a girih pattern of khatams fading up from its foot. Its groups are small capitals on a copper rule, the section shown has a copper rule beside it, and engine pages hang from *Transfers* on a fine rule.
  - **The running head:** the bar above a page shows only what's running, the connection as a seal (a star and its word), the theme and signing out.
  - **The masthead:** each page opens with its group as a copper overline, its title in Kufi, and a ledger's double rule.
- **The ledger:** the transfers are numbered lines on a sheet, with column heads and a double copper margin. A line's number takes its state's colour, and its check box takes the number's place on hover. Its state is a seal (a star and the state's word) and its share is a Kufi figure. Its progress is a ruled line drawn in copper, whose nib glows while it moves. Settings, Plugins, Access and About are numbered chapters.
- **Motion:** a page settles in as it opens, each part a beat after the one before, and the transfers' lines ink in one after another as the list first shows. Seals of what runs turn slowly, and a lost connection's seal turns until it's back. All of it stops when the system asks for less motion.
- **Decoration** stays in the frame (the spine, the page's corner, the sign-in page and the rules) and never colours state.

The tokens stay the one source: `tokens.css` adds the spine's colours, the ledger's rule and margin, the girih tile (an SVG mask, coloured by a token), the khatam's outline, the fonts, small capitals and the reveal's timing.

## Consequences

- Naqel is recognisable: the spine, the wordmark and the ledger are its own, in the browser and in the desktop app's window.
- Three fonts instead of one: about 100 KB on a page's first visit (the Latin files of all three, and Reem Kufi's Arabic for the wordmark), kept by browsers across versions. They're listed in About with their licences.
- Nuxt UI's colours are set anew inside the spine, which is lapis in both themes; a component placed there follows them.
- The desktop app's own title bar still draws in Semi.Avalonia's colours, so it doesn't match the spine yet.
- The design guidelines' sample values and the mockup describe the earlier look; the guide says how Naqel applies them now.
- The browser tests' screenshots change, and the side bar's width in them is 224px.

## Alternatives considered

- **Keeping the guidelines' sample look:** safe, but generic.
- **Night freight:** a dark-first console of amber on blue-black, with figures in a monospace. Distinctive, but its light theme would be the afterthought the guidelines rule out.
- **Shipping manifest:** ink and bone with International Orange, condensed titles and hazard stripes. Strong, but its orange sits too close to the warning colour, and its industrial tone says less about Naqel than its own name does.
