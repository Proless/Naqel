# Naqel

[![CI](https://github.com/Proless/Naqel/actions/workflows/ci.yml/badge.svg)](https://github.com/Proless/Naqel/actions/workflows/ci.yml)

Naqel (ناقل, "carrier") is a download and upload manager. It comes as a desktop app for Windows and Linux, and as the same app run as a self-hosted server, with a web UI and a REST API, for a home server or a NAS. The desktop app works on its own, and can also manage a Naqel Server. Plugins add protocols, sites and services, and engines for protocols such as BitTorrent. Later, an Android app will manage a server. macOS and iOS aren't supported.

> **Status:** in development, with *edge* builds for trying it out. The [roadmap](ROADMAP.md) says what comes before the first stable release.
>
> - **The libraries** Naqel is built on, `Naqel.Core` and `Naqel.Http`, work and are tested, and anyone can use them on their own.
> - **The desktop app** runs on its own on Windows and Linux: transfers, storage locations, plugins from a catalog, accounts and settings, with a tray icon, notifications, starting with the system, and link handling. It can also switch to a Naqel Server and manage it.
> - **The server** runs Naqel as a service with a REST API, live events, and an optional password with API keys.
> - **The web UI** is the UI of both, in light and dark, and in English, Arabic and German: the transfers as they happen and everything done with them, storage locations and their files, plugins, accounts, settings and the server's access.

## What Naqel does

- **Downloads and uploads in one place:** one queue, speed limits and connections, the same progress and errors for every kind of job, and transfers that continue after a restart.
- **Many protocols:** HTTP built in, then FTP, SFTP, WebDAV, SMB, S3 and tus, each a plugin that follows its standard.
- **Only what you want:** Naqel comes without plugins. You choose them, and each is updated on its own.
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

### The apps

The [edge build](https://github.com/Proless/Naqel/releases/tag/edge) is what's on `main` and passed every test. It's for trying Naqel out, and may not open an older one's data:

- **Windows:** `naqel-desktop-windows-x64-setup.exe`, or the `.zip` to unpack anywhere. They aren't signed yet, so Windows warns about them.
- **Linux:** `naqel-desktop-linux-x64.deb` for Debian and Ubuntu, or the `.tar.gz`.
- **A server on Linux:** `naqel-server-linux-x64.tar.gz` or `-arm64`; `sudo ./install-server.sh` in it installs a systemd service on port 8080.
- **A server in Docker:** [an example for Docker Compose](deploy/docker/compose.yaml), or

  ```bash
  docker run -d -p 8080:8080 -v naqel-data:/data -e NAQEL_PASSWORD='a long password' ghcr.io/proless/naqel:edge
  ```

[Installing](docs/install.md) says more, also how to update and remove them.

To run both from source, you need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node.js](https://nodejs.org/en/download) 24 or later:

```bash
git clone https://github.com/Proless/Naqel.git
cd Naqel
npm --prefix src/Server/Naqel.Web ci
npm --prefix src/Server/Naqel.Web run build

dotnet run --project src/Server/Naqel.Server      # the server, at http://localhost:5080
dotnet run --project src/Desktop/Naqel.Desktop    # or the desktop app
```

On Linux the desktop app also needs WebKitGTK (`libwebkit2gtk-4.1-0` on Debian and Ubuntu, `webkit2gtk4.1` on Fedora). [Development](docs/contributing/development.md) says more, and what to do when something doesn't work.

By itself Naqel downloads and uploads over HTTP. All else is a [plugin](docs/plugins/README.md), and the first start offers Naqel's own to choose from: BitTorrent, yt-dlp, Real-Debrid, WebDAV, SFTP, SMB, ntfy, Gotify and Webhook. The desktop app saves to your Downloads folder unless told otherwise.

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

A download, an upload or a copy between two servers is the same operation, with parallel parts, retries that continue, timeouts, speed limits, progress, checkpoints and checksums. They run on .NET 10 and later. They're on NuGet as previews ([Naqel.Core](https://www.nuget.org/packages/Naqel.Core), [Naqel.Http](https://www.nuget.org/packages/Naqel.Http)), and [their readme](src/Libraries/README.md) shows how to use them.

## Documentation

[Installing](docs/install.md) · [Running a server](docs/server.md) · [Transfers and locations](docs/using.md) · [Plugins](docs/plugins/README.md) · [Writing a plugin](docs/plugins/writing.md) · [When something goes wrong](docs/troubleshooting.md)

## The repository

| Folder | What |
|---|---|
| [src](src/README.md) | Everything that ships: [Libraries](src/Libraries/README.md), the app's core ([App](src/App/README.md)), [Desktop](src/Desktop/README.md), and [Server](src/Server/README.md) with the web UI |
| [plugins](plugins/README.md) | Naqel's own plugins, each with releases of its own |
| [tests](tests/README.md) | The tests, in the same groups |
| [build](build/README.md) | Build tooling, including building without the .NET SDK |
| [deploy](deploy/README.md) | The server's Docker image and service, and the desktop app's installer |
| [docs](docs/README.md) | The guides for using Naqel and for writing plugins, and those for contributing: [development](docs/contributing/development.md), [coding](docs/contributing/coding.md), [UI design](docs/contributing/ui-design.md), [testing](docs/contributing/testing.md) and [releasing](docs/contributing/releasing.md) |

## Contributing

[CONTRIBUTING.md](CONTRIBUTING.md) says how a change gets in and leads to the guides. Security problems go privately, as [SECURITY.md](SECURITY.md) says.

## License

[MIT](LICENSE.md)
