# Plugins

The plugins that come with Naqel. A plugin adds protocols, sites, storage kinds, engines, observers or account providers to the app, through the contracts in [`Naqel.Abstractions`](../Libraries/Naqel.Abstractions) (namespace `Naqel.Plugins`), the only part of Naqel it shares with the app; any library it uses it carries in its package, and it can't use the app's own parts, such as `Naqel.Core`.

[Plugins](../../docs/plugins/README.md) is the guide to using them, and [Writing a plugin](../../docs/plugins/writing.md) to making one, here or anywhere else.

| Plugin | What |
|---|---|
| `Naqel.Plugin.Http` | HTTP and HTTPS downloads and uploads, from `Naqel.Http`, with a User-Agent setting, which applies to the next request |
| `Naqel.Plugin.WebDav` | WebDAV, from `Naqel.WebDav`: a folder on a WebDAV server, such as Nextcloud, ownCloud or a NAS, as a kind of location, with its URL, user name and password |
| `Naqel.Plugin.Sftp` | SFTP, from `Naqel.Sftp`: a folder on an SSH server, such as a NAS, a VPS or any Linux machine, as a kind of location, signed in to with a password or a private key, the server's host key shown for you to confirm before anything is signed in with, and checked from then on |
| `Naqel.Plugin.Smb` | SMB, from `Naqel.Smb`: a folder in a share on a NAS, a Windows computer or a Samba server as a kind of location, without mounting it, with the server, the share, a user name and a password, over SMB 2 and 3. Torrents are saved and seeded there directly. It carries [SMBLibrary](https://github.com/TalAloni/SMBLibrary) under the LGPL-3.0, whose text is in its `licenses` folder |
| `Naqel.Plugin.Ntfy` | A notification to each ntfy topic you add when a transfer completes or fails, each with its URL, an access token, and a switch for each, and a test notification from its dialog |
| `Naqel.Plugin.Gotify` | A notification to each Gotify server you add when a transfer completes or fails, each with its URL, an app token, and a switch for each, and a test notification from its dialog |
| `Naqel.Plugin.Webhook` | Webhooks, as many as you add: each gets the transfers that complete or fail, as its switches say, as JSON in a POST request to its URL, with no authentication, a bearer token, basic authentication or a header of your choice, and a test from each ([what it sends](../../docs/plugins/notifications.md#webhooks)) |
| `Naqel.Plugin.BitTorrent` | BitTorrent, as an engine on MonoTorrent 3.0.2: `magnet:` links and `.torrent` files, these in any location, saved without their space on Naqel's own disk: directly into folder, SMB and SFTP locations, and file by file, through a buffer of a fixed size, into WebDAV ones and to upload links, or whole through the work folder where that's used whenever there's room. They're seeded from there until a ratio, but for upload links and servers that only read files from their start. Its settings are for seeding, the ratio, for the network, the port, DHT, port forwarding and local peer discovery, and for storage, the buffer's size. In *New transfer*, a torrent shows its name, size and files, a tree of its folders to choose those to download; a magnet link's once a peer has sent what it holds, within 30 seconds, or else it says that all of it will be downloaded. A transfer counts, completes and seeds by the files chosen. Its details show, as they are now, its peers (their clients, how much each has, and the speeds), its trackers (whether each works, the seeds and peers it counts, and why one fails) and the torrent (its info hash, pieces and how much of it is here) |
| `Naqel.Plugin.YtDlp` | *yt-dlp*: videos and their sound from YouTube, Vimeo and more than 1,600 other sites, all that yt-dlp knows, as an engine on [yt-dlp](https://github.com/yt-dlp/yt-dlp), which it fetches and keeps up to date itself, in a quality of your choice, a video or a whole playlist, into any location ([how](../../docs/plugins/yt-dlp.md)) |
| `Naqel.Plugin.RealDebrid` | *Real-Debrid*: links to the file hosts it supports, their folders and link containers, downloaded through your Real-Debrid account ([how](../../docs/plugins/real-debrid.md)) |

## How the catalog finds plugins

Every plugin package has the NuGet package type `NaqelPlugin`, which the build targets of `Naqel.Abstractions` give it. The catalog asks nuget.org, and any other feed that knows package types, for that type alone, so a plugin is found whatever its id. Tags say the rest, without downloading anything: `naqel-plugin`, which finds plugins in feeds that don't know package types, `naqel-abstractions-<version>` for the contracts it's built against, and `naqel-category-<category>`. A source that doesn't answer within ten seconds is said, and the others are searched all the same.

## Packing one

```bash
dotnet pack src/Plugins/Naqel.Plugin.Http -c Release -p:PackPlugins=true -o feed
```

A folder of packages, such as `feed`, can be a plugin source in the app's settings, for the catalog to list.

## Coming with Naqel

`Bundled.targets` packs the plugins listed in it into `plugins` next to the desktop app and the server whenever they're built or published, and their first start installs them. A new plugin that should come with Naqel goes into its `BundledPlugin` items.
