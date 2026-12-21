# Naqel app architecture

This is the plan for Naqel, the download and upload manager, and for how plugins extend it. Naqel comes in two implementations of the same app, which share all their logic:

- **Naqel Desktop:** the complete app on one computer, working on its own. It can also connect to a Naqel Server and act as the UI for it.
- **Naqel Server:** the same app as a self-hosted service, for a home server, a NAS or Docker, with a REST API and a web UI in the browser.

Both are for one user with one setup: the server isn't a multi-user system, just the desktop app's counterpart for a machine without a screen.

Naqel runs on Windows and Linux. Later, an Android app will manage and use a Naqel Server through its REST API. Apple's platforms, macOS and iOS, aren't supported.

The libraries both build on, `Naqel.Core` and `Naqel.Http`, are described in [libraries.md](libraries.md). They stay usable on their own, without either app.

The phases at the end say what's built and in which order the rest follows; sections 6.5 to 6.10 describe the parts built so far as they are. Many requirements come from the earlier Downloads Hub project and its requirements specification, which planned a server only. Here the desktop app is complete on its own, and the server is a second way to run the same app.

## 1. Goals

- **Many protocols:** HTTP first; FTP, SFTP, WebDAV, SMB, S3 and tus later. Each is generic, following its standard specification, and knows nothing about any site.
- **Many sites and services:** cloud drives, file hosters, video, audio and podcast sites. Each is a plugin built on the protocols, and handles its own site: links, sign-in, API, and what content it offers.
- **Many file types:** a plugin describes what its site delivers, such as video in several qualities, audio, or documents. The app sorts files by type and offers choices where a site has them.
- **More engines than Naqel's own:** protocols that are hard to implement, such as BitTorrent, run in engines that Naqel manages through the same contract as its own engine.
- **Storage locations:** places to save to, set up once and used by every engine and plugin: local folders, network shares, FTP, SFTP, WebDAV and cloud drives.
- **Open for what comes later:** plugins can follow and take part in every job's life through hooks, so later features build on the core instead of changing it.
- **One app, two ways to run it:** the desktop app and the server share everything but their UIs and what's specific to how they run, and the desktop app can manage a server as well as itself.
- **An API for everyone:** the server's REST API offers the same operations as the UI, so other apps and automation can do what the user can.

Out of scope: breaking DRM, processing files after a download, such as unpacking or converting, and scheduling, such as time windows or limits by time of day.

## 2. Layers

```
 Naqel.Web ─────────────── the Vue.js web UI: in a browser, or in the desktop app's window
     │  REST API and live updates
 Naqel.Server ──────────── REST API, SignalR, optional sign-in; the desktop's own, on the loopback address
     │                                       Naqel.Desktop ── the window with the system's web view, tray, OS integration
     │                                           │  serves Naqel.Server for its window
 Naqel.Contracts ───────── every operation and event
     │          implemented by
     ├── Naqel.Application ── in-process: the desktop's own core, and the server's
     │       │
     │   Naqel.Manager ────── jobs, queue, routing, storage locations, hooks, accounts, the plugin host
     │       │   one engine contract
     │       ├── Naqel engine ─ adapter over Naqel.Core, with the site, format and protocol plugins
     │       └── Other engines ── BitTorrent and others, each behind an adapter
     │
     └── Naqel.Client ─────── over the REST API: a server's core, for the desktop app's server connections
```

Each layer only uses the ones below it. A site plugin never handles bytes itself: it turns its links into sources and targets of the protocol and format plugins:

```
 Site and service plugins ── Dropbox, Google Drive, a file host, a video site, a podcast feed
 Format plugins ──────────── HLS, DASH, M3U, RSS
 Protocol plugins ────────── HTTP, FTP, SFTP, WebDAV, SMB, S3, tus
 Naqel.Core ──────────────── the transfer engine; transfer, resolver and storage contracts
```

## 3. One app, two implementations

### 3.1 What's shared

Everything is the same in the desktop app and the server: the operations, jobs, the queue, plugins, engines, storage locations, hooks, accounts, the job store, the API and the UI:

- **One contract for everything the user can do.** `Naqel.Contracts` defines every operation, such as adding a link, pausing a job or setting a limit, and the events that report changes, such as progress or a job that needs attention. It has two implementations:
  - `Naqel.Application`, which runs the app's core in-process: in the desktop app, and inside the server.
  - `Naqel.Client`, which runs the same operations over the server's REST API and live updates.

  The server's REST API is the same contract over HTTP, and the web UI uses only that API.
- **One UI.** The web UI, `Naqel.Web`, a Vue.js app, is the server's UI in a browser and the desktop app's in its window: the desktop app serves the same API for it on the loopback address, private to the window, and shows it in the system's web view (section 6.8). Features are built once.
- **Keeping the UI small.** All logic stays below it, so a feature's behavior is written once and the UI only presents it:
  - its TypeScript client is generated from the server's OpenAPI description, so a change to the API shows up as a type error in the web UI, not as a bug;
  - plugin settings, choices and requests for input are described as data, and the UI renders them. A plugin brings no UI code.
- **Host differences in a few options**, which each host gives `Naqel.Application` (`NaqelAppOptions`):
  - the one data folder everything is kept in
  - how secrets are encrypted (`ISecretProtector`)
  - whether jobs may read and save local files anywhere (`LocalFiles`): yes on the desktop; on the server, only through its storage locations
  - what the host builds in besides Naqel's own, registered like a plugin

  Asking the user and notifications aren't host interfaces: they come from the contracts' events, so the UI shows them for the desktop's own jobs and a server's the same way.

### 3.2 Naqel Desktop

- **Standalone:** the desktop app runs `Naqel.Application` and everything below it inside the app. There's no server to install and no sign-in. It's complete without a server.
- **The web UI in a native window:** an Avalonia window, the same on Windows and Linux, with the system's web view showing the web UI the app serves itself, and a bridge for what only the app can do. What differs by platform, such as registering for `magnet:` links, starting with the system and secure credential storage, sits behind small platform interfaces.
- **Connecting to a server:** the desktop app can also connect to a Naqel Server, and then manages that server's jobs, storage locations, plugins and settings with the same UI: its window shows the server's. It shows one connection at a time: "This computer" or one of the saved servers, picked with a connection switcher. When a server has a password, the desktop app signs in with it or an API key, and keeps that credential in the OS's secure storage.
- **Native integration:**
  - a tray icon
  - starting with the system
  - OS notifications, also for a connected server's jobs
  - opening `magnet:` links and `.torrent` files, added to the computer or to the connected server
  - the system's folder picker for local paths, through the bridge
  - a browser extension that hands over links
- **Paths:** any local folder on this computer. On a connected server, that server's storage locations.
- **Asking the user** happens right away, in a dialog in the page, and through the system while the window isn't looked at.

### 3.3 Naqel Server

- **The same app as a service:** the server runs `Naqel.Application`, and makes it reachable over a REST API with OpenAPI documentation, with live updates over SignalR. `Naqel.Client` is the typed .NET client for that API: the desktop app uses it, and so can other apps and tests.
- **The web UI:** `Naqel.Web`, a Vue.js app with TypeScript, which the server serves to browsers, so it can be managed without the desktop app, such as from a phone. It talks to the same REST API and live updates as any other client, so the API always covers what the web UI can do.
- **One user, optional sign-in:** like the desktop app, the server has one user and one setup. A password is optional. With one, the web UI asks for it, and the desktop app and other apps use it or an API key. Without one, anyone who can reach the server can use it, so the web UI says so, for a server that's reachable beyond a trusted network.
- **Paths:** the server saves to the storage locations set up on it, which can be any of its folders.
- **Running it:** usually as a Docker image, for Linux on amd64 and arm64; on Windows, it runs as a program. Data such as the database, plugins and settings lives in one data folder, a volume in Docker. HTTPS comes from a reverse proxy in front.
- **Asking the user** doesn't block: a job that needs input, such as a password or a format choice, waits as "needs attention" until the user answers, in the web UI, the desktop app or through the API.

### 3.4 Versions

The desktop app and a server it connects to may be different versions. The REST API is versioned, the server says which versions of `Naqel.Contracts` it supports, and the desktop app tells the user when it can't manage a server that's too old or too new, instead of failing on single operations.

### 3.5 Data

- **The database** keeps jobs with their labels and plugin data, the engines' state for them, storage locations, accounts, settings, the entries of the plugins' lists, such as webhooks, and secrets, through EF Core with migrations: SQLite by default in both, and PostgreSQL as an option for the server later. Installed plugins are the plugins folder itself, so the database doesn't keep a second list of them.
- **Credentials** are encrypted, never in plain text: account secrets, secret plugin settings and the secret settings of storage locations and of the plugins' entries. By default with ASP.NET Core data protection, its keys in the data folder and, on Windows, encrypted for the user with DPAPI; the desktop app can switch to the OS's secure storage through `ISecretProtector`. A secret whose key is gone reads as missing, so its account asks to sign in again.
- **Engine state:** an engine with its own resume data keeps it; the job store keeps which engine runs a job and the engine's id for it. Naqel's own engine keeps its checkpoints in the job store through `ICheckpointStore`.

## 4. Projects

