# 0018. One web UI for the desktop app and the server

- **Status:** Proposed
- **Date:** 2026-12-01
- **Would supersede:** [ADR-0008](0008-avalonia-desktop-with-framework-free-view-models.md), and in [ADR-0004](0004-one-app-two-implementations.md) that the UIs are written twice
- **Requirements:** FR-DSK-01 to FR-DSK-10, FR-WEB-01 to FR-WEB-10, FR-MOB-01, NFR-MNT-02
- **Evaluation:** [docs/architecture/ui-frameworks.md](../architecture/ui-frameworks.md)

## Context

Naqel writes its UI twice: natively on the desktop (Avalonia) and in the browser for the server (Vue). Every feature from here on would be built twice, and three times with the Android app. One UI for both apps, less code to maintain, and the frameworks' longevity are what matter most now.

## Decision

The Vue web UI becomes Naqel's only UI. The desktop app runs Naqel in-process as now, serves the server's API and events on the loopback address (a random port, a key only its window knows, only `127.0.0.1` accepted as the host), and shows the web UI in an Avalonia window through `Avalonia.Controls.WebView` (the system's own web view: WebView2 on Windows, WebKitGTK on Linux). The tray, system notifications, autostart, link handling and one app per data folder stay in .NET; a small bridge lets the page ask the host to pick a local folder, and hands it links from a second start. `Naqel.Presentation` and the Avalonia views are removed once the web UI does everything they do.

## Consequences

- Features are built once, for the desktop, the server and, later, Android (the web UI installable on a phone, or in a thin web view app).
- Connecting the desktop app to a server (phase 8) becomes pointing its window at the server, which serves the same UI.
- About 5,000 lines of desktop UI and its tests go; the UI is tested in the browser tests, the desktop host and bridge on their own.
- The desktop looks and behaves like the web UI, not like a native app in every detail.
- On Linux, the desktop depends on WebKitGTK, slower than Chromium and with known problems on some NVIDIA drivers (`WEBKIT_DISABLE_DMABUF_RENDERER` works around a blank window); older Windows 10 may need the WebView2 runtime.
- The desktop's loopback API is a new surface to keep private to the app.

## Alternatives considered

Weighed in [the evaluation](../architecture/ui-frameworks.md): Avalonia everywhere, through WebAssembly and Android (a download of 10 MB or more for the web UI, weak in browsers); Uno Platform (a rewrite); .NET MAUI on Avalonia's backend (in preview); a Tauri or Electron shell (a second language and process); and keeping two UIs (everything twice).
