# 0009. A versioned REST API with problem details

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided in phase 6)
- **Requirements:** FR-SRV-02, FR-SRV-03, FR-SRV-04, NFR-CMP-01

## Context

The server offers the contracts to the web UI, the desktop app, a later Android app and anyone's scripts. Clients of different versions must find out what a server supports, and fail the same way as in-process.

## Decision

The server is ASP.NET Core with minimal APIs: one endpoint per contract operation under `/api/v1`, with `/api/info` outside the version so any client learns the supported contract versions first. Errors are problem details carrying the contract's `NaqelErrorCode` as `code`, with a fitting HTTP status. The API's OpenAPI description is served at `/api/openapi/v1.json` and written at build time into the web UI's project, with an operation id per operation.

## Consequences

- `Naqel.Client` turns problem details back into the same `NaqelException`, so the contract tests pass over HTTP.
- An API change shows in the checked-in description's diff, and CI fails while it's out of date.
- A breaking change means `/api/v2` next to `/api/v1`.

## Alternatives considered

- **gRPC:** typed and fast, but poor in browsers and for scripts.
- **GraphQL:** flexible queries the UIs don't need, and a schema to maintain besides the contracts.