| Project | Holds | Used by |
|---|---|---|
| `Naqel.Core` | The engine and the transfer and resolver contracts (exist). New: the storage contract with generic storage resolvers, and content kinds and choices | everything; a reusable library |
| `Naqel.Http`, `Naqel.WebDav`, `Naqel.Sftp`, later `Naqel.Ftp`, `Naqel.Smb`, `Naqel.S3`, `Naqel.Tus` | Protocols | plugins, and other developers |
| `Naqel.Hls`, later `Naqel.Dash`, `Naqel.Feeds` | Formats | site plugins |
| `Naqel.Abstractions` (a library, `src/Libraries`) | The contracts and nothing else: the transfer contracts, and in `Naqel.Plugins` the plugin contracts (registration and manifest, the engine contract, hooks, accounts, asking the user). The only assembly the app shares with plugins | plugins, the libraries and the manager |
| `Naqel.Manager` | Jobs, queue, routing, storage locations, hooks, the plugin host and catalog, the adapter for Naqel's own engine | `Naqel.Application` |
| `Naqel.Data` | The job store with EF Core, SQLite and PostgreSQL | `Naqel.Application` |
| `Naqel.Contracts` | Every operation and event, with the data they carry | the desktop app, both implementations, the server's API, plugins |
| `Naqel.Application` | The in-process implementation of `Naqel.Contracts`, and the interfaces each host implements | the desktop app, the server |
| `Naqel.Client` | The implementation of `Naqel.Contracts` over the REST API | the desktop app, other apps, tests |
| `Naqel.Desktop` | The desktop app: an Avalonia window with the system's web view showing the web UI, the bridge to it, tray, OS integration | — |
| `Naqel.Server` | ASP.NET Core: REST API, OpenAPI, SignalR, optional sign-in, serving the web UI; and the same for the desktop app's window | the desktop app |
| `Naqel.Web` | The web UI: Vue.js with TypeScript, with a client generated from the OpenAPI description; built with npm into the server's static files | the server, the desktop app |

This replaces the single `src/Naqel` app project planned before. The libraries stay free of a registry, as decided for the resolvers: the manager's plugin host is where plugins are found and ordered.

## 5. Plugin kinds

| Kind | Does | Contracts it implements |
|---|---|---|
| Protocol | Reads and writes by a standard protocol; resolves its URL schemes | `ITransferSource`, `ITransferTarget`, `ISourceResolver`, `ITargetResolver` |
| Format | Turns a standard format into one source, such as an HLS playlist into its segments joined | `ISourceResolver`, often with `ConcatenatedSource` |
| Storage service | A drive-like service: browse, list, describe, read, write, and optionally delete and move | `IStorage` (new); the generic storage resolvers do the resolving |
| Site | Turns a site's links into what it offers: files, references to resolve further, or content with choices | `ISourceResolver`, with content kinds and choices (new) |
| Engine | Runs jobs itself, for protocols such as BitTorrent | `ITransferEngine` (new) |
| Hook | Follows job events, or adds a step when a job completes | `IJobObserver`, `ICompletionStep` (new) |
| Account | Signs in to a service and keeps its credentials fresh | `IAccountProvider` (new) |

One plugin package can bring several, such as a Dropbox plugin with a storage service and an account provider. Plugins run where the core runs: in the desktop app for its own jobs, and on the server for the server's. A desktop app connected to a server shows the server's plugins, not its own.

## 6. Contracts

The sketches show the shape; names and details are settled in each phase.

### 6.1 Storage (in Naqel.Core)

For drive-like services, so the UI can browse remote folders, storage locations can use any of them, and every drive gets the same resolvers and folder copies:

```csharp
public interface IStorage                           // one account on one service
{
    StorageCapabilities Capabilities { get; }       // ids, folders, case-insensitive paths, delete, move, trash, server-side copy
    Task<StorageItem?> GetAsync(string path, CancellationToken cancellationToken);
    IAsyncEnumerable<StorageItem> ListAsync(string folder, bool recursive, CancellationToken cancellationToken);
    ITransferSource OpenRead(StorageItem file);
    ITransferTarget OpenWrite(string path, WriteMode mode, SourceInfo? info);   // overwrite, rename or fail
}

public sealed record StorageItem(string Path, string? Id, string Name, bool IsFolder, long? Size, DateTimeOffset? Modified,
    string? Version, IReadOnlyDictionary<string, string> Hashes);
```

- Optional operations, such as delete, move and server-side copy, are capabilities with their own small interfaces, so a service implements only what it can.
- Items have an id as well as a path, for services such as Google Drive, which identify files by id, allow two files with the same name in one folder, and let a file sit in several folders. The design is checked against Google Drive before it's settled.
- `StorageSourceResolver` and `StorageTargetResolver` resolve any storage's references, so a storage service plugin implements only listing, describing, reading and writing. Tests prove the contract against a fake storage service with ids, paths and case-insensitive names.
- **Storage locations** in the manager are named, configured storages, such as "media" on an SMB server or "backups" in a Dropbox folder. A local folder is one too, through `FileStorage`, including a network share the OS has mounted. A location's name is the host of its references, such as `location://media/movies/`, so names are lowercase letters, digits and hyphens. `StorageLocations` resolves sources and targets in every location, so Naqel's engine uses them as resolvers; a reference to a location that's gone fails as `NotFound`, naming it. Phase 2 keeps locations in memory; the job store keeps them from phase 4 on.
- **What a write does with a file that's there** is the job's, not the location's: each job keeps a `WriteMode` (keep both, replace or fail), chosen when it's added or else Naqel's setting, which keeps both unless the user says otherwise. Its engine gets it in `JobRequest.WriteMode`; Naqel's engine passes it to the resolvers in the job's `ResolveContext`, as `StorageResolveOptions` for a storage and `FileResolveOptions` for a `file:` folder, and a job its file continues as gets the same. BitTorrent continues files that are there in its own way.
- **Deleting a job's data** goes through the same contracts: an unfinished file's target discards what it kept through its own abort, and a finished file is deleted when its storage can delete (`IStorageDelete`), at the path the storage said it wrote (`StorageMetadata.Path`), which differs from the one asked for when it kept both files. Finished files outside a storage, such as in a plain `file:` folder, are kept.

### 6.2 Content kinds and choices (in Naqel.Core)

A site plugin says what it delivers before anything is downloaded:

- **The kind of content:** video, audio, image, document, archive, software, or other. A generic protocol plugin, which knows no site, leaves it to be worked out from `SourceInfo.ContentType` and the name.
- **Choices:** a third kind of resolver output next to `ResolvedSource` and `ResolvedReference`. It lists the variants, such as formats with quality, container, size and language, and opens the source for the one that's chosen. `Resolved` is a closed set in the core, so this kind is added there.
- **Who chooses:** `Resolve` asks a chooser in the `ResolveContext`. The manager supplies one that applies the user's rules, such as "best quality up to 1080p", or asks the user.

### 6.3 Engines (in Naqel.Abstractions)

The manager drives every engine through one contract, Naqel's own engine included. Phase 1 built it as follows:

```csharp
public interface ITransferEngine : IAsyncDisposable
{
    string Name { get; }                              // stable, such as "naqel"; kept with each job to find the engine again
    EngineCapabilities Capabilities { get; }          // pause, limits per job and overall, deleting data, seeding, any link
    bool CanHandle(Uri reference);                    // magnet:, .torrent files, metalinks...
    string Title => Name;                             // its name, to show, such as "BitTorrent"
    IReadOnlyList<EngineFact> Facts => [];            // what it says about itself, as data, such as its port
    IReadOnlyList<SettingDefinition> JobSettings => [];   // what a job chooses for itself, such as a video's quality
    Task<PluginView?> InspectAsync(Uri reference, IReadOnlyDictionary<string, string> settings, CancellationToken ct);   // looks at a link first
    string? CannotSaveTo(Uri destination) => null;    // why it can't save there; asked as a job is added, refused at once
    Task StartAsync(IEngineHost host, CancellationToken cancellationToken);   // start the engine or connect to it
    Task<IEngineJob> AddAsync(JobRequest request, CancellationToken cancellationToken);
    Task<IEngineJob?> AttachAsync(JobRequest request, string engineJobId, CancellationToken cancellationToken);   // after a restart
    Task SetLimitsAsync(EngineLimits limits, CancellationToken cancellationToken);
}

public interface IEngineHost
{
    void Report(string jobId, JobSnapshot snapshot);  // every change to a job, from any thread
    IEngineState State { get; }                       // per-job text that survives a restart, such as checkpoints
    string? LocalPath(Uri reference);                 // the path on disk of a file: link (where allowed) or one into a folder location
    bool TryLocate(Uri reference, out IStorage? storage, out string? path);   // the storage and path of one into any location
}

public interface IEngineJob
{
    string Id { get; }                                // the engine's own id, which the job store keeps
    JobSnapshot Snapshot { get; }                     // state, bytes, rates, files, error, and its facts, such as peers
    Task PauseAsync(CancellationToken cancellationToken);
    Task ResumeAsync(CancellationToken cancellationToken);
    Task RemoveAsync(bool deleteData, CancellationToken cancellationToken);
    Task SetLimitsAsync(JobLimits limits, CancellationToken cancellationToken);
}
```

