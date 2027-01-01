<div align="center">

<img src="src/Server/Naqel.Web/src/assets/logo.svg" width="72" height="72" alt="">

# Naqel

**A self-hosted hub for your data transfers.**<br>
Move files between websites, servers, network shares and your own disks, all from one place.

[Get it](#get-it) · [Documentation](docs/README.md) · [Roadmap](ROADMAP.md) · [Contributing](CONTRIBUTING.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/transfers-dark.png">
  <img src="docs/images/transfers-light.png" width="900" alt="Naqel's transfers: an upload, a copy between two servers and a download in progress, and two more in the queue">
</picture>

</div>

Naqel (ناقل, "carrier") runs on your own computer or server. Say where something is and where it should go, and Naqel gets it there, whether that's a download, an upload, a copy or a move.

- **From anywhere to anywhere:** links, folders, network shares (SMB), SFTP and WebDAV servers, torrents, and video sites.
- **Everything in one place:** one queue, one speed limit, and the same progress and errors for every transfer.
- **Careful with your files:** a transfer goes on after a restart, a file gets its name only once it's complete, and a move deletes the original only after its copy was checked.
- **Only what you need:** protocols, sites and notifications are [plugins](docs/plugins/README.md) you choose from, or take all at once.
- **Yours alone:** no account and no cloud of ours, and it sends nothing anywhere by itself.

[What Naqel is for](docs/vision.md) says where it's going.

> [!NOTE]
> Naqel is in development, and there's no stable release yet. What's here is for trying it out: a newer build may not open an older one's data. The [roadmap](ROADMAP.md) says what comes next.

## Which one do I need?

| | What it is | Choose it if |
|---|---|---|
| **Desktop app** | An app for Windows and Linux | you want to transfer files on your own computer |
| **Server** | A service you use in a browser | you have a NAS or a computer that's always on, and want transfers to run there |
| **Both** | The desktop app, connected to your servers | you want to manage a server from your desktop, with or without transfers on your own computer |

They look the same and do the same.

## Get it

| | Download |
|---|---|
| **Windows** | [Installer](https://github.com/Proless/Naqel/releases/download/edge/naqel-desktop-windows-x64-setup.exe) or [ZIP file](https://github.com/Proless/Naqel/releases/download/edge/naqel-desktop-windows-x64.zip) |
| **Debian and Ubuntu** | [`.deb` package](https://github.com/Proless/Naqel/releases/download/edge/naqel-desktop-linux-x64.deb) |
| **Other Linux** | [`.tar.gz` archive](https://github.com/Proless/Naqel/releases/download/edge/naqel-desktop-linux-x64.tar.gz) |
| **Server on Linux** | [x64](https://github.com/Proless/Naqel/releases/download/edge/naqel-server-linux-x64.tar.gz) or [Arm64](https://github.com/Proless/Naqel/releases/download/edge/naqel-server-linux-arm64.tar.gz) |
| **Server in Docker** | The command below, or [a file for Docker Compose](deploy/docker/compose.yaml) |

```bash
docker run -d --name naqel --restart unless-stopped \
  -p 8080:8080 -v naqel-data:/data -v /srv/files:/files \
  -e NAQEL_PASSWORD='a long password' ghcr.io/proless/naqel:edge
```

In Docker, `/srv/files` is where your files go: use any folder you like, and let the container's user write to it with `sudo chown 1654 /srv/files`.

Windows warns about the installer, as it isn't signed yet: choose *More info*, then *Run anyway*. [Installing](docs/install.md) has every step, the packages with all plugins in them, a server on Windows, and how to update and remove Naqel.

## Your first transfer

1. **Open Naqel:** start the app, or open `http://<the server's address>:8080` in a browser.
2. **Choose your plugins,** such as SFTP for a server or yt-dlp for videos, or skip this and add them later.
3. **Say what goes where:** paste a link or choose files under *From*, pick a place under *To*, and press *New transfer*.

[Transfers and locations](docs/using.md) says what else you can do.

## Help

| I want to … | Read |
|---|---|
| connect a NAS, a server or a cloud | [Locations](docs/using.md#locations) |
| add a site, a protocol or notifications | [Plugins](docs/plugins/README.md) |
| look after a server: password, HTTPS, backups | [Running a server](docs/server.md) |
| fix something that doesn't work | [When something goes wrong](docs/troubleshooting.md) |
| report a bug or ask for a feature | [Issues](https://github.com/Proless/Naqel/issues/new/choose) |
| report a security problem, privately | [Security](SECURITY.md) |

## For developers

- **Extend it:** [write a plugin](docs/plugins/writing.md) for a site, a protocol or a service.
- **Build on it:** control it through its [REST API](docs/server.md#the-rest-api), or use its [.NET libraries](src/Libraries/README.md) in your own program.
- **Change it:** [contributing](CONTRIBUTING.md) leads to how it's built and how a change gets in.

## License

[MIT](LICENSE.md)
