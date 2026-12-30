# Naqel's plugins

The plugins Naqel's makers keep. Each is built, tested and released on its own, whatever Naqel's version is, in the way anyone else's is: on the contracts in [`Naqel.Plugins`](../src/Libraries/Naqel.Plugins), the only part of Naqel it shares with the app. [Writing a plugin](../docs/plugins/writing.md) says how to make one of your own, which needs nothing from here.

| Plugin | What it adds |
|---|---|
| [bittorrent](bittorrent) | `magnet:` links and torrent files, and seeding |
| [yt-dlp](yt-dlp) | Videos and their sound from YouTube, Vimeo and more than 1,600 other sites |
| [real-debrid](real-debrid) | File hosts and torrents through a Real-Debrid account |
| [webdav](webdav), [sftp](sftp), [smb](smb) | Locations on a NAS, a server or a cloud such as Nextcloud |
| [ntfy](ntfy), [gotify](gotify), [webhook](webhook) | Notifications when a transfer completes or fails |

## In a plugin's folder

| | |
|---|---|
| `README.md` | How to use it, which its entry in Naqel links to |
| `src/Naqel.Plugin.X` | The plugin, with its version and its translations |
| `tests/Naqel.Plugin.X.Tests` | Its tests, which run it in a real manager |

`Directory.Build.props` and `Directory.Build.targets` here have what they'd all repeat, `Directory.Packages.props` the versions of what only plugins use, and `shared` the little code several have compiled in.

## Working on one

```bash
dotnet test --project plugins/yt-dlp/tests/Naqel.Plugin.YtDlp.Tests    # one
dotnet test --solution plugins/Plugins.slnx                            # all
dotnet pack plugins/yt-dlp/src/Naqel.Plugin.YtDlp --output feed        # its package
```

To try a change, install the folder it's built into with *Settings* › *Plugins* › *Add plugin* › *Install from folder*. A folder of packages, such as `feed`, can also be a plugin source in Naqel's settings.

A new one starts as a copy of the smallest one like it, goes into `Plugins.slnx`, and is found by the scripts and workflows by its folder. [Releasing](../docs/contributing/releasing.md#a-plugins-release) says how one is published.

## Coming with Naqel

`Bundled.targets` packs the plugins listed in it into `plugins` next to the desktop app and the server whenever they're built or published, and their first start installs them.