- **States:** queued, preparing, checking, transferring, needs attention, paused, finishing, seeding, completed, failed. The manager owns queued and finishing; engines report the rest. Errors use `TransferErrorKind`, so every engine's failures read the same.
- **Reports and state:** an engine reports every change to a job through its host, and the manager keeps the latest; only state changes are saved. An engine without a store of its own, such as Naqel's, keeps what it needs to continue a job in the host's engine state, which the manager keeps in the job store. A reattached job comes back paused, and the manager resumes it when its turn comes.
- **A job is not a transfer:** a torrent is many files and keeps seeding after it completes. The Naqel engine's adapter maps one job to one or more `TransferOperation`s, and its live controls (`SetMaxBytesPerSecond`, `SetMaxConnections`, per-part progress) to the job's.
- **BitTorrent through MonoTorrent:** the first engine besides Naqel's own (version 3.0.2, saving into folder locations only, seeding to a ratio of 1, DHT, port forwarding and local peer discovery on). MonoTorrent is MIT-licensed and runs in-process on every platform. The contract is fully async and allows engines in another process or container too, so adapters for programs such as qBittorrent could follow without changing it; such programs, under the GPL, would stay separate programs.
- **The BitTorrent engine** (10b, `Naqel.Plugin.BitTorrent`, which comes with Naqel): it claims `magnet:` links and `.torrent` files on this computer or in a folder location, and refuses at once, through `CannotSaveTo`, a destination that isn't a folder location or, on the desktop, a folder of the computer, as `LocalPath` tells; a job is one torrent, its engine id the info hash. It keeps MonoTorrent's fast-resume data and magnet metadata, and each `.torrent` file's content, in its data folder, so a torrent continues after a restart without its file, and what each uploaded in the engine state. A finished torrent seeds until it has uploaded the seed ratio's share of its size (1 by default), checked when it starts seeding and once a second, then stops and completes. Its settings are the ratio, the port (6881) and DHT, port forwarding and local peer discovery, all on; the Docker image exposes the port.
- **The yt-dlp engine** (13, `Naqel.Plugin.YtDlp`, which comes with Naqel): it runs yt-dlp as a process for links to the domains of its list, and for any link the user chooses it for (`AnyLink`), as the engines are asked in order and the plugins' come before Naqel's own. It fetches yt-dlp, Deno and ffmpeg itself (section 6.5's trust applies to the plugin; the programs are checked against their releases' checksums). A job's quality is its own setting (`JobRequest.Settings`), or else the plugin's, or asked with the video's heights, and so are the formats picked, the kind of file, the subtitles and downloading a link's whole playlist, into a folder of its name; it downloads into its work folder and then moves the files into a folder, or copies it into any other location the host locates (`TryLocate`), as the job's write mode says, and keeps the paths it saved in the engine state to delete them when removed with its data.
- **Engine choice and a job's own settings:** an engine that takes any link (`EngineCapabilities.AnyLink`) can be named when a job is added (`AddJobRequest.Engine`); one that doesn't must still handle the link, and without a name the first that handles it runs it. A job's own settings come by engine (`AddJobRequest.Settings`), checked against that engine's `JobSettings` as plugin settings are, kept with the job (`JobInfo.Settings`) and handed to the engine with it.
- **Looking at a link first:** a plugin can't bring code into the web UI, so an engine's part in *New* is its own logic on the server and what it shows as data. `ITransferEngine.InspectAsync` gets the link and what's chosen so far, does what it needs, and answers a `PluginView`: a head (a title, a picture, facts) and blocks below it, each saying what it is, never how it looks: a text, a notice of a tone, facts, fields (the settings that fit the link, each with the key of one of its `JobSettings`, whose choices may be left open there, and only the choices the link has) and items to choose from, a list or a tree, whose leaves' ids chosen are the value of a job setting that's a `Multiple` choice with no choices of its own. A UI draws the blocks it knows in order and leaves out the others, so a new kind of block breaks no UI, and the same view is drawn by the web UI, in the desktop app's window too, and by the Android app later. *New* asks through `IJobOperations.InspectAsync` (`POST /api/v1/jobs/inspect`), which picks the engine as adding a job does, as each link is typed, and draws a card for each (`components/views/PluginBlocks.vue`); what's chosen in one in `RefreshOn` has the engine look again, keeping what's still there. Items chosen are sent only where they aren't all, and a link with none chosen isn't added. An engine that answers `null` has its `JobSettings` offered as they are. The picture is bytes, as the page asks nothing of other hosts. yt-dlp describes a video (`VideoDescription`), lists a playlist's videos (`--flat-playlist`, up to 1000) and turns what's chosen into its arguments (`DownloadChoices`, `--playlist-items` for the videos), taking only plain ids for formats and languages, as yt-dlp would read more as an expression. BitTorrent shows a torrent's files as a tree of their folders, a magnet link's once a peer has sent its metadata (`DownloadMetadataAsync`, kept to add it with), and leaves out those not chosen (`Priority.DoNotDownload`), counting, completing and seeding by those it downloads.
- **Where files go:** an engine saves into a storage location the manager gives it. For an engine that can only write to its own folders, a completion step moves the result with a Naqel transfer (section 6.4).

### 6.4 Hooks (in Naqel.Abstractions and Naqel.Manager)

Plugins can take part in a job's life without being an engine or a resolver. That keeps the core open for features that come later, which then build on these hooks instead of changing the contracts:

- **Job events:** every change to a job is published, and plugins can subscribe: added, started, a new state, needs attention, completed, failed, removed. Observers run outside the job's own work, so a slow or failing observer never delays or fails a job.
- **Completion steps:** steps that run after a job's content is complete and before the job counts as completed. The manager uses one itself, to move the result of an engine that writes only to its own folders into the job's storage location. A step can fail the job, or add to its data.
- **Job data:** jobs carry labels and plugin data, kept in the job store, that plugins can set and read, so a feature can remember what it did with a job.
- **Operations for plugins:** a plugin can use the operations of `Naqel.Contracts`, such as adding a job or copying a file to a storage location, through the plugin host, the same way the UI does.

### 6.5 Plugins (in Naqel.Abstractions)

Phase 3 built it as follows:

```csharp
public interface INaqelPlugin
{
    void Register(IPluginRegistry registry, IPluginContext context);   // the context has the manifest, settings, the entries of its lists,
                                                                       // accounts, a data folder, Naqel's environment (version, language)
                                                                       // and the plugin's localizer
}

public interface IPluginRegistry
{
    void AddSourceResolver(ISourceResolver resolver, ResolverRole role);   // Site, Format or Protocol
    void AddTargetResolver(ITargetResolver resolver, ResolverRole role);
    void AddStorageKind(string kind, string title, IReadOnlyList<SettingDefinition> settings, Func<IReadOnlyDictionary<string, string>, IStorage> create);
    void AddEngine(ITransferEngine engine);
    void AddObserver(IJobObserver observer);
    void AddCompletionStep(ICompletionStep completionStep);
    void AddAccountProvider(IAccountProvider provider);
    void AddSettings(IReadOnlyList<SettingDefinition> settings);
    void AddSettings(IReadOnlyList<SettingDefinition> settings, Action<IReadOnlyDictionary<string, string>> check);   // checked together
    void AddSettingGroup(SettingGroup group);                                                                        // a section of its settings
    void AddAction(PluginAction action, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> run);   // such as a test
    void AddEntryKind(EntryKind kind, Action<IReadOnlyDictionary<string, string>>? check = null);   // a list the user keeps, such as webhooks
}
```

