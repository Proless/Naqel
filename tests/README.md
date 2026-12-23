# Tests

The tests, in the same groups as `src`. [Testing](../docs/guides/testing.md) describes each project, how to run them and what CI runs.

| Folder | Projects |
|---|---|
| `Libraries` | `Naqel.Core.Tests` (the libraries, .NET 10 and .NET Framework 4.8), `Naqel.Soak` (long runs against real servers) |
| `App` | `Naqel.Manager.Tests`, `Naqel.Application.Tests` (the app through its contracts), `Naqel.TestPlugin` (loaded from a folder by the others) |
| `Plugins` | `Naqel.Plugin.BitTorrent.Tests` (the BitTorrent plugin loaded from its folder, and its engine against a seed and a tracker on the loopback address), `Naqel.Plugin.Ntfy.Tests`, `Naqel.Plugin.Gotify.Tests` and `Naqel.Plugin.Webhook.Tests` (each notification plugin, and what it sends, through a fake handler, with fakes shared from `Notifications`), `Naqel.Plugin.YtDlp.Tests` (the yt-dlp plugin loaded from its folder, fetching its tools from fake releases, and its engine under a real manager running a fake yt-dlp), `Naqel.Plugin.RealDebrid.Tests` (the Real-Debrid plugin loaded from its folder, and signing in and downloading with it under a real manager against a fake Real-Debrid) |
| `Desktop` | `Naqel.Desktop.Tests` (the bridge to the web UI, the window's title bar headless, the system integration) |
| `Server` | `Naqel.Server.Tests` (the server as in production, the client through the contract tests, access) |

The web UI's tests live with it in `src/Server/Naqel.Web`, as usual for JavaScript: Vitest next to the code, Playwright in `e2e`.

```bash
dotnet test --solution Naqel.slnx
```
