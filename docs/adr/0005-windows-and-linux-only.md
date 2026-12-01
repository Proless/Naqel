# 0005. Windows and Linux only

- **Status:** Accepted
- **Date:** 2026-12-01 (recorded; decided when macOS was dropped)
- **Requirements:** NFR-PLT-01, NFR-PLT-02

## Context

Each supported platform costs integration code (tray, notifications, autostart, link handling, secure storage), testing and a machine to try it on. The maintainer uses Windows and Linux; the mobile client planned is for Android.

## Decision

The apps run on Windows and Linux; a later Android app manages a server. Apple's platforms, macOS and iOS, aren't supported, and no code is added for them. The libraries stay portable .NET (netstandard2.0, netstandard2.1, net8.0) and run wherever .NET does.

## Consequences

- Platform code has two cases, tested on both in CI.
- Paths compare case-insensitively on Windows only.
- Users on macOS can use the server's web UI from a browser, or the libraries.

## Alternatives considered

- **Also macOS:** Avalonia would run there, but its integration and testing would be a third platform without a machine to try it on.
