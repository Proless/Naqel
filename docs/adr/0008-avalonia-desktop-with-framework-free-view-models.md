# 0008. Avalonia for the desktop, view models without a UI framework

- **Status:** Superseded by [ADR-0018](0018-one-web-ui-for-desktop-and-server.md): the desktop app will show the web UI; Avalonia stays as its window and tray
- **Date:** 2026-12-01 (recorded; decided in phase 5)
- **Requirements:** FR-DSK-01 to FR-DSK-10, NFR-PLT-01, NFR-USA-01

## Context

The desktop app needs one native UI for Windows and Linux, a tray, notifications and system integration, and UI logic that can be tested without a window.

## Decision

The desktop app is Avalonia 12 with Semi.Avalonia's theme and Ursa's controls. Its view models are in `Naqel.Presentation`, on the contracts only, with ReactiveUI (and its source generators) and DynamicData, and no UI framework. Every window is a `NaqelWindow` with a title bar of its own. What differs by platform sits behind small interfaces in `Naqel.Desktop/Integration`.

## Consequences

- The view models are tested on a real `NaqelApp` without a window; the window itself is rendered headless through Skia.
- One codebase for both platforms, in light and dark.
- What the system does with a self-drawn title bar (dragging, snapping) can't be tested headless and is tried by hand.

## Alternatives considered

- **WPF or WinUI:** Windows only.
- **A web view (Electron, Tauri, a WebView2 shell):** not native, and a second web UI.
- **.NET MAUI:** no Linux desktop.
