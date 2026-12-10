# 0017. The web UI's own components on Reka UI, with design tokens

- **Status:** Accepted; its own components superseded by [ADR-0019](0019-nuxt-ui-for-the-web-ui.md), its tokens' values by [ADR-0025](0025-kufic-ledger-look-for-the-web-ui.md); its design tokens and guidelines stay
- **Date:** 2026-12-01
- **Supersedes:** the choice of Naive UI in [ADR-0012](0012-vue-web-ui-typed-from-openapi.md)
- **Requirements:** FR-WEB-01 to FR-WEB-10, NFR-USA-01, NFR-USA-04, NFR-USA-05

## Context

The web UI is redesigned after [the UI design guidelines](../guides/ui-design.md): one accent, colour only for state, every colour, size, radius and shadow from a design token, light and dark designed as equals, keyboard and screen reader friendly by default. Naive UI, chosen in ADR-0012, brings its own theme system and look, which the tokens would have to be mapped onto and fight in places; its components decide their own spacing, radius and colours.

## Decision

The web UI builds its own small component library in `src/components/ui` (buttons, icon buttons, inputs, badges, progress, banners, dialogs, tooltips, toasts, empty and loading states), styled only with the tokens in `src/styles/tokens.css`. Reka UI's unstyled primitives provide what's hard to get right: dialogs and the phone's drawer (focus trap, Esc, focus returning), tooltips and toasts (live regions). Icons are Lucide's, state is in Pinia stores, browser APIs (theme, breakpoints, storage, title) come from VueUse, and the Inter font is bundled. Naive UI is removed. The OpenAPI-typed client of ADR-0012 stays.

## Consequences

- The UI looks the way the guidelines say, in both themes, and a token change reaches every component.
- More code of our own: each component's states (hover, pressed, focus, disabled, loading) and accessibility are ours to get right, checked by the browser tests and the review checklist in the guidelines.
- The libraries are smaller: about 104 KB compressed instead of 178 KB.
- Components that Naive UI would have given later (tables, selects, date pickers) are built on Reka UI's primitives when they're needed.

## Alternatives considered

- **Naive UI themed by the tokens:** less to build, but its own look shows through, and the "tokens only" rule is hard to hold.
- **Tailwind CSS on the same tokens:** fine for layout, but the components and their states would still be ours; scoped CSS on `var(--…)` needs no build step of its own.
- **A complete styled library (PrimeVue, Vuetify):** the same problem as Naive UI, with more weight.
