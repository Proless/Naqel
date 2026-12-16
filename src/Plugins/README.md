# Plugins

The plugins that come with Naqel. A plugin adds protocols, sites, storage kinds, engines, hooks or account providers to the app, through the contracts in [`Naqel.Abstractions`](../Libraries/Naqel.Abstractions) (namespace `Naqel.Plugins`), the only part of Naqel it shares with the app; any library it uses, `Naqel.Core` included, it carries in its package.

| Plugin | What |
|---|---|
| `Naqel.Plugin.Http` | HTTP and HTTPS downloads and uploads, from `Naqel.Http`, with a User-Agent setting |
| `Naqel.Plugin.WebDav` | WebDAV, from `Naqel.WebDav`: a folder on a WebDAV server, such as Nextcloud, ownCloud or a NAS, as a kind of location, with its URL, user name and password |
| `Naqel.Plugin.Ntfy` | A notification to an ntfy topic when a transfer completes or fails, with the topic's URL, an access token, and a switch for each |
| `Naqel.Plugin.Gotify` | A notification to a Gotify server when a transfer completes or fails, with the server's URL, an app token, and a switch for each |
| `Naqel.Plugin.Webhook` | Each transfer that completes or fails as JSON in a POST request to a URL, with a switch for each |
| `Naqel.Plugin.BitTorrent` | BitTorrent, as an engine on MonoTorrent 3.0.2: `magnet:` links and `.torrent` files saved into folder locations, seeding until a ratio, with settings for the ratio, the port, DHT, port forwarding and local peer discovery |

## Packing and installing

```bash
dotnet pack src/Plugins/Naqel.Plugin.Http -c Release -p:PackPlugins=true -o feed
```

Add the `feed` folder as a plugin source in the app's settings, and install the plugin from the catalog; it loads at once.

## Coming with Naqel

`Bundled.targets` packs the plugins listed in it into `plugins` next to the desktop app and the server whenever they're built or published, and their first start installs them. A new plugin that should come with Naqel goes into its `BundledPlugin` items.

## Versions

Each plugin has its own version, in its project, raised when it changes; it's released on its own. It runs on any Naqel whose `Naqel.Abstractions` has the same major version as the one it's built against, and no older, so a plugin is rebuilt only when that major version changes.

## Writing a plugin

A plugin is a .NET 10 class library with:

- a class implementing `INaqelPlugin`, whose `Register` adds what it offers to the `IPluginRegistry`;
- a reference to `Naqel.Abstractions`, and `<NaqelPlugin>true</NaqelPlugin>` in its project: the package's build targets then write the manifest, `naqel-plugin.json` (its id from `PackageId`, its name from `Title`, its version, description and authors, and the version of `Naqel.Abstractions` it's built against, the oldest it needs), and make `dotnet pack` pack the plugin as the catalog installs it: tagged `naqel-plugin` and `naqel-abstractions-<version>`, with the manifest at its root and every assembly it needs, except `Naqel.Abstractions`, in `plugin/`;
- optionally, its translations into other languages than English: `locales/<language>.json`, packed into `plugin/locales/`, ICU MessageFormat nested by name, with keys from its ids, such as `settings.<key>.title` and `.description`, `facts.<key>.title`, `engines.<name>.title` and `description`. Anything without a translation shows in its English.

`Naqel.Plugin.Http`'s project shows how little that takes. [The architecture](../../docs/architecture/app.md#65-plugins-in-naqelabstractions) describes loading, ordering, settings and trust.
