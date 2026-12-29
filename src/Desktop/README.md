# Desktop

Naqel Desktop: the complete app on one computer, on Windows and Linux, showing the web UI, the same as the server's, in its window.

| Project | What |
|---|---|
| `Naqel.Desktop` | The app (assembly `Naqel`): Naqel in-process, served to an Avalonia 12 window with the system's web view, the bridge between the page and the app, the tray, and the system integration |

## Running it

```bash
dotnet run --project src/Desktop/Naqel.Desktop -- [<links>] [--data <folder>] [--minimized]
```

Its window shows the web UI, the same as the server's, in the system's web view: WebView2 on Windows, WebKitGTK on Linux; build the web UI first (`npm run build` in `src/Server/Naqel.Web`). It keeps its data in Naqel's folder in your local application data, or `--data`; one app runs per data folder, and a second start hands its links to it. Closing the window keeps it in the tray. The switcher in the title bar shows this computer's Naqel or a Naqel Server's, such as a NAS's: add one with its address, and its password if it has one; Naqel keeps a key it makes there, not the password. It connects over HTTPS, and over HTTP only to a server on your local network that has no HTTPS, or where you type `http://`. *Save to this device* among a location's files saves them in a folder you pick, also from a server. Notifications come for this computer's downloads and the server shown; the tray and links handed over act on the one shown. In Settings, under This computer, it can start with the system and open `magnet:` links and `.torrent` files.

Its first start installs the plugins that come with it, HTTP, BitTorrent, WebDAV, SFTP, SMB, yt-dlp, Real-Debrid, ntfy, Gotify and Webhook, packed into `plugins` next to it by the build, and makes your Downloads folder the `downloads` location, where downloads go unless told otherwise.

Built on Windows it targets `net10.0-windows10.0.19041.0`, for toast notifications; `-p:NaqelPortable=true` builds the Linux flavour (`net10.0`) there too.
