# 0007. SQLite through EF Core, with secrets encrypted

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided in phase 4)
- **Requirements:** FR-JOB-08, NFR-SEC-01, NFR-SEC-02, NFR-REL-02

## Context

Jobs, their engines' state, storage locations, accounts, settings and secrets have to survive restarts, for one user, on a desktop or a small server, with no database to install.

## Decision

Everything is kept in one data folder: a SQLite database (`naqel.db`) through EF Core with migrations, the plugins, their data, and the keys. Secrets, such as account tokens and secret settings, are encrypted with ASP.NET Core data protection, its keys in the data folder and, on Windows, encrypted for the user with DPAPI; a secret whose key is gone reads as missing.

## Consequences

- Backing up or moving Naqel is copying one folder.
- Schema changes are migrations, added with `dotnet ef migrations add`.
- On Linux the keys rely on the data folder's permissions.
- PostgreSQL can be added for the server later behind the same stores.

## Alternatives considered

- **JSON files:** no transactions or queries, and hand-written versioning.
- **The OS's secure storage for every secret:** not available on a server; the desktop can still use it through `ISecretProtector`.
