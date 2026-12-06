# Evaluating the UI frameworks

- **Date:** 2026-12-01
- **Status:** decided on 2026-12-01: option A and Nuxt UI, accepted as [ADR-0018](../adr/0018-one-web-ui-for-desktop-and-server.md) and [ADR-0019](../adr/0019-nuxt-ui-for-the-web-ui.md)

Naqel has two UIs today: the desktop app's, native with Avalonia 12, Semi.Avalonia and Ursa over the view models in `Naqel.Presentation` ([ADR-0008](../adr/0008-avalonia-desktop-with-framework-free-view-models.md)), and the server's web UI, Vue with components of its own on Reka UI ([ADR-0017](../adr/0017-own-components-on-reka-ui-with-design-tokens.md)). [ADR-0004](../adr/0004-one-app-two-implementations.md) shares all logic below the UIs but writes the UIs twice, and an Android app (phase 13) would be a third.

This re-evaluates both, weighed as decided: **one UI for both apps** first, then **less code to maintain**, then **ecosystem and longevity**. How closely each can follow [the design guidelines](../guides/ui-design.md) and how native the desktop feels weren't asked to weigh, and are noted only where they decide something.

## Where we are

| Part | Lines today | What's still to build in it |
|---|---|---|
| Desktop UI (`Naqel.Presentation`, `Naqel.Desktop` without `Integration`) | about 3,500 | connecting to a server (phase 8); everything new, again |
| Its tests (`tests/Desktop`) | about 1,660 | |
| Desktop integration (`Integration`: one app per data folder, autostart, link handling, notifications) | about 680 | |
| Web UI (`Naqel.Web`), with its component library (about 1,000) | about 2,860 | phase 7b and 7c, which the desktop already has |

With two UIs, every feature from here on is built twice, and the Android app would be a third UI.

## The options

### A. One web UI everywhere: the desktop app is a window around it

The Vue web UI becomes the only UI. The desktop app keeps running Naqel in-process, serves the same API and events as the server on the loopback address, and shows the web UI in a native window through the system's web view (WebView2 on Windows, WebKitGTK on Linux). The tray, system notifications, autostart, link handling and one app per data folder stay in .NET, as they are. A small bridge from the page to the host does what a page can't: picking a local folder, and links handed over by a second start.

- **One UI:** yes, for the desktop, the server and, as an installable web app or a thin web view app, Android. Connecting the desktop app to a server (phase 8) becomes pointing its window at the server's address, which serves the same UI.
- **Code:** `Naqel.Presentation`, the Avalonia views and most of `tests/Desktop` go, about 5,000 lines; 7b and 7c are built once. New: the loopback host (it reuses `Naqel.Server`), the bridge, and the window, a few hundred lines.
- **The window:** Avalonia stays as the shell, which keeps the tray, the title bar and the integration as they are, with `Avalonia.Controls.WebView`, open source since Avalonia 12 and using each system's own engine, no Chromium bundled. Photino.NET is the lighter alternative, but it has no tray and a small team.
- **Risks:** WebKitGTK on Linux renders slower than Chromium and has known problems with some NVIDIA drivers (a blank window, worked around with `WEBKIT_DISABLE_DMABUF_RENDERER`); WebView2 needs its runtime on older Windows 10. The desktop's loopback API must be private to the app: a random port, a key only the window knows, and only `127.0.0.1` accepted as the host, against other local users and DNS rebinding. The desktop no longer feels native in every detail; it looks and behaves like the server's UI.
- **Longevity:** Vue, Reka UI and the system web views are mature, widely used and maintained by large projects; the shell is the part we already have.

### B. One Avalonia UI everywhere: desktop, browser (WebAssembly) and Android

The desktop UI stays; the web UI is replaced by the same Avalonia UI compiled to WebAssembly, using `Naqel.Client` in the browser; Android uses Avalonia's Android backend.

- **One UI:** yes, in C#, reusing `Naqel.Presentation`.
- **Code:** `Naqel.Web` goes (about 3,000 lines); the desktop UI grows to cover the browser's and phones' layouts.
- **Risks:** the browser download is large: Avalonia's own AOT demo is about 13 MB over the wire, against about 120 KB of web UI today, for a UI often opened on a phone or a NAS's web page. It draws on a canvas, so text selection, find in page, the browser's password manager and back button need work, and screen readers work only partly, through ARIA. Android is "production" by Avalonia's own account, with little independent evidence yet; a March 2026 report cites regressions in early 2026.
- **Longevity:** Avalonia is well funded and used by JetBrains and others, but the browser and Android targets are younger than the desktop one.

### C. Uno Platform everywhere

