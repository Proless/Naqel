# Tests

The tests, in the same groups as `src`. What CI runs is in [ci.yml](../.github/workflows/ci.yml).

| Folder | Projects |
|---|---|
| `Libraries` | `Naqel.Core.Tests` (the libraries), `Naqel.Soak` (long runs against real servers) |
| `App` | `Naqel.Manager.Tests`, `Naqel.Application.Tests` (the app's own parts, such as its database), `Naqel.TestPlugin` (loaded from a folder by the others) |
| `Desktop` | `Naqel.Desktop.Tests` (the bridge to the web UI, the window's title bar headless, the system integration) |
| `Server` | `Naqel.Server.Tests` (the server as in production, the app's contracts through the client, access) |

The plugins' tests are [with the plugins](../plugins/README.md). The web UI's tests live with it in `src/Server/Naqel.Web`, as usual for JavaScript: Vitest next to the code, Playwright in `e2e`.

```bash
dotnet test --solution Naqel.slnx
```
