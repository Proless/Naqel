# 0012. A Vue web UI with Naive UI, typed from the OpenAPI description

- **Status:** Accepted; its choice of Naive UI superseded by [ADR-0017](0017-own-components-on-reka-ui-with-design-tokens.md)
- **Date:** 2026-12-01
- **Requirements:** FR-WEB-01 to FR-WEB-08

## Context

The server needs a UI in the browser, from a phone too, that does what the desktop app does. It talks only to the REST API and the events, and must not drift from them.

## Decision

`Naqel.Web` is Vue 3 with TypeScript and Vite, with Naive UI's components, in light or dark as the system is. Its client is `openapi-fetch` on types `openapi-typescript` generates from the server's checked-in OpenAPI description, so an API change shows as a type error. It's built into the server's `wwwroot` and served by the server; the Docker image builds it in.

## Consequences

- No hand-written API types; CI fails while the generated ones are out of date.
- Properties with defaults are optional in the description, as the same records are requests too; the UI reads answers as complete with a type helper.
- Node.js 24 is needed to build it, and Playwright to test it in a browser.
- The UI doesn't look exactly like the desktop's: Semi design has no Vue version.

## Alternatives considered

- **PrimeVue, Vuetify, Element Plus:** heavier to configure, or a look further from the desktop's.
- **Blazor:** one language with the server, but large downloads and a weaker component ecosystem; the architecture plan chose Vue.
- **Hand-written API types:** they drift.