- **The manifest:** `naqel-plugin.json` says what a plugin is (id, name, version, main assembly) and which version of the plugin contracts, `Naqel.Abstractions`, it's built against, the oldest it needs. The host reads it first and refuses, without running its code, a plugin `PluginContract.Supports` doesn't: one built against another major version, or a newer one, which may use what this Naqel doesn't have. The contracts follow semantic versioning, so a plugin runs on every later Naqel until a change breaks plugins, as VS Code's `engines.vscode` and Jellyfin's `targetAbi` work. It isn't written by hand: `Naqel.Abstractions`' package brings build targets (`build/Naqel.Abstractions.targets`) that, for a project with `NaqelPlugin` set, write it from the project's properties and pack the plugin as the catalog installs it.
- **Loading:** `PluginHost` loads each plugin in its own `AssemblyLoadContext`: the plugin's assemblies come from its folder, so plugins can bring different versions of a library, but `Naqel.Abstractions`, the contracts, always comes from Naqel, even when a package carries its own copy. Everything else a plugin uses, `Naqel.Core` included, it carries itself, so nothing inside the app can break it but a change to the contracts. A plugin that can't load or fails to register is left out with a reason the UIs can show, and the others load. What the host builds in, such as local files and its storage locations, registers the same way, so it's ordered with the plugins. Plugins the user turned off stay installed and don't load.
- **While Naqel runs:** a plugin's load context can unload, and its assemblies are read into memory, so none of its files stays in use and its folder can change at once; only a native library's file stays in use until the process ends. `PluginRuntime` loads and unloads one plugin while Naqel runs: what it registered joins or leaves Naqel's engine (`NaqelEngine.SetResolvers`), the manager (`AddEngineAsync`, `AddObserverAsync`, `AddCompletionStep` and their removals) and the accounts, and `PluginHost.Current` is the set as it is now, which the storage locations follow. Jobs of an engine that went away wait for it: a paused one can't be resumed and a queued one fails until it's back, when the engine takes them back.
- **A running job keeps its plugins:** the engine records what each job's run used, the plugins whose resolvers resolved for it and whose code made its sources, targets and storages (`PluginHost.OwnerOf`, by the type's load context), and a job of a plugin's engine uses that plugin. Unloading takes the plugin's resolvers away first, so no job starts with them meanwhile, then refuses with `PluginInUseException` while a running job uses it, putting them back. A context unloads once nothing refers to its objects any more, which the manager makes possible by keeping no reference to the options it started with.
- **Order:** when several resolvers could take a link, the most specific wins: site ones first, then formats, then protocols, and within a role in the order they were registered. Engines from plugins are offered new jobs before Naqel's own.
- **The catalog:** `PluginCatalog` searches NuGet sources, such as nuget.org or a folder of packages, for packages tagged `naqel-plugin`, and tells which fit this Naqel from their `naqel-abstractions-<version>` tag, without downloading them (a tag rather than a dependency, as a plugin package has none), offering a plugin's newest version that fits when its newest needs newer contracts; `FindUpdateAsync` finds an installed plugin's newest version that fits, which `IPluginOperations.GetUpdatesAsync` lists for every plugin with a newer one. A plugin package has its manifest at its root and its assemblies, with every library it uses, in a `plugin/` folder: the catalog installs one package, not a dependency graph. Installing refuses packages built for contracts this Naqel doesn't support and files that would land outside the plugin's folder.
- **Changes at once:** installs, updates and removals are staged, then carried out for that plugin once it's unloaded (`PluginCatalog.ApplyPending`), and the new version loads. Applying a change moves the old folder aside first, so a plugin whose files are still in use, such as a native library's, stays whole, and its change waits for the next start, as do changes left from an earlier run. Updating, removing and turning off are refused while a running job uses the plugin, naming the jobs. A plugin's data folder, settings and accounts stay when it's updated, turned off or removed; which plugins are off is kept in Naqel's settings.
- **Naqel.Http as a plugin:** `Naqel.Plugin.Http` registers the HTTP resolvers as protocol resolvers, with a User-Agent setting. Its build output is a plugin folder, and `-p:PackPlugins=true` packs it in the catalog's layout.
- **Settings:** a plugin describes its settings as data (`SettingDefinition`: key, title, kind, default, choices and their titles, and when it applies), and both UIs render them, so a plugin needs no UI code of its own, and its settings can be changed from the desktop app and the browser alike, as VS Code, Home Assistant and Sonarr describe their extensions' settings rather than let them draw their own. A plugin can put them in groups (`SettingGroup`, `SettingDefinition.Group`), each a section of its page, and check them together (`AddSettings` with a check), which sees every value as it would be: the UIs save the changes made together at once (`IPluginOperations.SetSettingsAsync`), checked by Naqel, each against its definition, and then by the plugin, and kept only if both agree, all or none, so settings that can't go together are refused before they're saved. Values come from an `ISettingsStore` over the definitions' defaults, and a plugin hears when one changes.
- **Actions:** something the user has a plugin do from its settings, such as sending a test notification, is a `PluginAction`: a button in its group's section, or in the dialog of a kind of entry's entry (`EntryKind`), which runs (`IPluginOperations.RunActionAsync`, `POST /api/v1/plugins/{id}/actions/{action}`) with the values typed, saved or not, checked as saving would check them, an entry's kept secrets counting where none is typed again, so a setting can be tried before it's kept. It answers what happened, in Naqel's language, or fails saying why (`plugins.actionFailed`); both are shown in a toast.
- **Lists:** where the user wants several of a thing, such as webhooks, a plugin registers a kind of entry (`EntryKind`: a kind, a title, a description and its settings), and the user adds as many entries as they like, each with a name and its own values; the UIs list them with the plugin's settings, with *Add*, edit and *Remove*. A setting can apply only while another has some values (`ShownWhen`), such as a token only for a bearer token: the UIs show it only then, and Naqel asks for it, where it's required, and keeps it only then. Naqel checks an entry against its kind's settings and the plugin's own check, which says in Naqel's language what's wrong, such as a URL that isn't one, before keeping it in an `IPluginEntryStore` (the database's `PluginEntries` table, its secret values encrypted together); a change keeps a secret it isn't given. The plugin reads them through `IPluginEntries` (`IPluginContext.Entries`): `OfKind(kind)`, each entry with its values and the defaults, and `Changed` when one is added, changed or removed. `IPluginOperations` lists, adds, changes and removes them; a plugin's kinds are on its `PluginInfo`.
- **Translations:** a plugin's text is English in its code, and its other languages are ICU catalogs in its `locales/` folder (packed into `plugin/locales/`), which `PluginTranslations` reads when it loads. Message keys come from ids the contracts already carry: `settings.<key>.title`, a choice's `settings.<key>.choices.<value>`, `facts.<key>.title`, `engines.<name>.title`, `storageKinds.<kind>.title`, `entryKinds.<kind>.title` and its settings', `services.<service>.title`, `description`; questions and job errors name theirs with `Key` and `Arguments`. What a plugin says outside the UIs, such as a notification, is `messages.<key>`, which it formats with its `IPluginLocalizer` (`IPluginContext.Localizer`) in Naqel's language, `IAppEnvironment.Language`: the language setting, or else the system's, or English; it follows the setting as it changes (`LanguageChanged`). The host formats them with MessageFormat.NET, for CLDR's plurals, falling back to the English in the plugin's code where a language has no such message or its translation doesn't format, and keeps a text argument's direction in a right-to-left language. `IPluginOperations.GetTranslationsAsync(language)` serves each loaded plugin's catalog for a language, and contract records that carry plugin text say which plugin it's from (`PluginId`), so a UI translates them, falling back to the English.
- **Trust:** a plugin runs with Naqel's rights. Only the user installs plugins and engines, from sources the user added, and Naqel never downloads or starts an executable without the user agreeing.

### 6.6 Accounts and asking the user (in Naqel.Abstractions)

- **Accounts:** `IAccountProvider` signs in to a service and hands out fresh credentials, such as the token function `BearerTokenHandler` takes. The manager's `Accounts` signs in through the providers, keeps each account's secrets, such as a refresh token, in an `ISecretStore`, and gives plugins tokens through `IAccounts`. Sign-ins that need a browser, such as OAuth, open it on the desktop, and will use a redirect back to the web UI on the server, in phase 14.
- **Asking the user:** a plugin can raise a request instead of failing: a password for a protected link, choosing a format, confirming an overwrite, opening a sign-in page, or a captcha the user solves themself. A request is data (`InteractionRequest`), so both UIs show it. Naqel's engine passes resolvers a `JobContext` in their `ResolveContext`, whose `IInteraction` asks about that job. The manager's `Interactions` keeps a request until a UI or the API answers it; the job needs attention meanwhile and keeps its place in the queue, and removing or pausing it stops the wait. Plugins never solve captchas themselves.
- **Kept:** settings, secrets and accounts are in the database (section 3.5), encrypted where they're secret.

### 6.7 Operations and events (in Naqel.Contracts and Naqel.Application)

Phase 4 built them as follows:

```csharp
public interface INaqel
{
    IJobOperations Jobs { get; }                       // list, get, add, pause, resume, remove, limits, labels
    ILocationOperations Locations { get; }             // list, the kinds of storage, add, remove
    IInteractionOperations Interactions { get; }       // the questions waiting, and answering them
    IAccountOperations Accounts { get; }               // accounts, the services, signing in and out
    IPluginOperations Plugins { get; }                 // loaded, failed and pending plugins; search, install, remove; settings; entries; actions
    IEngineOperations Engines { get; }                 // the engines, in the order they're offered jobs, with their plugins (10c)
    ISettingsOperations Settings { get; }              // jobs at once, the speed limit, the default destination, the catalog's sources
    Task<NaqelInfo> GetInfoAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<NaqelEvent> SubscribeAsync(CancellationToken cancellationToken = default);
}
```

