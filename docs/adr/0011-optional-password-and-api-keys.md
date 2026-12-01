# 0011. An optional password and API keys

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided in phase 6)
- **Requirements:** FR-SRV-05 to FR-SRV-09, NFR-SEC-03, NFR-SEC-04

## Context

The server is for one user with one setup. On a trusted network a password is a burden; reachable from outside, it's a must. Browsers, the desktop app and scripts sign in differently.

## Decision

A password is optional. Without one the server is open, and the web UI says so on every page. With one, set through the API or fixed in the configuration (`NAQEL_PASSWORD`), every endpoint needs a sign-in cookie (HTTP-only, same-site strict, for the web UI) or an API key (`Authorization: Bearer`, for apps), except what a client needs before signing in. Both are kept only as hashes; a new password ends earlier sign-ins; signing in is limited to ten tries a minute per address. There are no user accounts or roles.

## Consequences

- No user management to build or secure.
- The desktop app will sign in with the password once and keep an API key of its own in the OS's secure storage.
- HTTPS comes from a reverse proxy, which must forward the clients' addresses for the sign-in limit to work.
- A forgotten password is reset by deleting `server-access.json`, which also forgets the API keys.

## Alternatives considered

- **Always a password:** a first-run step for every home user, for little gain on a trusted network.
- **OpenID Connect:** an identity provider to run, for a one-user app.
- **HTTP basic authentication:** the password with every request, and browsers' own sign-in dialogs.
