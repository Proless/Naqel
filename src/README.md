# Source

Everything that ships, grouped by what it's part of. `tests/` mirrors the same groups.

| Folder | What | Read |
|---|---|---|
| [Libraries](Libraries) | `Naqel.Core` and `Naqel.Http`, the transfer libraries on NuGet, usable without the app | [README](Libraries/README.md) |
| [App](App) | The app's core, shared by the desktop app and the server: plugin contracts, job manager, contracts, in-process app, database, and the client for a server | [README](App/README.md) |
| [Desktop](Desktop) | The desktop app for Windows and Linux: the web UI in a window, the tray and the system integration | [README](Desktop/README.md) |
| [Server](Server) | The server: REST API, events, access, and its Vue web UI | [README](Server/README.md) |
| [Templates](Templates) | `dotnet new naqel-plugin`, for plugins outside this repository | [README](Templates/README.md) |
| [Plugins](Plugins) | The plugins that come with Naqel | [README](Plugins/README.md) |

How they depend on each other:

```
Desktop ──► App ◄── Server          Plugins ──► Libraries, App/Naqel.Plugins
             │
             ▼
         Libraries
```

The build settings follow the groups: [Directory.Build.props](Directory.Build.props) has what every project here shares (version, package metadata, analyzers, API docs, public API lists), and a group's own adds what only it needs.
