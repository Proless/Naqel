# Running a server

[Installing](install.md) says how to get one running. This is about keeping it safe and set up as you like.

## The password

Without a password, anyone who can reach the server can use it. Set one first, under *Settings* › *Access*, or start the server with one (`NAQEL_PASSWORD`).

The configuration's password counts when the server first starts with it, and again whenever you change it there. Between, the one set in the web UI does. So **a forgotten password** is reset by putting another into the configuration and starting the server again.

A server that has no password answers only to its address, such as `http://192.168.1.10:8080`, and to names of a home network, such as `http://nas:8080` or `http://nas.local:8080`. That keeps websites from reaching it through your browser.

## API keys

Apps and scripts use a key instead of the password. Make one for each under *Settings* › *Access*; it's shown once. Removing it locks out only what used it. The desktop app makes its own when you add the server there.

## Settings it starts with

Most settings are in the web UI. These are for how the server itself runs. They're environment variables: in Docker under `environment`, on Linux in `/etc/naqel-server.conf`, which is followed by `sudo systemctl restart naqel-server`.

| Variable | What it says |
|---|---|
| `NAQEL_PASSWORD` | [The password](#the-password) it starts with |
| `NAQEL_ALLOWEDHOSTS` | The names it answers to, separated by semicolons, such as `naqel.example.com;localhost`. Without it, any once there's a password |
| `NAQEL_TRUSTEDPROXIES` | The addresses or networks of [reverse proxies](#https-and-reverse-proxies), separated by commas |
| `NAQEL_DEFAULTLOCATION` | A folder made the first location, named `files`, on the first start only |
| `NAQEL_DATA` | The folder for everything Naqel keeps. The image and the Linux service set it |
| `NAQEL_WORKFOLDER` | The [work folder](using.md#the-work-folder), until it's changed in the web UI |
| `NAQEL_WORKFOLDERLIMIT` | The most the work folder may hold, such as `500GB`; `0` for no limit |
| `NAQEL_WORKFOLDERUSE` | `when-needed`, or `when-there-is-room` to collect torrents there first, and files for destinations that can't resume |
| `NAQEL_PLUGINS` | The [plugins](plugins/README.md) to install as it starts, by their ids, separated by commas: `Naqel.Plugin.BitTorrent,Naqel.Plugin.YtDlp`. One you remove in the web UI stays removed |
| `NAQEL_PLUGINSOURCES__0`, `__1`, … | Where it looks for plugins, until it's changed in the web UI: a NuGet feed, or a folder of packages |
| `ASPNETCORE_URLS` | Where it listens, such as `http://127.0.0.1:8080` for this computer alone. In Docker, change the port that's published instead |

On the command line they're options without the prefix, such as `--data`, `--password` and, for where it listens, `--urls`.

## HTTPS and reverse proxies

The server speaks HTTP. To reach it from outside your network, put a reverse proxy with HTTPS before it, and have a password. Naqel needs a name of its own, such as `naqel.example.com`, not a path below another site's.

With [Caddy](https://caddyserver.com), which gets the certificate itself:

```
naqel.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

With nginx, inside a `server` block that has the certificate:

```nginx
location / {
    proxy_pass http://127.0.0.1:8080;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto $scheme;
    # The live updates are a WebSocket
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    # Files sent from a browser may be of any size
    client_max_body_size 0;
    proxy_request_buffering off;
}
```

Then tell Naqel who the proxy is, so that it knows who asks and whether over HTTPS:

- a proxy on the same computer: `NAQEL_TRUSTEDPROXIES=127.0.0.1`
- one in Docker: its network, such as `NAQEL_TRUSTEDPROXIES=172.18.0.0/16`

Without it, everyone behind the proxy shares one limit on signing in, so someone guessing the password keeps you out too. Name only proxies: whatever is named there can claim to be anyone.

Have the server listen only where the proxy reaches it: `ASPNETCORE_URLS=http://127.0.0.1:8080`, or in Docker `127.0.0.1:8080:8080` as the port.

## Torrents

These need the [BitTorrent plugin](../plugins/bittorrent/README.md). It works without any port open, but better with one: other peers then reach the server too. It's 6881, over TCP and UDP. The plugin's *Port forwarding* asks a home router to open it, which doesn't work from inside Docker; forward it in the router there. If you change the port in the plugin's settings, change it in Docker and in the router too.

## Backing up

Stop the server and copy its [data folder](install.md#removing-it):

```bash
sudo systemctl stop naqel-server
sudo tar -czf naqel-backup.tar.gz -C /var/lib naqel
sudo systemctl start naqel-server
```

With Docker, in the folder of `compose.yaml`:

```bash
docker compose stop
docker compose run --rm --user 0 --entrypoint tar -v "$PWD:/backup" naqel -czf /backup/naqel-backup.tar.gz -C /data .
docker compose start
```

It has everything but the files you transferred: the list of transfers, locations, plugins, settings, and accounts with their secrets and **the key to them**, so keep a backup as safe as the server. On Windows that key belongs to the Windows user, so the accounts and saved passwords can't be restored for another one.

To restore it, put it back in place of the data folder while the server is stopped.

## Its log

| Runs as | Its log |
|---|---|
| A Linux service | `journalctl -u naqel-server` |
| Docker | `docker compose logs naqel`, or `docker logs naqel` |

## The REST API

Everything the web UI does goes through the server's API, which scripts and other apps can use too. `/api/openapi/v1.json` on your server describes it. With a password, send an [API key](#api-keys):

```bash
curl -X POST http://nas:8080/api/v1/transfers \
  -H 'Authorization: Bearer naqel_…' \
  -H 'Content-Type: application/json' \
  -d '{"source": "https://example.com/file.zip"}'
```

That adds a transfer from the link to the default location. `GET /api/v1/transfers` lists the transfers, and `/api/v1/events` tells what happens to them as it does, as a SignalR stream. To be told only when one completes or fails, a [webhook](../plugins/webhook/README.md) is simpler. [The server's readme](../src/Server/README.md#the-api) has more. Until the first stable release, the API may change.
