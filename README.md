# Naqel

[![CI](https://github.com/Proless/Naqel/actions/workflows/ci.yml/badge.svg)](https://github.com/Proless/Naqel/actions/workflows/ci.yml)

Naqel (ناقل, "carrier") is a download and upload manager. It comes as a desktop app for Windows and Linux, and as the same app run as a self-hosted server, with a web UI and a REST API, for a home server, a NAS or Docker. The desktop app works on its own, and can also manage a Naqel Server. Plugins add protocols, sites and services, and engines for protocols such as BitTorrent. Later, an Android app will manage a server. macOS and iOS aren't supported.

> **Status:** in development; the latest preview is 0.1.4-preview.
>
> - **The libraries** Naqel is built on, `Naqel.Core` and `Naqel.Http`, work and are tested, and anyone can use them on their own.
> - **The desktop app** runs on its own on Windows and Linux: transfers, storage locations, plugins from a catalog, accounts and settings, with a tray icon, notifications, starting with the system, and link handling. It can also switch to a Naqel Server and manage it.
> - **The server** runs Naqel as a service with a REST API, live events, an optional password with API keys, and a Docker image.
> - **The web UI** is the UI of both, in light and dark, and in English, Arabic and German: the transfers as they happen and everything done with them, storage locations and their files, plugins, accounts, settings and the server's access.
>
> [The requirements](docs/requirements/srs.md) say what's done and what's planned, [the architecture](docs/architecture/app.md#8-phases) in which order.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/guides/images/transfers-dark.webp">
  <img alt="Naqel's transfers: those that need attention, those in progress with their speed, and the queue, beside the locations and their free space" src="docs/guides/images/transfers-light.webp">
</picture>

## What Naqel does

- **Downloads and uploads in one place:** one queue, speed limits and connections, the same progress and errors for every kind of job, and transfers that continue after a restart.
- **Many protocols:** HTTP first, then FTP, SFTP, WebDAV, SMB, S3 and tus, each a plugin that follows its standard.
- **Many sites and services:** plugins for cloud drives, file hosters, and video, audio and podcast sites, which know each site's links, sign-in and content.
- **Other engines:** BitTorrent through MonoTorrent, managed like any other job.
- **Storage locations:** save to local folders, network shares, FTP, SFTP, WebDAV or cloud drives, set up once.
- **Notifications:** ntfy topics, Gotify servers or webhooks told when a transfer completes or fails, each service a plugin of its own, with as many of each as you like, each with its own events and a test notification; a webhook with its own authentication.
- **Desktop and server alike:** both for one user with one setup, sharing all their logic. One UI for both: the web UI, in the desktop app's window and in a browser for the server, which also has a REST API for other apps and automation.

```
 Naqel Desktop (web UI in a window)       Naqel Server (REST API, Vue web UI)
             └──────────── the same core ────────────┘
          jobs, queue, plugins, engines, storage locations
                               │
        Naqel.Core and protocol libraries such as Naqel.Http
```

## Getting started

### The server, in Docker

```bash
docker run -d --name naqel -p 8080:8080 -v naqel-data:/data -v /srv/downloads:/downloads \
  -e NAQEL_PASSWORD='a long password' ghcr.io/proless/naqel:0.1.4-preview
```

Open `http://<host>:8080`. [Deployment](docs/guides/deployment.md) covers the first steps, permissions, a reverse proxy for HTTPS, Compose, configuration and backups.

### The desktop app

There's no installer yet; it runs from source with the .NET 10 SDK and Node.js, which builds its web UI. On Linux it needs WebKitGTK (`libwebkit2gtk-4.1-0` on Debian and Ubuntu):

```bash
(cd src/Server/Naqel.Web && npm ci && npm run build)
dotnet run --project src/Desktop/Naqel.Desktop
```

It installs the plugins that come with it, HTTP, BitTorrent, WebDAV, SFTP, SMB, yt-dlp, Real-Debrid, ntfy, Gotify and Webhook, on its first start, and saves to your Downloads folder unless told otherwise ([plugins](docs/guides/development.md#plugins)).

### The libraries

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

A download, an upload or a copy between two servers is the same operation, with parallel parts, retries that continue, timeouts, speed limits, progress, checkpoints and checksums. They run on .NET 8 and later, .NET Framework 4.6.2 and later, and everything netstandard 2.0 and 2.1 cover. [Their readme](src/Libraries/README.md) shows how to use them, [the design](docs/architecture/libraries.md) how they work. They aren't on NuGet yet.

## The repository

| Folder | What |
|---|---|
| [src](src/README.md) | Everything that ships: [Libraries](src/Libraries/README.md), the app's core ([App](src/App/README.md)), [Desktop](src/Desktop/README.md), [Server](src/Server/README.md) with the web UI, and [Plugins](src/Plugins/README.md) |
| [tests](tests/README.md) | The tests, in the same groups |
| [samples](samples/README.md) | Console apps using the libraries and the app |
| [docs](docs/README.md) | Requirements, decisions, architecture, and guides for development, testing, deployment and releasing |
| [build](build/README.md) | Build tooling, including building without the .NET SDK |
| [deploy/docker](deploy/docker/README.md) | The server's Docker image and its checks |

## Contributing

Changes come as pull requests; [CONTRIBUTING.md](CONTRIBUTING.md) says how, and what each one needs. [Manual testing](docs/guides/manual-testing.md) says how to try the desktop app and the server by hand, and what to check. Security problems go privately, as [SECURITY.md](SECURITY.md) says.

## License

[MIT](LICENSE.md)
