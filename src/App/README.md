# App

The core of the Naqel app, shared by the desktop app and the server, below their UIs ([ADR-0004](../../docs/adr/0004-one-app-two-implementations.md)).

| Project | What |
|---|---|
| `Naqel.Plugins` | The plugin contracts: registering, the engine contract, hooks, accounts, asking the user, settings as data |
| `Naqel.Manager` | The job manager and queue, Naqel's own engine over the libraries, storage locations, the plugin host and catalog |
| `Naqel.Contracts` | `INaqel`: every operation and event the UIs use, with the data they carry, and `NaqelJson` |
| `Naqel.Application` | `NaqelApp`: the contracts in-process, on the manager, the plugins and the database, in one data folder |
| `Naqel.Data` | The database: SQLite through EF Core with migrations, secrets encrypted with data protection |
| `Naqel.Client` | `NaqelClient`: the contracts over a Naqel Server's REST API and events |

```
Naqel.Contracts ◄── Naqel.Application ──► Naqel.Data ──► Naqel.Manager ──► Naqel.Plugins ──► Naqel.Core
       ▲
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
var job = await naqel.Jobs.AddAsync(new AddJobRequest(new Uri("https://example.com/file.zip"))
{
    Destination = new Uri("location://downloads/")
});
await foreach (var change in naqel.SubscribeAsync()) { /* jobs, progress, questions, … */ }
```

`NaqelClient` does the same against a server: `new NaqelClient(new Uri("http://nas:8080/"), new NaqelClientOptions { ApiKey = "naqel_…" })`. Besides the contracts, it reads a server's access (`GetAccessAsync`), makes an API key with the password (`NaqelClient.CreateApiKeyAsync`), trades its key for a link that signs a browser in once (`CreateSignInLinkAsync`), and removes a key (`RemoveApiKeyAsync`).

The data folder holds `naqel.db`, `plugins`, `plugin-data` and `keys`. [The architecture](../../docs/architecture/app.md) describes how it works, section 6 in detail.
