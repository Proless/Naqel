# Plugins

The plugins that come with Naqel. A plugin adds protocols, sites, storage kinds, engines, hooks or account providers to the app, through the contracts in [`Naqel.Abstractions`](../Libraries/Naqel.Abstractions) (namespace `Naqel.Plugins`), the only part of Naqel it shares with the app; any library it uses, `Naqel.Core` included, it carries in its package.

| Plugin | What |
|---|---|
| `Naqel.Http.Plugin` | HTTP and HTTPS downloads and uploads, from `Naqel.Http`, with a User-Agent setting |
| `Naqel.BitTorrent.Plugin` | BitTorrent, as an engine on MonoTorrent 3.0.2: `magnet:` links and `.torrent` files saved into folder locations, seeding until a ratio, with settings for the ratio, the port, DHT, port forwarding and local peer discovery |

## Packing and installing

```bash
dotnet pack src/Plugins/Naqel.Http.Plugin -c Release -p:PackPlugins=true -o feed
```

Add the `feed` folder as a plugin source in the app's settings, and install the plugin from the catalog; it loads at once.

## Coming with Naqel

`Bundled.targets` packs the plugins listed in it into `plugins` next to the desktop app and the server whenever they're built or published, and their first start installs them. A new plugin that should come with Naqel goes into its `BundledPlugin` items.

## Writing a plugin

A plugin is a .NET 10 class library with:

- a class implementing `INaqelPlugin`, whose `Register` adds what it offers to the `IPluginRegistry`;
- `naqel-plugin.json`: its id, name, version, main assembly, and the plugin contract version it's built for;
- a package tagged `naqel-plugin` and `naqel-contract-2`, with the manifest at its root and every assembly it needs, except `Naqel.Abstractions`, in `plugin/`;
- optionally, its translations into other languages than English: `locales/<language>.json`, packed into `plugin/locales/`, ICU MessageFormat nested by name, with keys from its ids, such as `settings.<key>.title` and `.description`, `facts.<key>.title`, `engines.<name>.title` and `description`. Anything without a translation shows in its English.

`Naqel.Http.Plugin`'s project shows how to pack that layout. [The architecture](../../docs/architecture/app.md#65-plugins-in-naqelabstractions) describes loading, ordering, settings and trust.