- **The data** is the plugin contracts' own where they describe it already, such as `JobInfo`, `InteractionRequest` and `SettingDefinition`, so a job looks the same to a plugin, a UI and the API. The rest are records of their own, such as `LocationInfo`, `PluginInfo` and `NaqelSettings`. `NaqelJson` is how all of it is written as JSON, for the server's API and its clients: camel case, enums by name, and absolute links as absolute, also ones made from a local path.
- **Errors:** an operation that can't be done throws `NaqelException` with a code that says why: not found, already there, an invalid value, the wrong state, not supported, a link nothing handles. The server's API can map each code to an HTTP status, and `Naqel.Client` back to the same exception.
- **Events:** one stream per subscriber, of jobs that changed, progress a few times a second for the jobs that moved, questions asked and ended, and locations, accounts, plugins, engines or settings that changed; engines change when a plugin that brings one comes or goes. Next to the jobs' progress, the facts of the engines whose facts changed: each a key, a title and a kind (text, a count, bytes, a rate or a ratio) with its value, so the UIs write them as everything else; a job's facts come with its progress. Naqel's own engine is titled *Direct*, and says nothing; BitTorrent's says how fast it transfers, its port and the DHT's nodes, and for each torrent its seeds, peers, what it uploaded, how fast, and its ratio. Each subscriber has a queue of its own; one that falls too far behind is told so (`FellBehind`), lists what it shows again and subscribes anew, while the others go on.
- **`NaqelApp`** implements `INaqel` on the job manager, the plugin host and catalog, and the database, all in one data folder: `naqel.db`, `plugins`, `plugin-data` and `keys`. What it builds in registers like a plugin: a folder of this computer as a kind of storage location, the storage locations as site resolvers, and local files where the host allows them.
- **Storage locations are kept** with their kind and settings, and made through the plugin that offers their kind as Naqel starts and whenever a plugin loads or unloads. A location whose plugin is gone stays listed as unavailable, and works again once its plugin is back.
- **The first start:** the host can bring a folder of plugin packages (`BundledPlugins`), and `PluginCatalog.InstallBundledAsync` stages each plugin in it that wasn't offered before, a newer version of one still installed, its version of one installed for other contracts, which couldn't load, even in the same version, and its version again where it's the one installed, offered before, but its files differ from those installed, as a plugin built anew before its version was raised does on a server that follows the code as it changes, before the plugins load; Naqel keeps which versions it offered, so one the user removed stays removed, and the folder is the catalog's first source. A host can name a folder (`DefaultLocation`) that the first start makes the `downloads` location, and the default destination unless one is set; it's made once. The desktop app brings `plugins` next to it and names the user's Downloads folder (`KnownFolders`: Windows' known folder, `XDG_DOWNLOAD_DIR` on Linux); the server takes both from its configuration.
- **Checked before they're done:** settings against their definitions, a job's destination against the storage locations, whether local files are allowed, and whether anything can save to it, so a mistake fails the operation, not the job later.
- **Operations for plugins** (section 6.4) come with the first plugin that needs them: a plugin would reference `Naqel.Contracts` and get `INaqel` from the plugin host.
- **Connections:** a job that doesn't say how many connections it may use gets the setting's (4 by default), kept in its limits, so it shows and can be changed per job.
- **Parts:** while a file of a job moves over several connections, `JobFile.Parts` has each part's range, bytes moved and state, so the UIs can show per-part progress.

### 6.8 The desktop app (in Naqel.Desktop)

Phase 5 built it with a native Avalonia UI over view models of its own; phase 7d replaced that UI with the web UI, the same as the server's, keeping the window, the tray and the integration. It's built as follows:

- **The app** starts Naqel in-process on its data folder (Naqel's folder in the user's local application data, or `--data`), serves it to its window, shows the window, and keeps a tray icon: closing the window hides it while the jobs go on, and the tray brings it back, pauses or resumes everything, or quits. Links on the command line open in New download.
- **Its own API:** once Naqel has started, the app serves the server's API, its events and the web UI (`DesktopServer` in `Naqel.Server`, from the web UI built into the app's `wwwroot`) for the Naqel it runs, which stays the app's to stop. It listens on `127.0.0.1` only, at a port the system picks, and takes no other host, so a page elsewhere can't reach it through a name made to point here.
- **Only its window gets in:** the app hands the window a link that signs in once, within a minute, for a cookie that's HTTP-only, same-site strict and lasts as long as the app; its keys are kept in memory only. Every request needs that cookie; there's no password and there are no API keys, and the operations for them say so (`NotSupported`). The access answer says it's the desktop's (`desktop`), so the web UI shows no password banner, password or API keys, and outside the window its page says to open Naqel from it.
- **The window** (`WebWindow`) holds the system's web view (`Avalonia.Controls.WebView`: WebView2 on Windows, WebKitGTK on Linux), which opens the sign-in link and so the web UI. It keeps only the app's own pages, on its address: any other link, and a page a link would open in a new window, such as a plugin's sign-in page, opens in the user's browser. What the page stores, such as its theme, stays in the data folder's `web-view`. A system without a web view says what to install.
- **Localization:** what the app shows outside the page (the tray menu, notifications, the servers panel, problems, the title bar's buttons) comes from its catalogs in `Localization/Locales/`, ICU MessageFormat in English, Arabic and German, formatted by `Localizer` with MessageFormat.NET. It uses Naqel's language setting, as the page does, or the system's UI culture until one is chosen, follows the setting as it changes, and lays its windows out right to left in Arabic. What it writes into the system once, such as the autostart entry and the torrent registration, stays English.
- **Every window is a `NaqelWindow`,** which draws its own title bar instead of the system's: the app's icon and the window's title, three areas for the window's own content, and its own minimize, maximize and close buttons, in Semi.Avalonia's colours for light and dark; its look is in `Themes/NaqelWindow.axaml`. The window keeps only the system's border, as one that keeps its title bar gets a title bar drawn over its own, and tells the system which parts are its title bar and its buttons, so dragging, double-clicking and snapping work as with any window. The title bar takes the pointer, its background transparent rather than none, or it couldn't drag the window.
- **The bridge** (`DesktopBridge`) is what the page may ask of the app: picking a folder of the computer, answered with its path and its `file:` link, and reading and switching the app's own options, starting with the system and opening magnet links and torrent files. The page sends JSON messages through the web view's `invokeCSharpAction`, each with an id; the app answers, and hands the page links from another start of Naqel or the command line, by calling `window.naqelHost` in a script, its arguments as JSON. Links wait until the page says it's ready, as it does whenever it loads.
- **The web UI with the app** (`api/host.ts`, `stores/desktop.ts`): when the access answer says it's the desktop's, the page connects to the app. New can then save to a folder picked on the computer, and upload or copy files picked on it, a folder location's path is picked, Settings has *Desktop* with the app's options, and links handed over open New download, joining those already there.
- **Notifications:** the app follows Naqel's events itself (`DesktopEvents`) and tells the user through the system when a download finishes or fails, or a plugin asks something, while the window isn't looked at; while it is, the page tells them. Toasts on Windows, under Naqel's own app id with its name and icon; `notify-send` on Linux. On Windows the app targets `net10.0-windows10.0.19041.0` for the toasts; elsewhere it's `net10.0`.
- **One app per data folder:** the first start takes the folder's lock file and listens on a named pipe (a Unix socket on Linux) that only the same user can open. A second start hands its links to it and ends; the first shows its window with them in New download. That's also how a link or file the system opens with Naqel reaches a Naqel that runs.
- **Starting with the system,** in the tray only (`--minimized`): a value under the user's Run key on Windows, an XDG autostart entry on Linux. It's switched in Settings, under Desktop, through `IDesktopIntegration`, and the system's own entry is what says whether it's on.
- **Magnet links and torrent files** open with Naqel when the user asks for it in Settings: the user's own file classes on Windows, where a choice made in Windows' settings still wins, and a desktop entry and the user's mimeapps.list on Linux. Turning it off removes only Naqel's entries. Until a plugin for BitTorrent is installed, such a link can't be added.
- **Tests:** the desktop's API runs on a real loopback port (`DesktopServerTests`); the bridge, what the user is told and which pages the window keeps are tested on their own (`HostTests`), and the window's title bar headless through Skia (`WebWindowTests`); the page with the app faked in the browser tests (`desktop.spec.ts`). The web view itself can't run headless, and what the system does with the title bar can't either: both were tried by hand. The integration writes to a temporary home folder and a registry key of the tests' own, and the Linux parts, being files, are tested on every system. A real toast is tested only when asked for, with `NAQEL_TOAST_SMOKE=1`.

Phase 8 connects it to a Naqel Server. Its first step keeps the servers and their keys:

- **Servers** are kept in `connections.json` in the data folder, each with a name, its address and, for one with a password, the server's id of the app's key. Adding one checks it answers as a Naqel Server whose contract versions include the app's, saying which is too old otherwise; for one with a password, the app signs in with it once, makes an API key named for the app and the computer, and keeps only the key (`ServerConnector`).
- **Keys** are kept in the desktop's keyring on Linux, through the Secret Service over D-Bus (`SecretServiceKeyStore`, on Tmds.DBus.Protocol, which Avalonia brings), each an item of the default collection found by Naqel's attributes, its data folder and the connection; a locked keyring asks to be unlocked. Where there's no keyring, and on Windows, they're in `server-keys.json`, encrypted as Naqel's own secrets are (`FileKeyStore`). A key that can't be read, as after copying the data folder elsewhere, asks for the password again.
- **Opening a server** asks it, with the key, for a link that signs the window in once, within a minute (`POST /api/v1/auth/sign-in-links`), as the desktop's own window signs in; the same code redeems both. **Forgetting one** removes its key on the server, when it can be reached, and here.

Its second step switches the window between them:

- **The switcher** in the title bar names what the window shows, *This computer* or a server, and its menu switches to either, or opens the servers (`SwitcherButton`, `ConnectionSwitcher`). The window shows what was shown last when the app starts, keeping to that site's pages; only this computer's page talks to the bridge, never a server's, which acts as in any browser.
- **The servers** open in the window in the page's place, as the system's web view can't be drawn over (`ServersPanel`): adding one with its name, address and, for one with a password, the password; renaming and forgetting them, forgetting after asking.
- **When a server can't be shown,** the window says why in the page's place: it doesn't answer, its Naqel is too old or too new for the app (saying which to update), or its key no longer works. It offers to try again, to go back to this computer, and for a key that doesn't work, to sign in again with the password, which makes a new key.

Its third step has the app follow the server shown:

- **Notifications:** the app follows this computer's Naqel always, as its downloads go on whatever the window shows, and the server shown, through `Naqel.Client` with its key (`FollowedNaqels`); a server's notifications start with its name, such as "NAS: Download complete". A lost connection to a server is tried again, after 2 seconds, then 5, 15 and a minute.
- **The tray** pauses and resumes everything on the Naqel shown, and says which ("Pause all on NAS").
- **Links handed over,** such as a magnet link the system opens Naqel with, open in New on the Naqel shown: through the bridge on this computer's page, and on a server by opening its transfers with them in the address (`transfers?add=`, one per line), which fills in New, and drops them from the address. A server can't read this computer's files, so a `.torrent` file handed over to it fails there, saying why.

### 6.9 The server (in Naqel.Server)

Phase 6a built its API as follows:

- **Naqel as a service:** ASP.NET Core with minimal APIs, running `NaqelApp` for as long as the server runs: it starts before the server takes requests, and stops, pausing its jobs where they are, when the server stops. The data folder is `--data`, `NAQEL_DATA`, or Naqel Server's folder in the local application data. Local files are off: jobs save to and read from the server's storage locations only.
- **The REST API** is the contracts, one endpoint per operation, under `/api/v1`: `jobs` (with `pause`, `resume`, `limits` and `labels` below a job), `locations` and `storage-kinds`, `interactions` (with `answer`), `accounts` (signing in to a service is `POST accounts/{service}`), `plugins` (with `catalog`, `install` and `settings`) and `settings`. `/api/info` stays outside the version, so a client of any version learns which contract versions a server supports before it uses one. The JSON is `NaqelJson`'s, so a client reads what it would read from the contracts themselves.
- **Errors** are problem details, with the `NaqelErrorCode` as `code` and an HTTP status that fits it: 404 for not found, 409 for already there or the wrong state, 400 for an invalid value, 422 for a link nothing handles or what's not supported, and 500 for anything else. A request the API can't read, such as malformed JSON or a limit the contracts' records refuse, is an invalid value too. Naqel's own errors also name their message, as `key` with its `arguments`, which the web UI words in its language from its catalog; `detail` is the English, for everyone else.
- **Events** are a SignalR stream: a client calls `Subscribe` on the hub at `/api/v1/events` and reads the contracts' events, with their `type`, until it stops. The stream starts with `null` once the subscription is in place, so a client knows from when on it hears every change. A subscriber that falls behind gets an error whose message starts with `FellBehind:`, as SignalR passes on only the messages of its own exceptions.
- **The OpenAPI description** is at `/api/openapi/v1.json`, with an operation id for every operation, named after it, so the web UI's generated client reads like the contracts.
- **Signing in** may ask the user, such as to open a sign-in page, so its request lasts until those questions are answered through `interactions`, from the web UI, the desktop app or another client.
- **Tests** run the server in-process through `WebApplicationFactory` on a real `NaqelApp` in a temporary folder: a job from adding to removing, locations, settings, every error code's status, a question asked over the events and answered through the API while its job waits, and every operation in the OpenAPI description.

Phase 6b built `Naqel.Client`:

- **`NaqelClient`** implements `INaqel` on a server's address: each operation is a request to the REST API, and the events come from the hub, all subscriptions sharing one connection. The desktop app manages a server with it in phase 8.
- **Errors** come back as the `NaqelException` the server threw, with its code, message, and its message's key and arguments where it has them. A server that can't be reached, and an answer that isn't Naqel's problem details, such as a proxy's 404 page, fail with `Failed` and say what happened.
- **Subscribing starts at once,** as in-process: the client's operations wait until the server has its pending subscriptions in place, so a UI that subscribes and then acts hears what it changed. A reader that stops ends its stream on the server too. One that falls 10,000 events behind is told `FellBehind`, as in-process; losing the connection ends the events with `Failed`, and reconnecting is the UI's, in phase 8.
- **No timeout of its own:** signing in lasts until the user answers, so requests end by their cancellation tokens. `NaqelClientOptions.CreateHandler` sends them through a handler of the caller's, such as a test server's; the events then come over server-sent events or long polling.
- **The contract tests run twice:** `NaqelContractTests` holds the app's tests through the contracts; `NaqelAppTests` runs them in-process, and `ClientContractTests` through `NaqelClient` on a server with the same options. Running them over the API found that links made from a Linux path came back relative, so `NaqelJson` writes absolute links as such.

Phase 6c built the server's optional password and its API keys:

- **Open, or closed to all but who signs in:** without a password, anyone who reaches the server can use it. With one, every endpoint needs a sign-in or an API key, except what a client needs before it has one: `/api/info`, the OpenAPI description, and `/api/v1/auth` with signing in and out. A request without either is answered 401 with problem details, coded `Unauthorized`, a code added to the contracts for it; the events refuse it the same way.
- **The password** is set, changed or removed through `PUT /api/v1/auth/password`, any but an empty one (the web UI shows how strong it looks, `lib/password-strength.ts`, and enforces nothing), and changing or removing it needs the current one. Or the configuration gives the one the server starts with (`--password`, `NAQEL_PASSWORD`), as suits Docker: it's stored on the first start with it and again whenever it differs from the one taken last (the file keeps that one's hash), so the API changes it as any other, and a new one there resets a forgotten password. It's kept as a PBKDF2 hash in `server-access.json` in the data folder; deleting that file while the server is stopped also resets a forgotten password, and forgets the API keys.
- **The web UI signs in** with the password at `POST /api/v1/auth/sign-in`, for a cookie that's HTTP-only and same-site strict, lasts 30 days while it's used, and survives a restart, its keys being in the data folder's `server-keys`. A new password ends the sign-ins made with the old one, but the caller's own. Signing in is limited to ten tries a minute from one address.
- **Apps use API keys:** made by a signed-in caller at `POST /api/v1/auth/keys` with a name, such as the app that uses it, shown in that answer only, and kept as a hash. They're sent as `Authorization: Bearer`; browsers, which can't send a header with WebSockets or server-sent events, may give the events hub the key as `access_token`. Removing a key ends it at once. `NaqelClientOptions.ApiKey` sends one with every request and the events; the desktop app will keep its own in the OS's secure storage, in phase 8. Since phase 8, an app trades its key for links that sign its window in once, within a minute (`POST /api/v1/auth/sign-in-links`), so the key never reaches a page.
- **Tests:** the access tests go through opening and closing the server, signing in and out, changing and removing the password, a key on the API and the events, a password from the configuration, a restart, and the limit on signing in; the contract tests run a third time, on a server with a password through a client with an API key.

