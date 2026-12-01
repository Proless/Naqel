# 0004. One app, two implementations sharing one contract

- **Status:** Accepted; that the UIs are written twice is superseded by [ADR-0018](0018-one-web-ui-for-desktop-and-server.md)
- **Date:** 2026-12-01 (recorded; decided with the architecture plan)
- **Requirements:** FR-DSK-01, FR-SRV-01, FR-CLI-01, NFR-MNT-02

## Context

Naqel is wanted as a desktop app that works on its own, and as a server for a machine without a screen, managed from a browser, the desktop app or later an Android app. Writing the logic twice would make them drift.

## Decision

Everything the user can do is `INaqel` in `Naqel.Contracts`. `Naqel.Application` implements it in-process, for the desktop app and inside the server; `Naqel.Client` implements it over the server's REST API. The desktop UI uses only the contract, so it manages its own Naqel or a server's the same way. Only the UIs are written twice, each native to where it runs.

## Consequences

- A feature is written once below the UIs; the UIs only present it.
- The app's contract tests run in-process and through the client against a server, so both implementations behave the same.
- Every operation and event has to work over HTTP: data is serializable, errors carry codes, events can fall behind.
- A host difference, such as local files allowed on the desktop but not on the server, is an option of `NaqelAppOptions`, not a fork.

## Alternatives considered

- **A server only, with the desktop as its client:** the desktop app would need a server to run.
- **A web UI wrapped in a desktop shell:** one UI, but not native, and still a server behind it.
