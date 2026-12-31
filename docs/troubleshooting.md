# When something goes wrong

Look at the transfer first: *Details* says what went wrong, and whether Naqel tries again by itself. A server's [log](server.md#its-log) says more. When nothing here helps, [report it](https://github.com/Proless/Naqel/issues) with Naqel's version from *Settings* › *About*, how you installed it, and what the transfer or the log says. Leave out links, names and keys that nobody else should see.

## Starting it

| What you see | What to do |
|---|---|
| Windows says it protected your PC | The packages aren't signed yet. Choose *More info*, then *Run anyway* |
| Nothing happens when you start the desktop app | It may be in the tray already. On Windows 10, install [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/); on Linux, WebKitGTK 4.1 |
| A blank window on Linux with an NVIDIA card | Start it with `WEBKIT_DISABLE_DMABUF_RENDERER=1` |
| It doesn't start after an update | Before the first stable release, a new version may not open older data. Move the [data folder](install.md#removing-it) away and start again |

## Reaching a server

| What you see | What to do |
|---|---|
| The page doesn't open | Is it running? `systemctl status naqel-server`, or `docker compose ps`. Is port 8080 open in the firewall? |
| *This Naqel Server has no password, so it can only be opened by its IP address or a local name* | Open it by its address and [set a password](server.md#the-password), or name the host in `NAQEL_ALLOWEDHOSTS` |
| You forgot the password | [Give it another](server.md#the-password) in its configuration |
| *Too many attempts* | Wait a minute. If it's others' attempts, name your reverse proxy in [`NAQEL_TRUSTEDPROXIES`](server.md#https-and-reverse-proxies) |
| *Reconnecting…* that doesn't end, behind a reverse proxy | The proxy doesn't pass on WebSockets. See [the example for nginx](server.md#https-and-reverse-proxies) |

## Transfers

| What you see | What to do |
|---|---|
| *Access denied* as it saves | Naqel's user can't write there. On Linux the folder has to belong to `naqel`, in Docker to the id 1654 ([how](install.md#the-server-on-linux)) |
| *Not mounted* or *Not responding* at a location | The disk or share isn't there. Its transfers wait, and go on once it's back |
| *Unauthorized*, though the link opens in your browser | You're signed in there, and Naqel isn't. [Sign in to the site](using.md#sign-in-to-websites) |
| *Not enough space*, or *Waiting for disk space* | Make room. For *Waiting for the work folder*, see [the work folder](using.md#the-work-folder) |
| *links aren't supported* | No plugin takes them. [Install one](plugins/README.md#installing-them) |
| Only a web page was transferred | The link leads to a page, not to the file. Copy the link of the file itself, or for a video choose *Search for videos with yt-dlp* in its row, or *Find a plugin for videos* while yt-dlp isn't installed |
| *Source changed* | The file on the server is another one than when the transfer began. Retry it to start over |
| *Too many requests*, or a transfer that says when it's tried again | The site wants you to wait. Lower *Simultaneous transfers per site or server* if it happens often |
| A file already there is numbered, such as `report (1).pdf` | *If the file exists* is *Keep both*. Change it in the settings |

## Videos

| What you see | What to do |
|---|---|
| *Sign in to confirm you're not a bot*, or a video for members only | [Sign in to the site](../plugins/yt-dlp/README.md#signing-in-to-a-site) |
| It worked yesterday | Sites change often. *Update yt-dlp* in the plugin's settings gets the newest |
| *DRM* | It's protected against copying, and can't be transferred |
| The first video doesn't start for a while | Naqel fetches yt-dlp and what it needs first, about 500 MB |

## Torrents

| What you see | What to do |
|---|---|
| It finds no peers | Does the torrent have any seeds? *Details* shows what its trackers count. Some networks and VPNs block BitTorrent |
| It's slow, or nobody downloads from you | [Open the port](server.md#torrents) |

## Plugins

| What you see | What to do |
|---|---|
| *Couldn't search for plugins* | Naqel can't reach nuget.org. Try again, or [install one from a file](plugins/README.md#installing-them) |
| A plugin named in `NAQEL_PLUGINS` isn't there | The server's log says why. It tries again at its next start |
| *Failed to load* | Its row says why, such as a library it doesn't include. Install it again, or a newer version. If it still fails, its author has to fix it |
| *Not loaded, as Naqel failed to start twice in a row* | Naqel left out the plugins that aren't its own, as one of them may be why. Turn them off and on again one at a time |
| *Not responding* | It didn't answer in time, so Naqel goes on without it until it does. If it stays that way, restart Naqel, or turn it off |
| *Incompatible* | It's built for other plugin contracts than this Naqel has. Update the older of the two |
| *Restart Naqel to finish* | A file of the plugin was in use. The change is made at the next start |
