# Server

Naqel Server: the app as a self-hosted service, with a REST API, live events and a web UI.

| Project | What |
|---|---|
| `Naqel.Server` | ASP.NET Core: `NaqelApp` on its data folder, the contracts as a REST API under `/api/v1`, the events over SignalR, access (password and API keys), and serving the web UI; and `DesktopServer`, the same for the desktop app's window on the loopback address |
| `Naqel.Web` | The web UI: Vue 3, TypeScript and Vite, on Nuxt UI themed by its design tokens, on a client typed from the server's OpenAPI description |

## Running it

```bash
npm --prefix src/Server/Naqel.Web ci
npm --prefix src/Server/Naqel.Web run build    # the web UI, into Naqel.Server/wwwroot
dotnet run --project src/Server/Naqel.Server
```

Open `http://localhost:5080`. Its data is in `server-data` in the repository (`Properties/launchSettings.json`). For developing the web UI with hot reload, `npm run dev` in `Naqel.Web` serves it at `http://localhost:5173`, with `/api` sent to this server.

## The API

| Path | What |
|---|---|
| `/api/info` | Which Naqel this is and the contract versions it supports; open to anyone |
| `/api/openapi/v1.json` | The OpenAPI description; open to anyone |
| `/api/v1/auth` | Access: whether there's a password, signing in and out, the password, API keys |
| `/api/v1/transfers`, `locations`, `storage-kinds`, `prompts`, `accounts`, `plugins`, `engines`, `resolvers`, `settings` | The contracts' operations |
| `/api/v1/events` | The events, as a SignalR stream (`Subscribe`) |

Errors are problem details with the contract's error code as `code`. With a password, everything but `/api/info`, the description and signing in needs a sign-in cookie or an API key (`Authorization: Bearer naqel_…`).

Another website's page can't use the server through its visitor's browser: a change it sends is refused, and so are the events. Without a password, the server answers only to addresses, names without a dot and those of a home network (`.local`, `.lan`, `.home`, `.internal`), unless `NAQEL_ALLOWEDHOSTS` names the ones it has. Programs that aren't a browser aren't affected.

Behind a reverse proxy, name its address or network in `NAQEL_TRUSTEDPROXIES`, several separated by commas, such as `127.0.0.1` or `172.18.0.0/16`. The server then takes the proxy's word for who asks (`X-Forwarded-For`) and whether over HTTPS (`X-Forwarded-Proto`), which the proxy must send. Without it, everyone behind the proxy shares one limit on signing in, so someone guessing the password keeps the others out too. Name only proxies: what's named can say it's anyone.