Like B, with Uno's Skia renderer on every target. The desktop UI would be rewritten from Avalonia to Uno, the most code of any option, and Uno's own documents disagree on whether screen readers work on Linux yet (6.6's announcement says planned). Not pursued.

### D. .NET MAUI through Avalonia's backend

MAUI reaches Linux and the browser only through Avalonia's backend, in preview since March 2026 and aiming for a stable release with .NET 11. Too early, and it's B with an extra layer. Not pursued.

### E. A web shell other than .NET: Tauri or Electron

The same as A, with the desktop's shell in Rust (Tauri) or Node (Electron) and Naqel running beside it as a second process. Tauri uses the same WebKitGTK on Linux; Electron bundles Chromium, about 100 MB more. Both add a language and a process to the desktop app for what a .NET shell already does. Not pursued.

### F. Keep two UIs

What ADR-0004 and ADR-0008 chose: native on the desktop, web on the server. Every feature is built twice from here, three times with an Android app. It's the only option that keeps a native desktop UI; it does nothing for the criteria weighed most.

## Weighed

| | One UI | Less code | Longevity | Biggest risk |
|---|---|---|---|---|
| **A. Web UI, desktop window around it** | desktop, server, Android | about −5,000 lines; features built once | high | WebKitGTK on Linux |
| B. Avalonia everywhere | desktop, browser, Android | about −3,000 lines | medium | a 10+ MB web UI, weak in browsers |
| C. Uno everywhere | desktop, browser, Android | a rewrite | medium | the rewrite |
| D. MAUI on Avalonia | desktop, browser, Android | a rewrite | low for now | preview |
| E. Tauri or Electron | desktop, server, Android | as A, plus a second language | high | two processes, two languages |
| F. Two UIs | no | the most | high | everything twice |

**Recommendation: A**, recorded as [ADR-0018](../adr/0018-one-web-ui-for-desktop-and-server.md) (Proposed). It's the only option that gives one UI on every target without a heavy browser download, deletes the most code, and builds on the most widely used parts. Its main risk, WebKitGTK on Linux, is known, has workarounds, and affects only the desktop app on Linux.

## The web UI's components, if A is chosen

With one UI carrying everything, its component library weighs more. ADR-0017 builds our own on Reka UI. For **less code**, **Nuxt UI v4** fits: MIT-licensed, free since v4 (its former Pro components included), over 110 accessible components on the same Reka UI, with Tailwind CSS v4, and usable in a plain Vue and Vite app without Nuxt. It has what 7b, 7c and the guidelines need and we'd otherwise build: tables, forms and selects, a command palette, toasts, dashboard layouts with a side bar, slide-overs for details. Its theme is CSS variables, which our tokens map onto. Recorded as [ADR-0019](../adr/0019-nuxt-ui-for-the-web-ui.md) (Proposed), superseding ADR-0017's own library. The alternatives: shadcn-vue (components copied into the repo, on Reka UI and Tailwind: less dependency, but the code is ours again), and PrimeVue in unstyled mode (larger, its own primitives).

## If A is chosen: the way there

1. **Web UI first:** build 7b and 7c in the web UI (on Nuxt UI, if ADR-0019 is accepted), reaching the desktop's features: adding links, actions, details with files and parts, questions, locations, plugins, accounts, settings.
2. **The desktop host:** the desktop app serves `Naqel.Server`'s API and events on the loopback address, with local files allowed, a random port and a key only its window gets, and only `127.0.0.1` accepted as the host.
3. **The window:** an Avalonia window with `Avalonia.Controls.WebView` showing the web UI; the bridge for picking folders and for links from a second start; the tray, notifications (from the host's own subscription to the events), autostart and link handling as they are.
4. **Remove** `Naqel.Presentation`, the Avalonia views and their tests; the desktop's tests become the host's and the bridge's, while the UI's are the browser tests.
5. **Phase 8** becomes the window pointed at a server, with the server's key kept in the OS's secure storage; **phase 13** starts from the web UI installable on a phone.

Each is a pull request of its own; the desktop app keeps working throughout, as its native UI goes only in step 4.

## Sources

- [Avalonia 12: what's new](https://avaloniaui.net/avalonia), [The Avalonia WebView is going open source](https://daily.dev/posts/the-avalonia-webview-is-going-open-source-ka4syayzn), [Avalonia.Controls.WebView on NuGet](https://www.nuget.org/packages/Avalonia.Controls.WebView/12.0.0), [its releases](https://github.com/AvaloniaUI/Avalonia.Controls.WebView/releases)
- [Avalonia for WebAssembly](https://avaloniaui.net/avalonia/wasm), [deploying to WebAssembly](https://docs.avaloniaui.net/docs/deployment/webassembly), [Avalonia's accessibility docs](https://github.com/AvaloniaUI/avalonia-docs/blob/main/docs/app-development/accessibility.md)
- [Avalonia 12: ready for what's next](https://avaloniaui.net/blog/avalonia-12), [Avalonia for mobile](https://avaloniaui.net/platforms/mobile), [The Register, March 2026, on MAUI, Linux and Avalonia](https://theregister.com/2026/03/23/maui_linux_avalonia)
- [MAUI Avalonia Preview 1](https://avaloniaui.net/blog/maui-avalonia-preview-1), [.NET MAUI is coming to Linux and the browser](https://avaloniaui.net/blog/net-maui-is-coming-to-linux-and-the-browser-powered-by-avalonia)
- [Uno Platform: the Skia renderer](https://platform.uno/docs/articles/features/using-skia-rendering.html), [accessibility](https://platform.uno/docs/articles/features/accessibility/index.html), [Uno Platform 6.6](https://infoq.com/news/2026/08/uno-platform-6-6)
- [Tauri: Linux graphics issues](https://v2.tauri.app/develop/debug/linux-graphics/), [Photino.NET on NuGet](https://www.nuget.org/packages/Photino.NET/)
- [Nuxt UI v4](https://nuxt.com/blog/nuxt-ui-v4), [Nuxt UI: getting started](https://ui.nuxt.com/docs/getting-started), [nuxt/ui on GitHub](https://github.com/nuxt/ui)
