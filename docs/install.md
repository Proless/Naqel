# Installing Naqel

Naqel comes as a **desktop app** for the computer you sit at, and as a **server** for one that's always on, such as a NAS, which you use in a browser. They do the same, and the desktop app can also manage a server, or do only that.

There's no stable release yet. The [edge build](https://github.com/Proless/Naqel/releases/tag/edge) is what was finished last and passed every test. It's for trying Naqel out: a newer one may not open the data of an older one.

Every download has all it needs in it, and `SHA256SUMS` beside them has their checksums.

## With all plugins

Naqel comes without [plugins](plugins/README.md), and offers its own to choose from. Each package is also there with all of them in it, to install without the internet and use at once: the one with `-full` in its name, such as `naqel-desktop-windows-x64-full-setup.exe`, and the image's tags that end in `-full`, such as `edge-full`. Everything below is the same for both.

You can go from one to the other at any time by installing it over the one you have. The plugins stay, and in a *full* package they're updated with Naqel. yt-dlp's fetches yt-dlp itself the first time it's needed.

## The desktop app on Windows

Windows 10 (1809) or later, on x64.

1. Download `naqel-desktop-windows-x64-setup.exe` and run it. It installs for you alone and needs no administrator.
2. The packages aren't signed yet, so Windows warns that it doesn't know the publisher: choose *More info*, then *Run anyway*.

`naqel-desktop-windows-x64.zip` is the same app to unpack anywhere; start `Naqel.exe` in it. Naqel shows its window with WebView2, which Windows 11 has. An older Windows 10 may need [its runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

## The desktop app on Linux

x64, with a desktop session. On Debian 12, Ubuntu 22.04 and later:

```bash
sudo apt install ./naqel-desktop-linux-x64.deb
```

On others, install WebKitGTK 4.1 (`webkit2gtk4.1` on Fedora), unpack `naqel-desktop-linux-x64.tar.gz` and start `Naqel` in it.

## The desktop app's first start

It asks how you want to use Naqel:

- **This computer and my servers:** it transfers on this computer by itself, and can manage servers too.
- **Only my servers:** it only manages servers, and transfers nothing on this computer.

You can change it later: open *Servers…* in the title bar's menu, and choose under *This app*. Naqel restarts then. Without this computer, its transfers stop and nothing is deleted; they continue once you choose it again.

## The server on Linux

For systems with systemd, on x64 and Arm64 (`naqel-server-linux-arm64.tar.gz`):

```bash
tar -xf naqel-server-linux-x64.tar.gz
sudo ./naqel-server-linux-x64/install-server.sh
```

It runs as the service `naqel-server`, as a user of its own, `naqel`, and starts with the system. Open `http://<the server's address>:8080` and [set a password](server.md#the-password) first.

A folder it saves to has to be writable by that user:

```bash
sudo mkdir -p /srv/files
sudo chown naqel: /srv/files
```

Then add it as a location in the web UI, under *Locations*.

## The server in Docker

The image is `ghcr.io/proless/naqel`, for x64 and Arm64. Copy [compose.yaml](../deploy/docker/compose.yaml) to where you keep your server's setup, change the password and the folder in it, and start it:

```bash
docker compose up -d
```

Open `http://<the server's address>:8080`. Or without Compose:

```bash
docker run -d --name naqel --restart unless-stopped \
  -p 8080:8080 -p 6881:6881 -p 6881:6881/udp \
  -v naqel-data:/data -v /srv/files:/files \
  -e NAQEL_PASSWORD='a long password' \
  ghcr.io/proless/naqel:edge
```

| What | Why |
|---|---|
| `/data` | Everything Naqel keeps. Without a volume it's gone with the container |
| `/files` | The first location, the default one. The container's user, id 1654, has to be able to write to it: `sudo chown 1654 /srv/files` |
| Port 8080 | The web UI and the API |
| Port 6881, TCP and UDP | BitTorrent's peers. Leave it out if you don't use torrents |

For more folders, mount each one and add it under *Locations* with its path in the container.

## The server on Windows

Unpack `naqel-server-windows-x64.zip` and start it in a terminal. It runs until you close that:

```powershell
.\Naqel.Server.exe --urls http://localhost:8080 --data C:\NaqelServer
```

`http://localhost:8080` answers only this computer. For others use `http://0.0.0.0:8080`, and set a password.

## Updating

Pause or finish what's running if you like; what isn't finished goes on after the update.

| Installed as | To update |
|---|---|
| The Windows installer | Run the new one |
| `.deb` | Install the new one in the same way |
| `.zip`, `.tar.gz` of the desktop app | Quit Naqel, and replace the folder with the new one |
| The server on Linux | Unpack the new archive and run its `install-server.sh`. Settings and data stay |
| Docker | `docker compose pull`, then `docker compose up -d` |

Plugins have updates of their own, [offered in their rows](plugins/README.md#installing-them). [Back up a server's data](server.md#backing-up) before.

## Removing it

| Installed as | To remove it |
|---|---|
| The Windows installer | *Settings* › *Apps* in Windows |
| `.deb` | `sudo apt remove naqel` |
| The server on Linux | `sudo ./install-server.sh --uninstall` |
| Docker | `docker compose down` |

None of them deletes the files you transferred or Naqel's data, which is in:

| Naqel | Its data |
|---|---|
| Desktop app on Windows | `%LOCALAPPDATA%\Naqel` |
| Desktop app on Linux | `~/.local/share/Naqel` |
| Server on Linux | `/var/lib/naqel`, and its settings in `/etc/naqel-server.conf` |
| Server in Docker | the volume mounted at `/data` |
| Server on Windows | `%LOCALAPPDATA%\Naqel Server`, or what `--data` says |

Delete that folder too if you want nothing left.
