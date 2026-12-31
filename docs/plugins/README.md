# Plugins

By itself Naqel transfers over HTTP and between folders. Plugins add more to transfer from and to, such as protocols, sites and kinds of storage, and services. Naqel comes without them, so you choose those you want, or with all of its own in the [*full* packages](../install.md#with-all-plugins). They're under *Settings* › *Plugins*, where each can be turned off, removed and set up.

## Naqel's own

| Plugin | What it does |
|---|---|
| [BitTorrent](../../plugins/bittorrent/README.md) | `magnet:` links and torrent files, with the files you choose, into any location, and seeding until a ratio you set |
| yt-dlp | [Videos and their sound](../../plugins/yt-dlp/README.md) from YouTube, Vimeo and more than 1,600 other sites |
| Real-Debrid | [File hosts and torrents](../../plugins/real-debrid/README.md) through your Real-Debrid account |
| [WebDAV](../../plugins/webdav/README.md), [SFTP](../../plugins/sftp/README.md), [SMB](../../plugins/smb/README.md) | [Locations](../using.md#locations) on a NAS, a server or a cloud such as Nextcloud |
| [ntfy](../../plugins/ntfy/README.md), [Gotify](../../plugins/gotify/README.md), [Webhook](../../plugins/webhook/README.md) | Notifications when a transfer completes or fails |

## Installing them

The first time you open Naqel, it offers its own plugins. Choose any, or skip it: later, *Add plugin* under *Settings* › *Plugins* has them too. *New transfer* also helps you find one: for a kind of link nothing takes, and for a web page whose videos one could find.

*Add plugin* lists the plugins on nuget.org that fit your Naqel, and those of any other source you add under *Plugin sources*: a NuGet feed or a folder with packages.

A plugin you have yourself, or [wrote](writing.md), is installed there too, with *Install from file* or *Install from folder*. It can be a NuGet package, a ZIP file, or a folder with its files. It's then marked *Local*: nothing updates it, and installing it again replaces it.

Without the internet, get the plugin's package on another computer, from its [release on GitHub](https://github.com/Proless/Naqel/releases), and install it from the file.

In a [*full* package](../install.md#with-all-plugins) Naqel's own are installed already, and updated with Naqel. One you remove stays removed, and *Add plugin* still has it.

A server can install plugins [as it starts](../server.md#settings-it-starts-with), such as in Docker.

Updates are offered in the plugin's row, whenever there's one.

## Who a plugin is from

**A plugin can do whatever Naqel can,** such as reading your files and using your accounts, and its name says nothing about who made it. So install only those from people you trust. The list says who offers each:

| Mark | What it means |
|---|---|
| *Official* | Naqel's own account on nuget.org owns it, or it came with Naqel |
| *Verified* | nuget.org keeps the beginning of its id for its owner |
| *by …* | On nuget.org, the accounts that own it. In any other source nobody checks that |
| *Local* | You installed it from a file or a folder |

Naqel asks before it installs the first plugin of an owner or a source you haven't used, and before another's plugin takes the place of one with the same id. Updates come only from where the plugin came from. A package that nuget.org didn't sign, or that was changed since, isn't installed.

## Whether a plugin fits

A plugin has its own version, which says nothing about which Naqel it's for. What counts is the version of the plugin contracts it's built against: it runs with every Naqel whose contracts have the same major version and are no older. Naqel checks that itself, marks one that doesn't fit *Incompatible*, and says what's missing when it can't load one. *About* says which version yours has under *API versions*.
