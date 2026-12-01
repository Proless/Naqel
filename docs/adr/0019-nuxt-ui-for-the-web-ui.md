# 0019. Nuxt UI for the web UI's components

- **Status:** Proposed
- **Date:** 2026-12-01
- **Would supersede:** the components of our own in [ADR-0017](0017-own-components-on-reka-ui-with-design-tokens.md); its design tokens and guidelines stay
- **Requirements:** FR-WEB-04 to FR-WEB-07, NFR-USA-05, NFR-USA-06
- **Evaluation:** [docs/architecture/ui-frameworks.md](../architecture/ui-frameworks.md#the-web-uis-components-if-a-is-chosen)

## Context

ADR-0017 builds the web UI's components ourselves on Reka UI. If the web UI becomes the only UI ([ADR-0018](0018-one-web-ui-for-desktop-and-server.md)), it needs much more than it has: tables, forms and selects, a command palette, slide-overs for details, menus. Less code to maintain and longevity weigh most.

## Decision

The web UI uses Nuxt UI v4 (MIT, in a plain Vue and Vite app through its Vite plugin), on the same Reka UI, with Tailwind CSS v4. Our design tokens become its theme: its colours, radii and fonts are set from `tokens.css`, so the guidelines' "one system" holds. Our `Base*` components are replaced by Nuxt UI's as each screen is touched, starting with 7b.

## Consequences

- Over 110 accessible components we don't write or maintain, including a command palette, tables, toasts and dashboard layouts.
- Tailwind CSS comes in, with utility classes in templates, configured to the tokens; scoped CSS stays for what's ours.
- A larger dependency than Reka UI alone, maintained by the Nuxt team; its look is close to the guidelines and themed to them.
- The UI's libraries grow; NFR-PRF-02's 200 KB limit is checked when it's adopted.

## Alternatives considered

- **Our own components (ADR-0017):** the code is all ours to write and keep right.
- **shadcn-vue:** the same Reka UI and Tailwind, copied into the repository; less dependency, but the components are ours to maintain again.
- **PrimeVue, unstyled:** a large set on its own primitives, less close to Reka UI and the tokens.
