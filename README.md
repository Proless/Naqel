# Naqel

[![CI](https://github.com/Proless/Naqel/actions/workflows/ci.yml/badge.svg)](https://github.com/Proless/Naqel/actions/workflows/ci.yml)

Naqel (ناقل, "carrier") is a download and upload manager. It comes as a desktop app for Windows and Linux, and as the same app run as a self-hosted server, with a web UI and a REST API, for a home server, a NAS or Docker. The desktop app works on its own, and can also connect to a Naqel Server and manage it. Plugins add protocols, sites and services, and engines for protocols such as BitTorrent. Later, an Android app will manage a Naqel Server. macOS and iOS aren't supported.

> **Status:** in development. The .NET libraries Naqel is built on, `Naqel.Core` and `Naqel.Http`, work and are tested, and anyone can use them on their own. The desktop app runs on its own on Windows and Linux, with downloads, storage locations, plugins from a catalog, accounts and settings, kept in a database, and works with the system: a tray icon, its notifications, starting with it, and one app that takes the links. The server is being built: it runs Naqel as a service, with its operations as a REST API with an OpenAPI description and its events over SignalR, and `Naqel.Client` uses it from .NET the same way as Naqel in-process; it can have a password, with API keys for apps, and runs from a Docker image. Its web UI is being built: it signs in and shows the downloads as they happen; doing things with them and managing the server come next. [The architecture plan](docs/architecture/app.md) describes them and the order they'll be built in.

## What Naqel will do

- **Manage downloads and uploads in one place:** one queue, one place to set speed limits and connections, and the same progress and errors for every kind of job.
- **Many protocols:** HTTP first, then FTP, SFTP, WebDAV, SMB, S3 and tus, each a plugin that follows its standard.
- **Many sites and services:** plugins for cloud drives, file hosters, and video, audio and podcast sites, which know each site's links, sign-in and content, such as the qualities a video comes in.
- **Other engines:** BitTorrent through MonoTorrent, managed like any other job, and room for more engines behind the same contract.
- **Storage locations:** save to local folders, network shares, FTP, SFTP, WebDAV or cloud drives, set up once.
- **Desktop and server alike:** both are for one user with one setup and share all their logic. The desktop app has a native UI built with Avalonia; the server has a Vue.js web UI, and a REST API for other apps and automation.

```
 Naqel Desktop (Avalonia)                 Naqel Server (REST API, Vue.js web UI)
             └──────────── the same core ────────────┘
          jobs, queue, plugins, engines, storage locations
                               │
        Naqel.Core and protocol libraries such as Naqel.Http
```

## The libraries

The libraries move data from a **source** to a **target**: a download, an upload, or a copy between two servers is the same operation, and one engine does what every transfer needs. That includes parallel parts, retries that continue where they stopped, timeouts, speed limits, progress, checkpoints that survive a restart, and checksums.

| Package | Contents |
|---|---|
| `Naqel.Core` | The engine, file sources and targets (`Naqel.Files`), and stream sources and targets (`Naqel.Streams`) |
| `Naqel.Http` | HTTP and HTTPS downloads (with ranges and `If-Range`) and uploads (PUT, POST, multipart forms) |

```csharp
using Naqel;
using Naqel.Files;
using Naqel.Http;

var result = await Transfer
    .From(HttpSource.Get("https://example.com/file.zip"))
    .To(FileTarget.InDirectory("downloads"))
    .WithMaxConnections(4)
    .RunAsync();
```

They run on .NET 8 and later, .NET Framework 4.6.2 and later, and everything netstandard 2.0 and 2.1 cover. [The libraries' readme](src/Libraries/README.md) shows how to use them, and [the design](docs/architecture/libraries.md) explains how they work. They aren't published to NuGet yet.

## Repository

| Path | What |
|---|---|
| `src/Libraries/Naqel.Core`, `src/Libraries/Naqel.Http` | The libraries |
| `src/App/Naqel.Plugins`, `src/App/Naqel.Manager` | The app's plugin contracts, and its job manager with Naqel's own engine, the plugin host and the plugin catalog |
| `src/App/Naqel.Contracts`, `src/App/Naqel.Application`, `src/App/Naqel.Data` | Everything the UIs can do and the events they hear, implemented in-process on the manager and a SQLite database |
| `src/Desktop/Naqel.Presentation`, `src/Desktop/Naqel.Desktop` | The desktop app: its view models, and its Avalonia UI for Windows and Linux |
| `src/Server/Naqel.Web` | The server's web UI: Vue 3 with Naive UI, on a client typed from the server's OpenAPI description |
| `src/Server/Naqel.Server`, `src/App/Naqel.Client` | The server: Naqel as a service, with a REST API and its events over SignalR; and its .NET client, with the same operations as the app in-process |
| `src/Plugins/Naqel.Http.Plugin` | HTTP and HTTPS as a plugin for the app |
| `samples/Naqel.Samples` | A console app that uses the libraries against real servers |
| `samples/Naqel.ConsoleHost` | A console app that runs Naqel with real links through its contracts, on installed plugins |
| `tests` | Unit and property-based tests of the libraries, the manager and the app, headless tests of the desktop window, and a soak test against real servers |
| `docs/architecture/app.md` | The plan for the desktop app, the server and plugins |
| `docs/architecture/libraries.md` | How the libraries work and why |

## Build and test

Requires the .NET 10 SDK or later.

```bash
dotnet build
dotnet test
```

To run the desktop app, which keeps its data in Naqel's folder in your local application data:

```bash
dotnet run --project src/Desktop/Naqel.Desktop
```

To run the server, which keeps its data in the folder given with `--data` (or `NAQEL_DATA`), and otherwise in Naqel Server's folder in your local application data:

```bash
dotnet run --project src/Server/Naqel.Server -- --data ./server-data --urls http://localhost:5080
```

Its web UI is at its address, once it's built into the server (`npm ci && npm run build` in `src/Server/Naqel.Web`, with Node.js 24 or later; the Docker image has it built in). Its API is under `/api/v1`, described at `/api/openapi/v1.json`, and `/api/info` says which Naqel it is. It saves only to the storage locations set up on it, so add one before adding jobs:

```bash
curl -X POST localhost:5080/api/v1/locations -H 'content-type: application/json' -d '{"name":"downloads","kind":"folder","settings":{"path":"/srv/downloads"}}'
```

Without a password, anyone who can reach the server can use it. Give it one with `--password` (or `NAQEL_PASSWORD`), or through the API, where it can be changed later; apps then use API keys, made at `/api/v1/auth/keys` and sent as `Authorization: Bearer`:

```bash
curl -X PUT localhost:5080/api/v1/auth/password -H 'content-type: application/json' -d '{"password":"a long password"}' -c cookies
curl -X POST localhost:5080/api/v1/auth/keys -H 'content-type: application/json' -d '{"name":"scripts"}' -b cookies
curl localhost:5080/api/v1/jobs -H 'authorization: Bearer naqel_...'
```

A forgotten password is reset by deleting `server-access.json` from the data folder while the server is stopped; that also forgets the API keys.

To run the server in Docker, on Linux (amd64 or arm64), use the image each release publishes, `ghcr.io/proless/naqel` (none is released yet), or build it from the repository's root:

```bash
docker build -f deploy/docker/Dockerfile -t naqel .
docker run -d --name naqel -p 8080:8080 -v naqel-data:/data -v /srv/downloads:/downloads -e NAQEL_PASSWORD='a long password' naqel
```

Its data is in the `/data` volume. It runs as a user of its own (id 1654), not as root, so a folder mounted for its downloads must be writable by that user. The HTTP plugin isn't on NuGet yet, so the image brings it: install it through the API (`POST /api/v1/plugins/Naqel.Http.Plugin/install`) and restart the container. Behind a reverse proxy, which gives it HTTPS, add `-e ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, so it sees the clients' addresses. `deploy/docker/smoke-test.sh` checks an image the way a user would.

Both start without plugins; HTTP links need the HTTP plugin, which isn't on NuGet yet. Pack it into a folder, add the folder as a plugin source in the settings, install it from the Plugins section, and restart Naqel (on the server, through the API's settings and plugins):

```bash
dotnet pack src/Plugins/Naqel.Http.Plugin -c Release -p:PackPlugins=true -o feed
```

Tests run on Microsoft.Testing.Platform, on .NET 10 against the net8.0 build and, on Windows, on .NET Framework 4.8 against the netstandard2.0 build. Besides examples, they include property-based tests (with CsCheck) that generate transfers with random faults and cancellations; a failure prints the seed to replay it. To test the netstandard2.1 build, which no current runtime picks by itself:

```bash
dotnet test --project tests/Libraries/Naqel.Core.Tests -f net10.0 -p:NaqelTarget=netstandard2.1
```

To collect code coverage:

```bash
dotnet test --coverage --coverage-output-format cobertura
```

`tests/Libraries/Naqel.Soak` runs transfers against real servers for a while (parallel, throttled, canceled and resumed, checksum-verified, uploaded, and with limits changed while running) and checks every result; it builds for .NET 10 and .NET Framework 4.8, in C# 9:

```bash
dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net10.0 -- --minutes 10
```

## Samples

`samples/Naqel.Samples` is a console app that shows how to use the libraries and runs them against real servers.

Download your own files, optionally in parallel parts and with a speed limit. If a download stops, even because the process was killed, running the same command again continues it:

```bash
dotnet run --project samples/Naqel.Samples -- get https://example.com/file.zip --parallel 4 --limit 1024 --out ./downloads
```

Upload a file with PUT, POST or a multipart form; without a URL it goes to httpbin.org, which echoes what it received:

```bash
dotnet run --project samples/Naqel.Samples -- upload ./photo.jpg --method form
```

Run the demo scenarios against public test servers (ping.online.net, httpbin.org, speed.cloudflare.com):

```bash
dotnet run --project samples/Naqel.Samples -- all
```

The default test file is served over plain HTTP. To use HTTPS, or if that server is unreachable, pass another file that supports byte ranges with `--url`, for example `--url https://fra-de-ping.vultr.com/vultr.com.100MB.bin` (100 MB).

The scenarios are `simple`, `parallel`, `resume`, `throttle`, `auth`, `upload` and `errors`; `help` lists every command and option. Ctrl+C cancels the running transfer.

## License

[MIT](LICENSE.md)
