# Desktop

Naqel Desktop: the complete app on one computer, on Windows and Linux ([ADR-0008](../../docs/adr/0008-avalonia-desktop-with-framework-free-view-models.md)).

| Project | What |
|---|---|
| `Naqel.Presentation` | The view models, on the contracts only, with ReactiveUI and DynamicData and no UI framework |
| `Naqel.Desktop` | The app (assembly `Naqel`): Avalonia 12, the window with the web UI in the system's web view and the bridge to it, the tray, the system integration, and, until it goes, the Avalonia UI with Semi.Avalonia and Ursa |

## Running it

```bash
dotnet run --project src/Desktop/Naqel.Desktop -- [<links>] [--data <folder>] [--minimized] [--classic]
```

Its window shows the web UI, the same as the server's, in the system's web view: WebView2 on Windows, WebKitGTK on Linux ([ADR-0018](../../docs/adr/0018-one-web-ui-for-desktop-and-server.md)); build the web UI first (`npm run build` in `src/Server/Naqel.Web`). `--classic` shows the Avalonia UI instead, until it goes. It keeps its data in Naqel's folder in your local application data, or `--data`; one app runs per data folder, and a second start hands its links to it. Closing the window keeps it in the tray. In the settings, it can start with the system and open `magnet:` links and `.torrent` files.

It starts without plugins; see [development](../../docs/guides/development.md#plugins) for the HTTP plugin.

Built on Windows it targets `net10.0-windows10.0.19041.0`, for toast notifications; `-p:NaqelPortable=true` builds the Linux flavour (`net10.0`) there too.
