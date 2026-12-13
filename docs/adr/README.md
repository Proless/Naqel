# Architecture decision records

Each file here records one decision that shapes Naqel: what was decided, why, and what follows from it. Together they explain why the code is the way it is, so a later change can weigh the same reasons instead of rediscovering them.

## When to write one

Write an ADR in the pull request that makes a decision someone could reasonably have made differently and that's costly to undo: a framework, a protocol, a storage format, a public contract, a layout, a security model, a workflow. A bug fix or a refactoring that keeps the design doesn't need one.

## How

1. Copy [template.md](template.md) to the next number, such as `0017-short-title.md`.
2. Fill it in briefly. Link the requirements in the [SRS](../requirements/srs.md) it serves and the docs it changes.
3. Add it to the list below.

An ADR isn't edited once it's accepted, apart from its status. A decision that changes gets a new ADR that supersedes the old one, and the old one's status says so.

Statuses: **Proposed**, **Accepted**, **Superseded by ADR-NNNN**, **Deprecated**.

## Decisions

The first ones record decisions made before ADRs were kept, as the [architecture plan](../architecture/app.md) and [the libraries' design](../architecture/libraries.md) describe them; their date is when they were recorded.

| ADR | Decision | Status |
|---|---|---|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted |
| [0002](0002-one-model-for-every-transfer.md) | One transfer model for downloads, uploads and copies | Accepted |
| [0003](0003-resolvers-instead-of-a-url-registry.md) | Resolvers instead of a URL registry | Accepted |
| [0004](0004-one-app-two-implementations.md) | One app, two implementations sharing one contract | Accepted; two UIs superseded by 0018 |
| [0005](0005-windows-and-linux-only.md) | Windows and Linux only | Accepted |
| [0006](0006-plugins-from-nuget-in-their-own-load-context.md) | Plugins from NuGet feeds, each in its own load context | Accepted; changes on the next start superseded by 0021 |
| [0007](0007-sqlite-through-ef-core.md) | SQLite through EF Core, with secrets encrypted | Accepted |
| [0008](0008-avalonia-desktop-with-framework-free-view-models.md) | Avalonia for the desktop, view models without a UI framework | Superseded by 0018 |
| [0009](0009-rest-api-with-problem-details.md) | A versioned REST API with problem details | Accepted |
| [0010](0010-events-over-signalr.md) | Events over a SignalR stream | Accepted |
| [0011](0011-optional-password-and-api-keys.md) | An optional password and API keys | Accepted |
| [0012](0012-vue-web-ui-typed-from-openapi.md) | A Vue web UI with Naive UI, typed from the OpenAPI description | Accepted; Naive UI superseded by 0017 |
| [0013](0013-docker-image-for-linux.md) | A Docker image for Linux, published to GitHub | Accepted |
| [0014](0014-monotorrent-as-first-external-engine.md) | MonoTorrent as the first engine besides Naqel's own | Accepted |
| [0015](0015-repository-layout-by-area.md) | The repository laid out by area | Accepted |
| [0016](0016-pull-requests-by-convention.md) | Pull requests by convention, keeping topic commits | Accepted |
| [0017](0017-own-components-on-reka-ui-with-design-tokens.md) | The web UI's own components on Reka UI, with design tokens | Accepted; components superseded by 0019, the tokens' values by 0025 |
| [0018](0018-one-web-ui-for-desktop-and-server.md) | One web UI for the desktop app and the server | Accepted |
| [0019](0019-nuxt-ui-for-the-web-ui.md) | Nuxt UI for the web UI's components | Accepted |
| [0020](0020-desktop-connections-to-a-server.md) | The desktop app connects to a server with an API key it keeps, from a switcher in its title bar | Accepted |
| [0021](0021-plugins-load-and-unload-while-naqel-runs.md) | Plugins load and unload while Naqel runs, and can be turned off | Accepted |
| [0022](0022-preinstalled-plugins-and-first-start-defaults.md) | The plugins that come with Naqel are installed on its first start, and a Downloads location is made the default | Accepted |
| [0023](0023-bittorrent-engine-on-monotorrent-3.md) | The BitTorrent engine: MonoTorrent 3.0, folder locations only, seeding to a ratio of 1 | Accepted |
| [0024](0024-a-page-per-engine-with-facts-as-data.md) | A page per engine, with the facts each engine gives as data | Accepted |
| [0025](0025-kufic-ledger-look-for-the-web-ui.md) | The web UI looks like a Kufic ledger: parchment, lapis and copper, Kufi titles, a lapis spine and the transfers as a ledger | Accepted |
| [0026](0026-designs-for-the-web-ui.md) | The web UI has designs to choose from, each in light and dark, built from tokens and CSS on shared components | Accepted |
| [0027](0027-localization-and-a-glossary.md) | Naqel speaks English, Arabic and German, from ICU messages and one glossary | Accepted |
| [0028](0028-plugin-translations-by-convention.md) | Plugin translations are keyed by the ids plugins already have, and the desktop app formats its own with MessageFormat.NET | Accepted |
