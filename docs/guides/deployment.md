# Deployment

How to run Naqel Server for real: in Docker, which suits a home server or a NAS, or as a program. The desktop app has no installer yet; it runs from source ([development](development.md#the-desktop-app)).

## Docker

Each release publishes the image to GitHub's container registry as `ghcr.io/proless/naqel`, for linux/amd64 and linux/arm64, tagged with its version, and `latest` for releases that aren't prereleases. Until 1.0 every release is a preview, so name the version:

```bash
docker run -d --name naqel --restart unless-stopped -p 8080:8080 \
  -v naqel-data:/data -v /srv/downloads:/downloads \
  -e NAQEL_PASSWORD='a long password' ghcr.io/proless/naqel:0.1.4-preview
```

To run what's on `main` instead, build the image from the repository's root with `docker build -f deploy/docker/Dockerfile -t naqel .` and run `naqel`.

Or with Compose: copy [deploy/docker/compose.yaml](../../deploy/docker/compose.yaml) where you keep your server's setup, change the password and the folders in it, and run `docker compose up -d`.

Then open `http://<host>:8080`.

### First steps

1. **The password:** without one, anyone who can reach the server can use it, and the web UI warns about it. Set `NAQEL_PASSWORD` for the password the server starts with, or leave it out and set one in the web UI (the banner, or *Access*) or through the API (`PUT /api/v1/auth/password`). Either way it can be changed or removed there later; the server takes `NAQEL_PASSWORD` again only when it changes, so a restart with the same value keeps a password changed in the web UI.
2. **Where downloads go:** the server saves only to its storage locations. The first start makes `/downloads` the `downloads` location and the default, so mount the folder for downloads there (`NAQEL_DEFAULTLOCATION` names another, or set it empty for none). Mount any other folders it may use and add each as a location in the web UI's *Locations*, a folder with its path inside the container, or through the API as below.
3. **Plugins:** the ones that come with Naqel, HTTP, BitTorrent, WebDAV, SFTP, SMB, yt-dlp, Real-Debrid, ntfy, Gotify and Webhook, are installed on the first start and loaded at once. *Plugins* turns them off, removes them and installs more; a plugin removed there can be installed again from the catalog, whose first source is the image's `/app/plugins`.

```bash
curl -X POST localhost:8080/api/v1/locations -H 'content-type: application/json' -H 'authorization: Bearer naqel_…' \
  -d '{"name":"media","kind":"folder","settings":{"path":"/media"}}'
```

API keys for scripts and apps are made in the web UI's *Access*, or by a signed-in caller at `POST /api/v1/auth/keys`; the key is shown only then.

### BitTorrent

Other peers reach the server on port 6881, over TCP and UDP, which the image exposes and `compose.yaml` publishes; with `docker run`, add `-p 6881:6881 -p 6881:6881/udp`. Without it, torrents still download, from the peers this server reaches, but more slowly. The plugin's *Port* setting changes the port; publish the same one. Port forwarding (UPnP and NAT-PMP) asks the router from inside the container, which a Docker bridge network usually keeps from reaching it, so forward the port on the router by hand, or run the container with `--network host`. Torrents save into folder, SMB and SFTP locations, straight there; one added to another kind of location is refused, saying why.

### Folders and permissions

The server runs as the image's own user, id 1654, not as root. A named volume for `/data` takes the right owner by itself. A folder mounted from the host, such as `/srv/downloads`, must be writable by that user:

```bash
sudo chown -R 1654:1654 /srv/downloads
```

### Network shares

An SMB share, such as a NAS's or a Windows computer's, needs nothing on the host: add a location of kind *SMB* with the server, the share, a user name and a password. The container only has to reach the server's port 445. Mount the share on the host instead, as below, for:

- **NFS,** and SMB servers that speak only SMB 1 or need Kerberos;
- **a network you don't trust:** Naqel signs every request with SMB 3.1.1, but with an older version only where the server asks for it, and can't tell which it is. Set the server to require signing or encryption, or use SFTP or a VPN.

A share the host mounts, such as over NFS or SMB, is given to the container like any folder, with `rslave`:

```bash
-v /mnt/downloads:/downloads:rslave
```

Without `rslave`, a container that starts before the share is mounted, such as after a reboot, sees the empty folder below it: downloads then go to the host's own disk until the container is restarted. With it, the share shows in the container as soon as it's mounted.

*Locations* says what each folder is really on, such as `10.0.0.2:/downloads (nfs4)`; a disk there, such as `/dev/sda1 (ext4)`, means the share isn't mounted in the container. *Test*, in the location's menu, looks again at once.

Naqel remembers what each location is on. Once it has seen the share, transfers wait while it's missing, saying so, and go on within half a minute of its return; nothing is saved to the disk below. So check once, after adding the location, that *Locations* names the share. If you drop a share for good, choose *Use local folder…* in the location's menu.

### The work folder

A video is downloaded into a work folder before it's saved to its location, unless that's a folder on a disk of the server: then it's downloaded in there, in a hidden folder `.naqel-work` that goes when it's done, without the limit below. So does a torrent to WebDAV or an upload link keep its buffer there, 512 MB. Unless you say otherwise, that's `work` in the data folder, with a limit of 10 GB for all transfers together; one that doesn't fit now waits in the queue, and a playlist's next video for those before it to be saved. A video needs up to twice its size there, as its picture and sound are downloaded apart and then joined; one that needs more than the limit isn't downloaded. If `/data` is on a small disk, give Naqel another, or a share the host mounts:

```bash
-v /mnt/nas/naqel-work:/work:rslave -e NAQEL_WORKFOLDER=/work -e NAQEL_WORKFOLDERLIMIT=500GB
```

- **The folder must be there** and writable by the server's user, id 1654. Naqel tries it as it starts, and says in its log what's wrong; transfers that need it wait, and nothing is written to another disk instead.
- **The limit** is a size such as `500GB` or `1.5TB`, a unit being a thousand of the one before it, or `0` for none, which is also what a folder you name has unless you set one. 2 GB of the disk always stay free.
- **Used for more with `NAQEL_WORKFOLDERUSE=when-there-is-room`:** torrents and files for WebDAV and upload links, which can't resume an interrupted upload, are then stored there first where they fit. A torrent downloads faster that way, and an upload that breaks off is sent again without its source. Leave it at `when-needed`, the default, where the disk is small.
- **Several servers can share one folder:** each has a folder of its own in it, below `.naqel-work`.
- **A share that isn't mounted** keeps transfers waiting, as with locations.
- **It can be changed at any time** in *Settings* › *Transfers* or through the API (`PUT /api/v1/settings`, `workFolder`, `workFolderLimit` and `workFolderUse`), which tries the folder first. Transfers under way finish where they began. `GET /api/v1/settings/work-folder` says which one is used, how much room it has and what's wrong with it; `POST /api/v1/settings/work-folder/use-without-mount` goes on with the folder as it is when its share is gone for good.

### Disk space

2 GB always stay free on each disk of the server that transfers save to, or a tenth of a disk smaller than 20 GB. A transfer that doesn't fit now waits in the queue, saying how much space it needs, and starts by itself once there is some; one larger than the disk fails.

### HTTPS and a reverse proxy

The server speaks plain HTTP; HTTPS comes from a reverse proxy in front. Tell the server to trust the proxy's forwarded headers, so it sees the clients' addresses, which signing in is limited by, and that they came over HTTPS: set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`. Set it only behind a proxy, as clients could otherwise send those headers themselves.

The events use WebSockets, which the proxy must pass on. With Caddy, `reverse_proxy` does:

```
naqel.example.com {
    reverse_proxy naqel:8080
}
```

With nginx:

```nginx
location / {
    proxy_pass http://naqel:8080;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection $http_connection;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto $scheme;
    client_max_body_size 0;          # apps may send a file in one piece
    proxy_request_buffering off;
}
```

### Upgrading, backing up and resetting

- **Upgrading:** pull or build the new image and recreate the container with the same volumes. The database migrates by itself on start.
- **Backing up:** stop the container and copy the `/data` volume. Everything is in it: the database, plugins and their data, keys, access.
- **Videos:** the yt-dlp plugin fetches yt-dlp, Deno and ffmpeg from GitHub into its data folder (`/data/plugin-data/Naqel.Plugin.YtDlp/tools`), about 500 MB, on the first look at a video in *New transfer* or the first video transfer, so the server needs to reach `github.com` then, and once a day to keep yt-dlp up to date. A backup can leave that folder out; it's fetched again. Videos download into the work folder before they're saved, `/data/work` unless you name another, as below; a backup can leave that out as well.
- **Real-Debrid on a server:** it refuses the addresses of most servers and VPNs. Turn on *Remote traffic* in *Settings* › *Plugins* › *Real-Debrid*, which counts against the account's remote traffic; *New transfer* then shows no name or size for a link, as Real-Debrid checks none for such an address. The server needs to reach `api.real-debrid.com` and the servers it hands files out from.
- **A forgotten password:** start the container with a new `NAQEL_PASSWORD`, which replaces it and keeps the API keys; or stop it and delete `server-access.json` from `/data`, which also forgets the API keys.

## Without Docker

Publish the server, with its web UI built in first:

```bash
(cd src/Server/Naqel.Web && npm ci && npm run build)
dotnet publish src/Server/Naqel.Server -c Release -f net10.0 -o /opt/naqel
```

Publishing brings the plugins that come with Naqel, in `/opt/naqel/plugins`, which the first start installs.

It needs the ASP.NET Core 10 runtime. On Linux, a systemd unit runs it as a user of its own:

```ini
[Unit]
Description=Naqel Server
After=network-online.target

[Service]
User=naqel
ExecStart=/usr/bin/dotnet /opt/naqel/Naqel.Server.dll --urls http://127.0.0.1:5080
Environment=NAQEL_DATA=/var/lib/naqel
Environment=NAQEL_DEFAULTLOCATION=/srv/downloads
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

The data folder must be private to that user: on Linux, its keys aren't encrypted.

## Configuration

Every setting can be a command-line option or an environment variable.

| Setting | Option | Environment | Default |
|---|---|---|---|
| The data folder | `--data` | `NAQEL_DATA` | Naqel Server's folder in the local application data; `/data` in the image |
| The password it starts with, taken again when it changes | `--password` | `NAQEL_PASSWORD` | none: the web UI or the API sets one, or the server stays open |
| The catalog's sources, until changed in *Plugins*: addresses, each named after its host or folder | `--PluginSources:0=…` | `NAQEL_PLUGINSOURCES__0`, `__1`, … | nuget.org |
| The plugins that come with it, installed on the first start and always the catalog's first source | `--BundledPlugins` | `NAQEL_BUNDLEDPLUGINS` | `plugins` next to the server; `/app/plugins` in the image |
| A folder made the `downloads` location, and the default, on the first start | `--DefaultLocation` | `NAQEL_DEFAULTLOCATION` | none; `/downloads` in the image |
| The [work folder](#the-work-folder), which must be there, until another is set in Naqel's settings | `--WorkFolder` | `NAQEL_WORKFOLDER` | `work` in the data folder |
| The most transfers may have in the work folder together, such as `500GB`; `0` for no limit | `--WorkFolderLimit` | `NAQEL_WORKFOLDERLIMIT` | 10 GB in the data folder, none in another |
| What the work folder is used for: `when-needed`, only what needs a real folder, or `when-there-is-room`, also torrents and files whose upload couldn't be resumed | `--WorkFolderUse` | `NAQEL_WORKFOLDERUSE` | `when-needed` |
| Addresses to listen on | `--urls` | `ASPNETCORE_URLS`, `ASPNETCORE_HTTP_PORTS` | port 5000; 8080 in the image |
| Trusting a proxy | — | `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` | off |
| Logging | `--Logging:LogLevel:Default=…` | `Logging__LogLevel__Default` | Naqel's messages and ASP.NET Core's warnings |

The data folder holds `naqel.db`, `plugins`, `plugin-data`, `uploads` with how far the files are that apps are sending, `archives` with which files are downloaded together, `keys`, `server-access.json` and `server-keys`, and `work` with what running transfers of videos have downloaded so far, unless the work folder is elsewhere.