Phase 6d built the Docker image:

- **The `Dockerfile`** at the repository's root publishes the server for the image's platform, linux/amd64 or linux/arm64, onto ASP.NET Core's runtime image. The SDK runs on the building machine's own platform and nothing runs in the final stage, so an arm64 image, for a NAS or a Raspberry Pi, builds without emulation. Publishing for one platform keeps only its native SQLite.
- **Running it:** as the image's `app` user, not root, on port 8080, with its data in the `/data` volume (`NAQEL_DATA`). Jobs save only to storage locations: the first start makes `/downloads` the default one (`NAQEL_DEFAULTLOCATION`), and other folders it may use are mounted and added as locations. `NAQEL_PASSWORD` gives it a fixed password.
- **The plugins that come with Naqel,** HTTP, BitTorrent, WebDAV, SFTP, ntfy, Gotify and Webhook, are in `/app/plugins`, where publishing the server puts them, and the first start installs them (9b). The catalog's sources come from the configuration until the user changes them (`PluginSources`, such as `NAQEL_PLUGINSOURCES__0`), nuget.org by default, after `/app/plugins`. Each is a `PluginSource`: a name, an address (a NuGet feed or a folder) and whether it's searched; one from the configuration is named after its host or its folder (`NaqelAppOptions.SourceAt`). `IPluginOperations.ListSourcesAsync` lists them with the bundled folder first, marked `BuiltIn`, which the settings can't hold.
- **Behind a reverse proxy,** `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` makes it see the clients' addresses, which signing in is limited by, and that they came over HTTPS.
- **Its log** has Naqel's own messages and ASP.NET Core's warnings, not every request (`appsettings.json`).
- **Checked like a user would:** `deploy/docker/smoke-test.sh` runs the image with a password, checks it keeps others out, makes an API key, checks that the HTTP plugin was loaded and `/downloads` the default location from the first start, and again after a restart, and downloads the server's own OpenAPI description over HTTP into a mounted folder. CI builds the image and runs it on every push.

### 6.10 The web UI (in Naqel.Web)

Phase 7a built its frame:

