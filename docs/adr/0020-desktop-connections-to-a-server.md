# 0020. The desktop app connects to a server with an API key it keeps, from a switcher in its title bar

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** FR-DSK-09

## Context

Phase 8 lets the desktop app manage a Naqel Server as well as itself ([ADR-0004](0004-one-app-two-implementations.md)). Since [ADR-0018](0018-one-web-ui-for-desktop-and-server.md), its window shows the web UI, and a server serves the same UI, so connecting means pointing the window at the server. Three things need deciding: how the window gets into a server with a password, where the app keeps what it gets in with, and where the user switches between this computer and the servers. The app itself needs to reach the server too, through `Naqel.Client`, to notify and to act from the tray while the window is hidden.

## Decision

- **An API key, traded for one-time sign-in links.** Adding a server with a password asks for it once: the app signs in with it, makes an API key named for the app and the computer, and keeps only the key. Whenever the window opens the server, the app asks the server, with the key, for a link that signs in once, within a minute (`POST /api/v1/auth/sign-in-links`), and opens it, as the desktop's own window signs in. The key serves the app's own connection too, and never reaches the page.
- **The key in the system's secure storage.** On Linux, in the desktop's keyring through the Secret Service (GNOME Keyring, KWallet), spoken to over D-Bus with Tmds.DBus.Protocol, which Avalonia already brings; where there's none, in a file in the data folder encrypted as Naqel's own secrets are, and the app says so. On Windows, in that file, whose keys Windows encrypts for the user.
- **The switcher in the window's title bar,** the app's own: *This computer* or one of the saved servers, and adding, changing and removing servers in a dialog of the app's. No server's page talks to the app's bridge.

## Consequences

- One credential for the window and the app; signing out of a server is removing its key, from the server's API keys too.
- The server gets one endpoint, open only to API keys; the desktop's own links go through the same code.
- A Secret Service client of our own, a few hundred lines on a low-level D-Bus library, tested against a real keyring where one runs.
- The title bar holds a little native UI again, kept to the switcher and its dialog.
- A server's page in the window can't pick local folders or switch the app's options, as it has no bridge; a server saves to its own storage locations anyway.

## Alternatives considered

- **The server's own sign-in page in the window,** keeping its 30-day cookie: no server change, but the app still needs a key for its own connection, so the user would sign in twice, and again when the cookie ends.
- **Only Naqel's encrypted file on Linux:** no keyring code, but anyone who can read the data folder can read the key.
- **The switcher in the web UI's side bar,** through the bridge: it would look like the rest of the UI, but every server's page would then talk to the bridge, which would need limiting to what a remote page may ask.
