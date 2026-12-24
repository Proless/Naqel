# Server

Naqel Server: the app as a self-hosted service, with a REST API, live events and a web UI.

| Project | What |
|---|---|
| `Naqel.Server` | ASP.NET Core: `NaqelApp` on its data folder, the contracts as a REST API under `/api/v1`, the events over SignalR, access (password and API keys), and serving the web UI; and `DesktopServer`, the same for the desktop app's window on the loopback address |
| `Naqel.Web` | The web UI: Vue 3, TypeScript and Vite, on Nuxt UI themed by its design tokens, on a client typed from the server's OpenAPI description; designed after [the UI design guidelines](../../docs/guides/ui-design.md) |

## Running it

```bash
(cd src/Server/Naqel.Web && npm ci && npm run build)    # the web UI, into Naqel.Server/wwwroot
dotnet run --project src/Server/Naqel.Server -- --data ./server-data --urls http://localhost:5080
```

Open `http://localhost:5080`. For Docker, a reverse proxy, the password, configuration and backups, see [deployment](../../docs/guides/deployment.md); for developing the web UI with hot reload, [development](../../docs/guides/development.md#the-web-ui-with-hot-reload).

## The API

| Path | What |
|---|---|
| `/api/info` | Which Naqel this is and the contract versions it supports; open to anyone |
| `/api/openapi/v1.json` | The OpenAPI description; open to anyone |
| `/api/v1/auth` | Access: whether there's a password, signing in and out, the password, API keys |
| `/api/v1/jobs`, `locations`, `storage-kinds`, `interactions`, `accounts`, `plugins`, `engines`, `resolvers`, `settings` | The contracts' operations |
| `/api/v1/events` | The events, as a SignalR stream (`Subscribe`) |

Errors are problem details with the contract's error code as `code`. With a password, everything but `/api/info`, the description and signing in needs a sign-in cookie or an API key (`Authorization: Bearer naqel_…`).
