# App

The core of the Naqel app, shared by the desktop app and the server, below their UIs. The plugin contracts aren't here: they're in [`Naqel.Plugins`](../Libraries/Naqel.Plugins), which with [`Naqel.Abstractions`](../Libraries/Naqel.Abstractions) is all the app shares with its plugins.

| Project | What |
|---|---|
| `Naqel.Manager` | The transfer manager and queue, Naqel's own engine over the libraries, storage locations, the plugin host and catalog |
| `Naqel.Contracts` | `INaqel`: every operation and event the UIs use, with the data they carry, and `NaqelJson` |
| `Naqel.Application` | `NaqelApp`: the contracts in-process, on the manager, the plugins and the database, in one data folder |
| `Naqel.Data` | The database: SQLite through EF Core, its schema one migration, secrets encrypted with data protection |
| `Naqel.Client` | `NaqelClient`: the contracts over a Naqel Server's REST API and events; `DeviceFileSender`: this computer's files as sources of a server's transfers |

```
Naqel.Contracts ◄── Naqel.Application ──► Naqel.Data ──► Naqel.Manager ──► Naqel.Core, Naqel.Http ──► Naqel.Abstractions
       ▲                                                       └──► Naqel.Plugins ──► Naqel.Abstractions
Naqel.Client (over the API)
```

## Using it

A host starts Naqel on a data folder and uses only the contracts:

```csharp
await using var naqel = await NaqelApp.StartAsync(new NaqelAppOptions { DataDirectory = "data" });
await naqel.Locations.AddAsync(new AddLocationRequest("downloads", NaqelApp.FolderKind)
{
    Settings = new Dictionary<string, string> { ["path"] = "/srv/downloads" }
});
var transfer = await naqel.Transfers.AddAsync(new AddTransferRequest(new Uri("https://example.com/file.zip"))
{
    Destination = new Uri("location://downloads/")
});
await foreach (var change in naqel.SubscribeAsync()) { /* transfers, progress, prompts, … */ }
```

`NaqelClient` does the same against a server: `new NaqelClient(new Uri("http://nas:8080/"), new NaqelClientOptions { ApiKey = "naqel_…" })`. Besides the contracts, it reads a server's access (`GetAccessAsync`), makes an API key with the password (`NaqelClient.CreateApiKeyAsync`), trades its key for a link that signs a browser in once (`CreateSignInLinkAsync`), and removes a key (`RemoveApiKeyAsync`).

The data folder holds `naqel.db`, `plugins`, `plugin-data`, `uploads`, `archives` and `keys`.