- **Vue 3 with TypeScript and Vite**, designed after [the UI design guidelines](../guides/ui-design.md): design tokens for every colour, size and shadow, Nuxt UI's components themed by them, Lucide icons bundled with it, Pinia stores and VueUse, in light or dark as the system is until the user picks one. It's built into the server's `wwwroot` (`npm run build`), and the server serves it: its assets, named by their content, are kept for good; every other address that isn't the API's gets its page, which is never kept, so a new version shows at once. Like any web page it's open to anyone; what it shows comes from the API, which isn't. The libraries are a file of their own, about 180 KB compressed, so browsers keep them across versions of Naqel's own code.
- **Typed from the API:** the server's build writes its OpenAPI description to `src/Server/Naqel.Web/openapi/naqel.json`, without starting Naqel, and `npm run generate` writes the TypeScript types from it, which `openapi-fetch` checks every request against. Both are checked in, so a change to the API shows in their diff, and CI fails while either is out of date. The description says what the server writes: numbers as numbers, as the server reads them strictly, links as strings, and sets as arrays. Properties with defaults are optional in it, as the same records are also requests, so the UI reads answers as complete.
- **Signing in:** the UI starts by asking the server who may use it (`GET /api/v1/auth`). With a password and no sign-in, every address leads to the sign-in page, which goes on to where the user was going; a request turned away later, such as after the password changed elsewhere, leads there too. Without a password, every page warns that anyone who reaches the server can use it.
- **Designs:** the UI is drawn in a design, each in light and dark, chosen with the scheme (light, dark or as the system is) in Naqel's settings, so every browser and the desktop app's window show the same; the server tells anyone the design, the scheme and the language with its access (`GET /api/v1/auth`), so the sign-in page shows them too, and each page starts in what its browser showed last until that arrives. Components know no design: they use the design contract's tokens and mark their parts, which a design's stylesheet draws on, and a design may draw a few named parts itself, such as the wordmark. There are two: the Kufic ledger, and Plain, neutral greys and a blue accent in the system's fonts, without ornaments.
- **The Kufic ledger**, the first design, looks like a ledger: parchment, lapis ink and one copper accent; Reem Kufi for titles, Readex Pro for text and Martian Mono for links and figures, bundled; a lapis spine with the wordmark (ناقل beside a khatam) and a girih pattern; each page opening with a masthead of its group, its title and a double rule, and settling in a part at a time; the transfers as numbered ledger lines; and a page's sections, such as the settings, titled from a short copper rule, each on a sheet headed by a rule in ink.
- **The layout** is Nuxt UI's dashboard, with the sections in a side bar of a fixed 224px, the spine, which doesn't fold, in groups (9d): *Main*, the transfers, with how many are under way (a pulsing dot while something transfers); *Management*, the locations, plugins, accounts and, on a server, access; and at its foot the settings and About. Below 1024px it's a drawer. The running head above the section shows how many transfers run and how fast, whether the UI is connected as a seal, the switch between light and dark, which changes the setting, and signing out.
- **The downloads** show as rows, the ledger's numbered lines: the line's number in the margin, in its state's colour, the name (shortened in its middle, so the extension stays), the state as a seal in words and colour, a line saying what it's doing in that state (where from, how much of how much, how fast, how long left; waiting, paused at, finished when and where to; or why it failed), its progress as a ruled line (none once done, a shimmer while the size isn't known) and its share done. Skeleton rows show until the first list arrives, each filter has its own empty state, and the list dims while the UI reconnects. A download that finishes or fails says so in a toast, and the page's title shows how many run and how far. They follow the events over SignalR like the desktop's view models: subscribe, list everything once the subscription is in place, then apply the events, holding back those that come while the list loads; a lost connection is tried again, with the list loaded anew, and the header shows whether the UI is connected.
- **Doing things with downloads** (7b): *New download* (or N) adds links pasted, typed or dropped, one per line, to a storage location, keeping those it couldn't add with why; a bar above the list takes a pasted or dropped link straight to it. Each row has its one action (pause, resume, retry, or answering its question) and a menu (details, copying its link, removing it, with or without what it downloaded, after asking). Rows are selected with their check boxes, and a selection is paused, resumed or removed together. A toolbar searches by name or link, sorts, and switches between comfortable and compact rows, which the browser remembers. A row opens its details in a panel: its link, destination and times, why it failed, its limits and labels to change, and its files with their parts. A plugin's question opens by itself as a dialog fitting its kind (a text, a secret, a choice, a confirmation, a page to open, a captcha), to answer, decline or leave for later.
- **Managing the server** (7c): *Locations* lists the storage locations, with their links and settings, adds one (a name checked as the manager checks it, the kind's settings as the kind defines them, such as a folder's path on the server) and removes one after asking. *Plugins* lists those installed, with why one didn't load, turns one off and on with a switch, leads to a loaded plugin's settings on its page in *Settings*, removes one after asking, and searches the catalog's sources to install or update one, all at once (9a); a change refused because a running download uses the plugin says which, and a banner says when a plugin whose files were in use waits for a restart. *Accounts* lists the accounts signed in to, signs out of one after asking, and signs in to the services the plugins bring; signing in asks its questions in the questions' dialog, which opens on whichever page is shown, and lasts until they're answered. A sign-in through a browser that redirects back to the web UI (OAuth) waits for phase 14, to be designed with the first plugin that needs it. *Settings* has Naqel's own settings in groups, each saved on its own: how many downloads run at once, with how many connections, the speed limit and the default location, which a location's menu also sets, what a transfer does with a file that's there (keep both, replace or fail; *New* chooses it for the transfers it adds, starting from the setting, and a transfer's details show it), and whether files another engine takes continue with it (10c); the password, set, changed or removed with the current one, or said to be the configuration's; and the API keys, made with a name, shown once to copy, and removed after asking; and the appearance, the design and light, dark or as the system is, and the language, or the browser's, each taking effect as it's chosen. The fields follow a change made elsewhere while nothing is typed in them. Each section lists what it shows when it's first opened, and again when the events say it changed or the connection came back.
- **Transfers in every direction** (9c): the list is the transfers, `/transfers`, each row showing which way it goes (a download from a link, an upload to one, or a copy between this side's own places: its storage locations and, on the desktop, the computer's files, by Naqel's own engine; another engine's job, such as a torrent's from a torrent file in a location, is a download from its network). It's filtered on the page, by state in tabs with how many each has, by way and by location, all in the address (`?state=`, `?direction=`, `?location=`), so a filter can be linked to; the toasts' *Show* opens the finished or failed ones. *New* (or N) has two tabs: *Links* downloads links as before, each by the engine for it (*Automatic*) or by the one chosen, the engines a segmented control, such as yt-dlp for a page of any site (phase 13), with a card below for each link its engine has looked at and has something to say about, such as a video's picture, title and length, with a form of its own, such as the qualities it has, which a transfer's details show; and *Files* picks files and folders in a location, browsed a folder at a time (`ILocationOperations.BrowseAsync`), or on the desktop of the computer, through the app's file picker, and sends them to a location, a folder of the computer, or a link to upload to, such as WebDAV; whether that's an upload or a copy follows from where they go. A folder goes into a folder of its name there, as a job puts a folder's content where it's told. A server uploads to links too: only its own files are out of its reach, except through its locations, and a destination nothing can save to is refused when it's added.
- **The sections in groups** (9d): *Transfers* (`/transfers`) under *Main*; *Locations* (`/locations`), *Plugins* (`/plugins`: those installed, each with an update when the catalog has a newer version, *Add plugin* for the catalog in a dialog, and a cog that leads to the plugins' page in *Settings*), *Accounts* (`/accounts`) and, on a server, *Access* (`/access`: the password and the API keys) under *Management*; and at the foot *Settings* (a page for each part, chosen in a menu of their own beside it, which is a row of tabs above it on a narrow screen: `/settings/transfers`, `/settings/plugins` (the plugin sources the catalog searches: the folder that comes with Naqel first and locked, then each source with a name, an address, a switch to turn it off and buttons to move or remove it; and below it in the menu a page for each loaded plugin with settings or lists of its own (`PluginInfo.HasSettings`), by name, `/settings/plugins/<id>`, as VS Code and Obsidian list their extensions' settings: its settings in a section named after it, and those in a group in a section of the group's, each with its actions, such as *Send a test notification*, saved together at the end of the last; and a section for each of its lists, an entry's dialog with the kind's actions; on a narrow screen, where the menu is a row of tabs, the plugins' page lists them instead), `/settings/appearance`, `/settings/language` and, in the desktop app, `/settings/desktop` for the desktop app's options; `/settings`, and a page there isn't, show the first) and *About* (`/about`: Naqel's version, whether it's the desktop app or a server and where it reads and saves files, the API's contract versions, links to the source code, its issues, the docs and the licence, and the open-source libraries it's built on with their licences, those of the desktop app only in it). What's missing is made where it's needed, without going to its section first: every choice of a location, in *New* (where links are saved, where files are picked from and where they go) and the default location, offers *New location…*, which opens the same dialog as *Locations* and goes on with the location made; and a link *New* couldn't add because nothing handles it, or a link nothing uploads to, offers *Find a plugin*, the catalog in a dialog searched for its scheme (`https:` as `http`), to install one and add the links again.
- **What engines say** (10d): *Transfers* lists every engine's transfers together, with no page per engine. Each transfer's facts, such as a torrent's seeds, peers and ratio, follow what it's doing in its row (the first three) and are all in its details, with the engine that runs it (Naqel's own is *Direct*); what an engine says about itself, such as BitTorrent's port and the DHT's nodes, is a line on its plugin's row in *Plugins*. Facts read as everything of their kind does.
- **Links in the address** (`transfers?add=`, one per line, phase 8) fill in New once and go from the address, so the desktop app can hand a server's page the links it was given.
- **A server without a password** has a banner on every page, which goes only when its *Set password* gives the server one.
- **Tests:** Vitest checks the formats and how the downloads follow the events. The browser tests (`src/Server/Naqel.Web/e2e`) run Playwright against the server's Docker image, one server open, one with a password and one a test gives a password, through `deploy/docker/e2e-web.sh`: a download added through the API shows, completes, raises a toast and goes away again without reloading; the side bar counts and filters; the theme; the phone's drawer; setting a password from the banner; signing in and out; that the page asks nothing of any host but the server; a gallery of a row in every state, served by intercepting the list, in light and dark; and managing the server: adding and removing a location, installing a plugin from the image's feed, changing the settings of one installed and removing it, accounts and a sign-in's question served by intercepting the API, the settings, changing and removing the password, API keys that work until they're removed, and each section on a phone in dark; and the side bar's groups, each section's address and title, and About, a location made from New and from the default location's choice, and a plugin found from New for a link nothing handles (9d). They save screenshots, and CI runs them on every push.

## 7. How a link becomes a job

1. The user adds a link in the UI or through the API, the browser extension hands one over, or a site plugin hands over several. In the desktop app, it goes to this computer or to the connected server.
2. The manager offers it to the engines: an engine that claims it, such as BitTorrent for a `magnet:` link, gets the job.
3. Otherwise the plugins' ordered resolvers resolve it: files become sources, references resolve further, and choices go to the chooser.
4. Each source, with a target in the chosen storage location, becomes a job on the Naqel engine.
5. Jobs can chain: a site offers a `.torrent` file, the Naqel engine downloads it, and the BitTorrent engine takes over. When a job's content is complete, its completion steps run, and observers hear about each change. Once it has completed, while *handing over* is on (a setting, on by default), each finished file, as a link into the job's destination, is offered to the engines but the job's own and Naqel's, which would only copy it; the first that takes it, such as BitTorrent a `.torrent` file, gets a new job into the same destination (10c, `HandOver` in the manager). Whether a job hands over is decided as it completes; continuing runs apart from the job, in the order jobs completed, so it never fails or delays the job it continues. The job and its file stay, and the two jobs keep each other's id in their data (`continuedAs`, `continuedFrom`); a file that couldn't continue, such as into a location BitTorrent can't save to, says why (`handOverProblem`), and the job details show all three.

## 8. Phases

Each phase is a few topic commits with tests, reviewed before the next starts. The desktop app comes first; the server follows, reusing everything below the UI.

1. **Manager foundations (done).** `Naqel.Plugins` with the engine contract and the hooks; `Naqel.Manager` with jobs, the queue, routing, job events, completion steps and job data; the Naqel engine adapter. Tested with fake plugins and a fake engine, and driven from a small console host.
2. **Storage (done).** `IStorage` and the generic storage resolvers in `Naqel.Core`, tested against a fake storage service; storage locations in the manager.
3. **Plugin host (done).** The catalog with NuGet sources, manifests, a load context per plugin, ordering, plugin settings, accounts and asking the user. The protocol packages install and load as plugins.
4. **Contracts, application and data (done).** `Naqel.Contracts` with every operation and event; `Naqel.Application` implementing it, with the host interfaces; `Naqel.Data` with EF Core and SQLite. The console host moves onto it.
5. **Desktop (done).** `Naqel.Presentation` and `Naqel.Desktop`, standalone, with an Avalonia UI on Windows and Linux, replaced by the web UI in phase 7d: the queue, job details with per-part progress, live speed and connection controls, adding links, storage locations, settings, accounts and plugins; tray, notifications, link handling and file pickers. 5a built the view models and the window, the tray and the folder picker; 5b the system's own notifications, starting with the system, one app that takes over links from a second start, and opening `magnet:` links and `.torrent` files. Format choices come with content kinds, in phase 14 with the first site plugin that needs them; yt-dlp chooses its own (phase 13).
6. **Server (done).** `Naqel.Server` with the REST API, OpenAPI, SignalR, an optional password and API keys; `Naqel.Client`; a Docker image. 6a built the REST API, its errors, the events over SignalR and the OpenAPI description, 6b `Naqel.Client`, with the app's contract tests run against it as well as in-process, 6c the optional password and API keys, and 6d the Docker image (section 6.9).
7. **Web UI, the only UI (done).** `Naqel.Web` with Vue.js and TypeScript, on a client generated from the OpenAPI description, served by the server. 7a built the frame: the project, the typed client, serving it, signing in, the layout and the live downloads (section 6.10), then redesigned it after the design guidelines. It's the desktop app's UI too, built on Nuxt UI: 7b built what's done with downloads, on Nuxt UI; 7c managing locations, plugins, accounts, settings and the server's access; and 7d the desktop app showing it, as [the evaluation](ui-frameworks.md#if-a-is-chosen-the-way-there) describes: serving the API on the loopback address, an Avalonia window with the system's web view and a bridge to the host, and then removing `Naqel.Presentation` and the Avalonia views (section 6.8).
8. **Desktop connected to a server (done).** Server connections and the connection switcher in the desktop app: its window pointed at a server, which serves the same UI, the server's key in the OS's secure storage, its notifications through `Naqel.Client`, with version checks.
9. **Ready to use, and easy to find your way (done).** A fresh install could do nothing until a plugin was installed from its catalog, Naqel restarted, and a location made on a page of its own; and the web UI showed only downloads, though the engine moves content in every direction. 9a loads and unloads plugins while Naqel runs, and turns them off and on, refusing to take one away while a running job uses it. 9b makes Naqel work from its first start: the plugins that come with it, such as HTTP, installed as it starts and then like any other, and a Downloads location made the default, the system's Downloads folder on the desktop and a folder the configuration names on the server. 9c shows transfers, not only downloads: one list filtered on the page by state, direction and location, and one *New* action for downloading links, uploading files, and copying between locations. 9d groups the sections in a side bar of a fixed width, *Main* and *Management*, with the settings and About at its foot, and lets what's missing be made where it's needed: a location from any choice of one, and a plugin for a link nothing handles (section 6.10).
10. **BitTorrent (done).** The MonoTorrent engine, including the chain from a `.torrent` file downloaded over HTTP. 10a decides the engine's version, where torrents go, seeding and the network; 10b builds the plugin, `Naqel.Plugin.BitTorrent`, which comes with Naqel: `magnet:` links and `.torrent` files, saved into folder locations, pausing, limits, seeding and resuming after a restart, tested against a tracker and a seed of the tests' own; 10c lists the engines in the contracts, with an event when they change, and hands a `.torrent` file downloaded over HTTP to BitTorrent; 10d shows what the engines say: as engines come from plugins and the web UI can't run a plugin's code, what an engine has to say is described as data (facts, as plugin settings are): about each transfer, in its row and details, and about itself, on its plugin's row. Every engine's transfers stay in the one list; pages per engine were tried and removed, as they only repeated it.
11. **Designs (done).** Designs to choose from in the web UI, the Kufic ledger being one, each in light and dark, chosen in Naqel's settings. 11a set out the token contract and moved the Kufic ledger into `src/designs/kufic/` with no visible change, with Stylelint keeping components to the tokens; 11b built the shared parts and composables and moved every page onto them, one area at a time: the frame, the lists, and buttons by role and dialogs by size; 11c added Plain, a neutral second design, and the design and the scheme to Naqel's settings, chosen in *Settings*.
12. **Languages.** Naqel in English, Arabic and German, from ICU messages and one glossary. 12a writes the glossary (`docs/glossary.md`) and makes the English UI follow it; 12b moves every string of the web UI into catalogs read by vue-i18n, sends the server's errors as codes with their arguments, and makes the language one of Naqel's settings; 12c turns CSS to logical properties for right to left, and adds Arabic; 12d adds German, and the plugins' and the desktop app's words. Done.
13. **Video and streams (done).** `Naqel.Plugin.YtDlp`, *yt-dlp*, which comes with Naqel: an engine on yt-dlp for YouTube, Vimeo and the many other sites yt-dlp knows, their streams (HLS, DASH) included. Naqel doesn't ship yt-dlp: the plugin fetches it, Deno and ffmpeg into its data folder from their GitHub releases, each checked against its release's checksums, keeps yt-dlp up to date, and shows its version, with an action to update it. Links to the domains of its list, which the user keeps, go to it, and *New* can choose it for a page of any other site: *New* offers the engines as a segmented control, *Automatic* or one by name (`AddJobRequest.Engine`), one that takes any link (`EngineCapabilities.AnyLink`) taking any page, another refusing a link it doesn't take. The quality is its setting, or asked with the video's own heights, and a transfer's own choice in *New*, as is whether a link downloads its whole playlist, into a folder of the playlist's name: an engine's settings of a transfer's own (`ITransferEngine.JobSettings`, in `AddJobRequest.Settings` by engine), checked as settings are, kept with the job (`JobInfo.Settings`, a column of the jobs' table) and shown in its details. It saves into any location, a folder directly and another kind through a copy from its work folder (`IEngineHost.TryLocate`), doing with a file that's there what the transfer says. A question's choices have titles of their own (`InteractionRequest.ChoiceTitles`). A completed job removed with its data after a restart is now handed to its engine first, so the engine can delete what it saved. All in `Naqel.Abstractions` 1.1. Content kinds in `Naqel.Core`, `Naqel.Hls`, and sign-ins through a browser redirecting back to the web UI (OAuth) wait for a site plugin that needs them (phase 14), a podcast feed being a good first one. *New* has the engine look at each link first (`ITransferEngine.InspectAsync`), so it offers what the video really has: its heights with their sizes, its formats, the kinds of file, its subtitles and the playlist it's in.
14. **More protocols and services (started).** FTP, SFTP, WebDAV, SMB, S3 and tus, and more site plugins, with content kinds and choices and OAuth sign-ins when the first needs them. 14a (done) adds WebDAV: `Naqel.WebDav`, a library package on `Naqel.Http` with `WebDavStorage`, and `Naqel.Plugin.WebDav`, which comes with Naqel and makes it a kind of location with a URL, a user name and a password; the host refuses a plugin that brings a kind of storage Naqel has already. SFTP (done) adds `Naqel.Sftp`, a library package on `Naqel.Core` and SSH.NET with `SftpStorage`, and `Naqel.Plugin.Sftp`, which comes with Naqel and makes it a kind of location with a server, a user, a password or a private key (a setting of several lines, `SettingDefinition.Multiline`) and the host key's fingerprint, learned before the location is kept when none is given, through a kind's `prepare` step (`Naqel.Abstractions` 1.1). Locations can also be changed in place (*Edit*), tested, kept or as typed, from a row or the dialog (*Test*: listed, and a file written and deleted where the storage can delete), and say how much room they have (`IStorageSpace`: a disk's free space, a WebDAV quota, an SFTP server's `statvfs`). 14b (done) adds notifications, a plugin for each service, each a list of as many as the user adds, all coming with Naqel: `Naqel.Plugin.Ntfy` (ntfy topics, each with its access token), `Naqel.Plugin.Gotify` (Gotify servers, each with an app token) and `Naqel.Plugin.Webhook` (webhooks that get JSON), each an observer that tells each entry of a transfer that completes or fails, as the entry's settings say, read anew for each, and a test notification from an entry's dialog. What they share, which events to tell of, the transfer's name and what to say, is one source file compiled into each (`src/Plugins/Notifications`), as plugins share nothing but the contracts. A service that fails is a warning in the server's log, where the server now writes the app's warnings (`TraceToLog`). Its title and message are in Naqel's language, through the plugin contracts' `IPluginLocalizer` (`Naqel.Abstractions` 1.1); the reason a transfer failed is still in English, as the job's errors are worded only in the web UI. Webhooks are a list the user keeps, as many as they like, each with its own URL, authentication (none, a bearer token, basic, or a header of the user's choice) and events, through the plugin contracts' kinds of entry (`Naqel.Abstractions` 1.1), which other plugins can use for lists of their own. Plugin views (started): an engine shows a link in *New* as a `PluginView`, data blocks each UI draws its own way, texts, notices, facts, fields and items to choose from as a list or a tree (`Naqel.Abstractions` 1.1), first to choose a torrent's files, a magnet link's once a peer has sent them, and a playlist's videos; live views of a transfer, such as its peers and trackers, pages of a plugin's own, and moving the older shapes onto views come next.
15. **Android app.** An app that manages and uses a Naqel Server, starting from the web UI: installable on a phone, or in a thin web view app.
16. **Browser extension (much later).** An extension that hands links over to the desktop app or a server; it waits until Naqel is useful without it.

## 9. Decisions

The main decisions in short.

| Question | Decision |
|---|---|
| Desktop platforms and framework | Windows and Linux; the web UI in an Avalonia window with the system's web view; macOS isn't supported |
| Mobile | Later, an Android app for a Naqel Server; iOS isn't supported |
| UI | One Vue.js web UI for the server and the desktop app, on Nuxt UI themed by the design tokens |
| The desktop's own jobs and a server's | One connection at a time, with a switcher; no combined view |
| Users | One user and one setup, on the desktop and the server; a password on the server is optional |
| First engine besides Naqel's own | MonoTorrent, for BitTorrent |
| Plugin distribution | A catalog that installs plugins from sources such as NuGet feeds |
| Plugin isolation | Each plugin in its own `AssemblyLoadContext` |
| Plugin lifetime | Plugins load and unload while Naqel runs, and can be turned off; those that come with Naqel are installed on its first start |
| Transfers | One model for downloads, uploads and copies; resolvers the caller chooses, no URL registry |
| Storage | SQLite through EF Core, with secrets encrypted |
| API and events | A versioned REST API with problem details; events over a SignalR stream |
| Server access | An optional password, and API keys for apps such as the desktop app |
| Server distribution | A Docker image for linux/amd64 and linux/arm64 |
| Web UI look | Designs to choose from, each in light and dark, built from tokens on shared components |
| Languages | English, Arabic and German, from ICU messages and one glossary; plugins bring their own catalogs |
| Scheduling | Not a feature |
| Features that come later | Built on hooks: job events, completion steps, job data and operations for plugins |
