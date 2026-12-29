# Naqel software requirements specification

- **Version:** 1.0, 2026-12-01
- **Status:** living document: requirements are added and their status updated in the pull request that changes them

## 1. Introduction

### 1.1 Purpose

This document states what Naqel must do and how well, so that the design ([architecture](../architecture/app.md), [libraries](../architecture/libraries.md)) and the tests can be traced to a requirement. It's for the maintainer, contributors, and Claude working on the code.

### 1.2 Scope

Naqel (ناقل, "carrier") is a download and upload manager, in two implementations that share all their logic:

- **Naqel Desktop**, complete on its own on Windows and Linux, which can also manage a Naqel Server;
- **Naqel Server**, the same app as a self-hosted service with a REST API and a web UI, usually in Docker;

and the .NET libraries they're built on, `Naqel.Core` and `Naqel.Http`, which anyone can use on their own. Later, an Android app manages a server.

Out of scope: see section 7.

### 1.3 Definitions

| Term | Meaning |
|---|---|
| Source, target | Where a transfer reads from and writes to, such as an HTTP URL and a file |
| Transfer | Bytes moving from a source to a target, with parts, retries, limits and checkpoints |
| Job | What the user adds and the app manages: one or more transfers, or an external engine's work, with a state, limits and labels |
| Engine | What runs jobs: Naqel's own engine over the libraries, or another one such as BitTorrent |
| Resolver | Turns a reference (a link) into sources, further references or choices, or a destination into a target |
| Storage location | A place set up once to save to and read from, such as a folder, called what the user likes and referred to as `location://name/`, a short name made from that |
| Plugin | A package that adds protocols, sites, storage kinds, engines, hooks or account providers |
| Prompt | What a plugin shows to get something from the user, such as a password, while its job waits for the response |
| Contracts | `INaqel`: every operation and event the UIs use, in-process or over the API |

### 1.4 Conventions

Each requirement has an ID (`FR-` functional, `NFR-` non-functional, then the area), a priority, a status and how it's verified.

- **Priority:** **Must** (the product isn't usable without it), **Should** (expected; left out only for a reason), **Could** (wanted if it fits).
- **Status:** **Done** (built and tested), **Partial** (some of it built), **Planned (phase N)** (the phase of the [architecture plan](../architecture/app.md#8-phases) it comes in), **From the first release** (applies once the user names the first public release; until then, nothing is kept for older versions).
- **Verified by:** the test classes or scripts that check it; `—` where it's not built yet, and *by hand* where it can't be tested automatically.

Requirement keywords: *must* for Must, *should* for Should, *could* for Could.

### 1.5 References

- [The app's architecture](../architecture/app.md) and [the libraries' design](../architecture/libraries.md)
- [Contributing](../../CONTRIBUTING.md), [development](../guides/development.md), [testing](../guides/testing.md), [deployment](../guides/deployment.md)

## 2. Overall description

### 2.1 Product perspective

```
 Naqel Desktop (Avalonia)        Naqel Server (REST API, SignalR, Vue web UI)      Android app (later)
        │ in-process                     │ in-process                                     │ over the API
        └────────────── Naqel.Contracts ─┴─────────────────────── Naqel.Client ──────────┘
                              │
            Naqel.Application · Naqel.Manager · Naqel.Data · plugins and engines
                              │
                     Naqel.Core · Naqel.Http (libraries, on NuGet)
```

### 2.2 Users

| User | Needs |
|---|---|
| **The user** | One person, with one setup, on a desktop or managing a server: adds links, follows and controls downloads, sets up where files go, plugins, accounts and settings. There are no other users or roles. |
| **Integrator** | Scripts and apps using the server's REST API, with an API key. |
| **Plugin author** | Writes plugins against `Naqel.Abstractions`, packs them for the catalog. |
| **Library user** | A .NET developer using `Naqel.Core` and `Naqel.Http` without the app. |

### 2.3 Operating environment

- Desktop: Windows 10 1809 and later, and Linux desktops, on x64.
- Server: Linux in Docker on amd64 and arm64; Windows and Linux as a program with .NET 10.
- Web UI: current browsers; tested in Chromium.
- Libraries: .NET Framework 4.6.2 and later, .NET Core 3.x, .NET 5 and later, Mono and Unity, through netstandard2.0, netstandard2.1 and net8.0.

### 2.4 Constraints

- No support for Apple's platforms.
- Open source under the MIT license; dependencies must be compatible with it.
- .NET 10 for the app, Node.js 24 to build the web UI.
- The libraries keep the same API on every target framework, and depend on nothing beyond what netstandard lacks.

### 2.5 Assumptions

- The server is reached over a trusted network, or through a reverse proxy that gives it HTTPS.
- Sites and services are reached in ways their terms allow; Naqel doesn't break DRM.

## 3. Functional requirements

### 3.1 Libraries (`Naqel.Core`, `Naqel.Http`, `Naqel.WebDav`, `Naqel.Sftp`, `Naqel.Smb`)

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-LIB-01 | A transfer must move bytes from any source to any target through one engine, so downloads, uploads and copies between servers are the same operation. | Must | Done | `Naqel.Core.Tests` (Transfers) |
| FR-LIB-02 | The engine must transfer in parallel parts, retry with backoff continuing a part where it stopped, time out responses and stalled reads, limit speed per transfer or shared, and report progress with every part. | Must | Done | `Naqel.Core.Tests` (Transfers, PropertyTests) |
| FR-LIB-03 | A transfer must be able to continue after a restart from a checkpoint, only for the same content (identity, version, length). | Must | Done | `Naqel.Core.Tests` (Transfers, PropertyTests) |
| FR-LIB-04 | A transfer should verify a checksum, and content that fails it must never appear under its real name. | Should | Done | `Naqel.Core.Tests` (Transfers) |
| FR-LIB-05 | References must be resolved into sources and targets by resolvers the caller chooses, with no global registry. | Must | Done | `Naqel.Core.Tests` (Transfers, Storage) |
| FR-LIB-06 | Files, streams and HTTP(S) must be sources and targets; HTTP must use ranges, `If-Range`, the name from `Content-Disposition` and digests, and refuse compressed content. | Must | Done | `Naqel.Core.Tests` (Files, Streams, Http); soak test |
| FR-LIB-07 | Uploads through sessions, such as Drive's or tus, should continue from what the server acknowledged (`ChunkedUploadTarget`). | Should | Done | `Naqel.Core.Tests` (Http) |
| FR-LIB-08 | Drive-like storages should be one contract (`IStorage`) with ids and paths, and generic resolvers. | Should | Done | `Naqel.Core.Tests` (Storage) |
| FR-LIB-09 | The speed limit and the number of connections should change while a transfer runs. | Should | Done | `Naqel.Core.Tests` (Transfers) |
| FR-LIB-10 | Content kinds and choices (formats with quality, language) should be a resolver output, with a chooser applying the user's rules or asking. | Should | Planned (phase 14, with the first site plugin that needs them; Video chooses its formats itself, FR-ENG-10) | — |
| FR-LIB-11 | Packages for FTP, SFTP, WebDAV, SMB, S3, Azure Blob and tus could follow, each on the public contracts only. | Could | WebDAV (14a), SFTP and SMB done; the others planned (phase 14) | `WebDavStorageTests`, `WebDavPluginTests`, `SftpStorageTests`, `SftpPluginTests`, `SmbStorageTests`, `SmbPluginTests` |

### 3.2 Jobs and the queue

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-JOB-01 | The user must be able to add a job from a link, to a destination or the default one, with labels and limits. | Must | Done | `NaqelContractTests` (in-process and over the API) |
| FR-JOB-02 | Jobs must wait in a queue and start as many at once as the settings allow. | Must | Done | `JobManagerTests` |
| FR-JOB-03 | The user must be able to pause, resume, retry a failed job, and remove a job, optionally with its data: the files it saved, and the folders made for them that are empty then. What's left of an unfinished file that nothing else can go on with must go either way. | Must | Done | `JobManagerTests`, `NaqelEngineTests`, `JobFilesTests`, `NaqelContractTests`, `BitTorrentPluginTests` |
| FR-JOB-04 | A job must show its state, progress, speed, time left, files, and each file's parts. | Must | Done | `NaqelEngineTests`; e2e `actions.spec.ts`, `gallery.spec.ts` |
| FR-JOB-05 | The user should be able to change a job's speed limit and connections while it runs. | Should | Done | `NaqelEngineTests`, `NaqelContractTests` |
| FR-JOB-06 | A link no engine or resolver handles must be refused when it's added, saying why. | Must | Done | `NaqelContractTests` |
| FR-JOB-07 | The manager must offer a link to the engines first, then resolve it with the plugins' resolvers in order: site, format, protocol. | Must | Done | `JobManagerTests`, `PluginHostTests`, `PluginContractTests` |
| FR-JOB-08 | Jobs, their labels, data and engines' state must survive a restart, and unfinished jobs continue. | Must | Done | `NaqelContractTests`, `DatabaseTests`, `NaqelEngineTests` |
| FR-JOB-09 | Plugins should be able to follow every job's events, add completion steps and keep data on jobs. | Should | Done | `JobManagerTests` |
| FR-JOB-10 | A job must say what it does with a file that's there already: keep both, the new one under another name such as `a (1).txt`, replace it, or fail, as chosen when it's added or else as the setting says (keep both unless the user says otherwise), kept with the job through a restart and passed on to a job its file continues as; removed with its data, it deletes the file it wrote, also under another name. | Must | Done | `NaqelEngineTests`, `NaqelContractTests`, `JobManagerTests`, `FileStorageTests`, `WebDavStorageTests`, `SftpStorageTests`, `SmbStorageTests`; e2e `actions.spec.ts`, `settings.spec.ts` |
| FR-JOB-11 | A transfer the other side asks to come back later, by half a minute or more, such as a server's `Retry-After` or a file host's limit, should wait in the queue without holding a place, saying until when and why, and then be tried again by itself, or at once when the user says so; it should fail once it has only waited for a week. | Should | Done | `JobManagerTests`, `HttpSourceTests`, `NaqelContractTests`; e2e `gallery.spec.ts` |
| FR-JOB-12 | The user should be able to limit how many transfers run at once from one site, and a site's plugin to say that its links come from another host, such as a service that fetches them, or how many may run at once from there; transfers from other sites go on meanwhile, passing those that wait. | Should | Done | `JobManagerTests`, `NaqelContractTests`; e2e `settings.spec.ts` |
| FR-JOB-13 | In a transfer of several files, one that's gone at its source should not keep the others from being saved; the transfer should fail once they are, saying which one is missing, and trying it again should ask only for that. | Should | Done | `NaqelEngineTests` |
| FR-JOB-14 | Jobs added together, such as for every link pasted, must be added in one step, saying for each that couldn't be why, without keeping the others from it; cancelling before that step, as by closing *New transfer*, must add none. | Must | Done | `JobManagerTests`, `NaqelContractTests` (in-process and over the API), `DatabaseTests`, `ServerTests`; e2e `actions.spec.ts` |
| FR-JOB-15 | Several jobs must be paused, continued, tried again or removed in one step, saying for each that couldn't be why, without keeping the others from it; none of those paused together may start in the place of another. | Must | Done | `JobManagerTests`, `NaqelContractTests` (in-process and over the API), `DatabaseTests`; e2e `long-lists.spec.ts` |
| FR-JOB-16 | The user should be able to transfer files and folders of the device they use, dropped on the web UI or chosen there, to any location or upload link, as transfers like any other, of any size; one should wait while the device is gone, without holding a place, and continue once it's back, also after a restart. | Should | Done | `NaqelContractTests`, `device-files.spec.ts`, `FollowTests` |
| FR-JOB-17 | A transfer that needs more room on a disk of Naqel's computer than there is should wait in the queue without holding a place, saying how much is missing, and go on by itself once there is; one that could never fit should say so before it's added. | Should | Done: before it's added where its size is known | `WorkFolderTests`, `DiskRoomTests`, `actions.spec.ts` |

### 3.3 Storage locations

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-LOC-01 | The user must be able to add and remove storage locations of the kinds plugins offer, a folder built in, called anything no other is, with their settings checked when added; the short name in their links is made from what they're called, unless the user types one as it's added. | Must | Done | `NaqelContractTests`, `StorageLocationsTests`; `locations.test.ts`; e2e `locations.spec.ts` |
| FR-LOC-07 | The user should be able to change what a location is called and its settings, its short name and its kind kept, a secret not typed again kept, checked as when it's added; jobs that use it save where it now says when they next need it. | Should | Done | `NaqelContractTests`, `StorageLocationsTests`; e2e `locations.spec.ts` |
| FR-LOC-08 | The user should be able to test a location, kept or as typed before it's kept, from its row and its dialog: its folder listed, and a file written there and deleted again where its storage can delete, saying which step failed and why. | Should | Done | `NaqelContractTests`; e2e `locations.spec.ts` |
| FR-LOC-09 | The system should show how much room each location has, among the locations and in the side bar, as its storage says it: the disk's free space and size for a folder, a WebDAV server's quota, an SFTP or SMB server's disk; nothing where the storage can't say. It should also show, in the same words for every kind, each location's path and what holds it, a disk, a network share or a server, with its file system or protocol, such as `10.0.0.2:/films (nfs4)` or `nas.example:22 (SFTP)`, so a share that isn't mounted shows. As it may be another computer, a storage is asked at most every five minutes, but at once after its trash was emptied, its settings changed or it was tested, and has ten seconds to answer; what it said before isn't shown once it doesn't. | Should | Done | `FileStorageTests`, `FileSystemsTests`, `WebDavStorageTests`, `SftpStorageTests`, `SmbStorageTests`, `LocationDetailsCacheTests`, `NaqelContractTests`; `locations.test.ts` (the store's); e2e `locations.spec.ts` |
| FR-LOC-15 | While the network share or the disk a folder location was on isn't there, or doesn't answer, nothing must be saved to or read from what's below it: transfers that use the location must wait in the queue without holding a place, saying what's missing, for as long as it takes, and go on by themselves once it's back; what's done with its files must be refused. The location should say what's missing, and the user be able to go on without it. What a location is on is learnt as it's used. | Must | Done | `FolderMountsTests`, `JobManagerTests`, `NaqelContractTests`; e2e `locations.spec.ts`, `gallery.spec.ts` |
| FR-LOC-10 | The user should be able to keep a folder on an SSH server as a location (SFTP), signing in with a password or a private key, the server's host key learned when the location is kept, unless a fingerprint is given, and any other key refused from then on. | Should | Done | `SftpStorageTests`, `SftpPluginTests`, `NaqelContractTests`; e2e `locations.spec.ts` against OpenSSH |
| FR-LOC-16 | The user should be able to keep a folder in a share on an SMB server, such as a NAS or a Windows computer, as a location without mounting it, signing in with a user name and a password, over SMB 2 or 3 and never SMB 1; a transfer must go on after the connection or the server was gone. | Should | Done | `SmbStorageTests`, `SmbPluginTests`; e2e `locations.spec.ts` against Samba |
| FR-LOC-13 | The user should be able to tidy up a location: make folders, and rename and move files and folders in it, where its storage can. Completed transfers must still find their files, to delete them with the transfer or to seed them, also after a restart; what a transfer not yet completed saves or reads must be refused, saying which. | Should | Done | `NaqelContractTests`, `ItemMoveTests`, `JobFilesTests`, `BitTorrentPluginTests`, `YtDlpEngineTests`, the storages' tests; e2e `files.spec.ts` |
| FR-LOC-14 | Deleting a file or folder in a location must move it to a trash in the location, from which it can be restored to where it was, never over something else, until the user deletes it for good; the trash must not show or be copied with the location. | Must | Done | `NaqelContractTests`; e2e `files.spec.ts` |
| FR-LOC-02 | Jobs must read from and save to locations as `location://name/path`. | Must | Done | `StorageLocationsTests`, `NaqelContractTests` |
| FR-LOC-03 | A location whose plugin is gone must stay listed as unavailable, and work again once the plugin is back, with its secrets. | Must | Done | `NaqelContractTests` |
| FR-LOC-04 | The desktop app must allow any local file; the server must reach files only through its locations. | Must | Done | `NaqelContractTests`, `ServerTests` |
| FR-LOC-05 | On its first start, Naqel should make a location `downloads` and save there by default: the system's Downloads folder on the desktop, the folder its configuration names on the server (`/downloads` in the image). Removed, it stays removed. | Should | Done | `NaqelContractTests`, `IntegrationTests` (Downloads folder); smoke test |
| FR-LOC-06 | The user should be able to look into a location's folders, to pick files and folders to upload or copy. | Should | Done | `NaqelContractTests`; e2e `actions.spec.ts` |
| FR-LOC-12 | The user should be able to make rules for where transfers added without a destination go, by their site, their files' type and their labels, into a folder that can have the site, the type, the label, the date and what's known of the content, such as a video's channel, in its name; the first that fits is used, decided before anything is saved, on every kind of storage, and kept for the transfer when the rules change. | Should | Done | `NaqelContractTests`, `JobManagerTests`, `PathPatternTests`, `YtDlpEngineTests`, `BitTorrentPluginTests`, `rules.test.ts`; e2e `rules.spec.ts` |
| FR-LOC-11 | The user should be able to save a transfer, and by default every transfer, into a folder of a location: typed, found by opening folders, one used before, or a new one, on every kind of storage. | Should | Done | `destinations.test.ts`; e2e `actions.spec.ts`, `settings.spec.ts` |
| FR-LOC-17 | Every engine must be able to save into every location that can be written to: directly where its storage can do what the engine needs, or else by another route Naqel picks, with progress, and continued where the storage can. | Must | Done | `JobManagerTests`, `JobFilesTests`, `YtDlpEngineTests`, `TorrentStorageTests`, `TorrentInOrderTests` |
| FR-LOC-18 | Naqel must not need the space of what it transfers on its own disk: a transfer, a torrent and a file of the user's device included, may keep no more there than a fixed buffer, but for a video, which needs a real folder, and for what the user allows (FR-LOC-21): within a limit the user sets, a playlist's next only once there's room for it. | Must | Done | `TorrentStorageTests`, `TorrentInOrderTests`, `PieceBufferTests`, `WorkFolderTests`, `YtDlpEngineTests` |
| FR-LOC-19 | A copy within a storage, or between two on one server, should be made by the server where it can, without its content passing through Naqel, and through Naqel where it can't; empty folders should be copied too. | Should | Done | `ServerCopyTests`, `StorageTests`, `StorageResolverTests`, `NaqelEngineTests`; `build/test-storage-servers.sh` |
| FR-LOC-20 | The user should be able to move files and folders from any location to any other, as a transfer. An original must be deleted only once its copy is there and checked, so that stopping at any moment leaves each file whole in at least one place, and removing a move from the list must never delete files. | Should | Done | `JobMoveTests`, `StorageTests`, `ItemMoveTests`, `BitTorrentPluginTests`, `NaqelContractTests`; e2e `files.spec.ts`, `actions.spec.ts` |
| FR-LOC-21 | The user must be able to name the work folder, such as another disk or a mounted share, in the UI at any time and in the server's configuration before its first start, with its limit and whether it's used only when needed or whenever there's room; without one, Naqel must use a folder in its data. It must be tested before it's kept, transfers under way must finish where they began, and nothing must be written below a share that isn't mounted. | Must | Done | `WorkFolderTests`, `CollectedFilesTests`, `TorrentInOrderTests`, `NaqelContractTests`, `ConfigurationTests`, `settings.spec.ts` |
| FR-LOC-22 | The user should be able to save files and folders of any location on the device they use, one or several at once, a folder or several as a ZIP file with everything in it, as a download of their browser that Naqel keeps no copy of. One that was paused or broke off should continue where it stopped, and never with other content where something changed meanwhile. | Should | Done | `NaqelContractTests` (in-process and over the API), `LocationContentsTests`, `ServerTests`; `useSaveToDevice.test.ts`, `locations.test.ts`; e2e `files.spec.ts` |

### 3.4 Plugins

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-PLG-01 | The user must be able to search NuGet sources for plugins, see which are built for this Naqel, and install, update and remove them. | Must | Done | `PluginCatalogTests`, `NaqelContractTests` |
| FR-PLG-02 | Installing, updating and removing a plugin must take effect at once, without a restart, leaving a plugin whole; only a plugin whose files stay in use, such as a native library, waits for the next start. | Must | Done | `PluginRuntimeTests`, `PluginCatalogTests`, `NaqelContractTests`; e2e `plugins.spec.ts`; smoke test |
| FR-PLG-03 | A plugin built for plugin contracts of another major version, or a newer one, must be refused before its code runs, and one built for an older one of the same major version must load; one that fails to load must be listed with the reason, and the others load. | Must | Done | `PluginHostTests` |
| FR-PLG-04 | Plugins must be able to add resolvers (site, format, protocol), storage kinds, engines, observers, completion steps, account providers and settings. | Must | Done | `PluginHostTests` |
| FR-PLG-05 | Each plugin must load in its own load context, sharing only Naqel's contracts. | Must | Done | `PluginHostTests` |
| FR-PLG-06 | A plugin's settings must be described as data, shown and edited by every UI, checked, and kept encrypted when secret. | Must | Done | `NaqelContractTests`; `settings.test.ts`; e2e `plugins.spec.ts`, `locations.spec.ts` |
| FR-PLG-07 | Installing must refuse files that would land outside the plugin's folder. | Must | Done | `PluginCatalogTests` |
| FR-PLG-08 | HTTP(S) must be available as a plugin (`Naqel.Plugin.Http`). | Must | Done | `HttpPluginTests`, smoke test |
| FR-PLG-09 | The plugins that come with Naqel, such as HTTP, must be installed on its first start without the network or a restart, and then be updated and removed like any other: one the user removed isn't installed again, and a newer one that comes with a newer Naqel updates it, as does one replacing an installed version built for other contracts, and one built anew in the version installed, with other files. | Must | Done | `PluginCatalogTests`, `NaqelContractTests`; smoke test; e2e `plugins.spec.ts` |
| FR-PLG-10 | The user should be able to turn a plugin off and on again, at once, keeping its files, settings and accounts. | Should | Done | `PluginRuntimeTests`, `NaqelContractTests`; `plugins.test.ts`; e2e `plugins.spec.ts` |
| FR-PLG-11 | Removing, updating or turning off a plugin must be refused while a running job uses it, naming the jobs, until they stop running. | Must | Done | `PluginRuntimeTests`, `JobManagerTests`, `NaqelContractTests` |
| FR-PLG-12 | The user should see, on each installed plugin, a newer version built for this Naqel that the sources have, and update to it from there. | Should | Done | `NaqelContractTests` (updates); e2e `plugins.spec.ts` |
| FR-PLG-13 | The plugin sources should each have a name and be turned off without being removed; the folder of plugins that come with Naqel is listed first and can't be changed. | Should | Done | `NaqelContractTests`; `server-settings.test.ts`; e2e `settings.spec.ts` |
| FR-PLG-14 | Naqel should tell services the user sets up, such as ntfy, Gotify or a webhook, when a transfer completes or fails, each service a plugin of its own with as many of them as the user adds, such as ntfy topics or Gotify servers, each with its own settings and each kind of event switched on or off. | Should | Done (14b) | `NtfyPluginTests`, `GotifyPluginTests`, `WebhookPluginTests`; e2e `notification-plugins.spec.ts` |
| FR-PLG-15 | A plugin should learn Naqel's version and language, and when the language changes, and format messages of its own in that language from its catalogs, falling back to its English. | Should | Done (`Naqel.Abstractions` 2.0) | `AppEnvironmentTests`, `PluginHostTests`, `NaqelContractTests`, `NtfyPluginTests` |
| FR-PLG-16 | A plugin should be able to keep lists the user adds to, such as webhooks, each entry with a name and its own settings, shown only where they apply, checked by Naqel and the plugin, its secrets kept encrypted and never shown, and kept when it's changed without them. | Should | Done (`Naqel.Abstractions` 2.0) | `NaqelContractTests`, `ContractJsonTests`, `settings.test.ts`; e2e `notification-plugins.spec.ts` |
| FR-PLG-17 | The user should be able to add as many webhooks as they like, each with its own URL, authentication (none, a bearer token, basic, or a header of their choice) and events, and get documented JSON. | Should | Done (14b) | `WebhookPluginTests`; e2e `notification-plugins.spec.ts` |
| FR-PLG-18 | A plugin should be able to put its settings in groups, each a section of its page, and check them together, so a change is saved only whole and once Naqel and the plugin agree, saying in Naqel's language why not. | Should | Done (`Naqel.Abstractions` 2.0) | `PluginHostTests`, `NaqelContractTests`, `ContractJsonTests`, `BitTorrentPluginTests`; `plugins.test.ts`, `settings.test.ts`; e2e `settings.spec.ts`, `plugins.spec.ts` |
| FR-PLG-19 | A plugin should be able to offer actions with its settings or its entries, such as sending a test notification from ntfy, Gotify or a webhook, run with the values typed, saved or not, and saying what happened. | Should | Done (`Naqel.Abstractions` 2.0) | `PluginHostTests`, `NaqelContractTests`, `NtfyPluginTests`, `GotifyPluginTests`, `WebhookPluginTests`; `plugins.test.ts`; e2e `notification-plugins.spec.ts` |
| FR-PLG-20 | A plugin should be able to have pages of its own in the side bar, each with its title and an icon, showing a view of data blocks with buttons, on a table's rows too, also for several rows selected, each asking the plugin again with what's typed, and asking the user first where the plugin says so; links a page hands over should open *New transfer*, for the resolver the page says, never be added by the page itself, a page about a service's accounts should be there only while the user is signed in to it, and a live page should be asked for again every few seconds while it's shown and in sight. | Should | Done (`Naqel.Abstractions` 2.0) | `PluginHostTests`, `NaqelContractTests`; `pages.test.ts`, `usePluginPage.test.ts`, `views.test.ts`; e2e `real-debrid.spec.ts`, `navigation.spec.ts`, `pseudo.spec.ts` |
| FR-PLG-21 | A plugin should be able to add transfers of its own, such as links another program hands over, as the user's are, checked and with the settings' defaults, each saying in its details which plugin added it. | Should | Done (`Naqel.Abstractions` 2.0) | `NaqelContractTests`; e2e `engines.spec.ts` |
| FR-PLG-22 | A plugin should be able to say what it's mostly for, one of a fixed list of categories, and plugins, installed or in a source, should be listed by category; one that names none, or one Naqel doesn't know, should be listed as uncategorized, and a wrong one should fail the plugin's build. | Should | Done (`Naqel.Abstractions` 2.0) | `PluginCategoryTests`, `PluginCatalogTests`, `NaqelContractTests`; `plugins.test.ts`; e2e `plugins.spec.ts` |

### 3.5 Accounts and prompts

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-ACC-01 | The user must be able to sign in to services that account providers offer, list accounts and sign out. | Must | Done | `NaqelContractTests` |
| FR-ACC-02 | Account secrets must be kept encrypted and survive a restart. | Must | Done | `NaqelContractTests` |
| FR-INT-01 | A plugin must be able to prompt the user (for a secret, a choice, a confirmation, opening a page, a captcha) instead of failing; the job awaits the response and keeps its place meanwhile. | Must | Done | `PromptTests`, `NaqelContractTests` |
| FR-INT-02 | Every UI must list the open prompts and respond to them or decline; responding to one twice must fail as not found. | Must | Done | `NaqelContractTests`, `ServerTests`, e2e `actions.spec.ts`, `accounts.spec.ts` |
| FR-INT-03 | A prompt must be a view: what it's about, its blocks and fields, and its buttons as its responses, one of which may open a web page instead; a prompt without a button to respond with must be refused, and so must a response with a button the prompt doesn't have. | Must | Done | `PromptTests`, `NaqelContractTests`, `ContractJsonTests`, `YtDlpEngineTests`, e2e `actions.spec.ts`, `accounts.spec.ts` |

### 3.6 Settings and events

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-SET-01 | The user must be able to set the jobs at once, those at once from one site, connections per job, an overall speed limit, the default destination, what a job does with a file that's there and the catalog's sources, each checked. | Must | Done | `NaqelContractTests` |
| FR-EVT-01 | Every change must be reported as an event: jobs, progress a few times a second, prompts opened and closed, locations, accounts, plugins and settings. | Must | Done | `EventHubTests`, `NaqelContractTests` |
| FR-EVT-02 | A subscription must hear every change from the moment it's made, in-process and over the API. | Must | Done | `ClientTests`, `ClientContractTests` |
| FR-EVT-03 | A subscriber that falls behind must be told so (`FellBehind`), without holding up the others. | Must | Done | `EventHubTests` |
| FR-EVT-04 | A subscriber that stops must end its subscription, on the server too. | Must | Done | `ClientTests` |

### 3.7 Desktop app

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-DSK-01 | The desktop app must run Naqel in-process, complete without a server. | Must | Done | `DesktopServerTests`, `HostTests`; *by hand* |
| FR-DSK-02 | It must show the downloads with filters and counts, a job's details with files and parts, and its limits. | Must | Done | through the web UI (FR-DSK-11): e2e `transfers.spec.ts`, `actions.spec.ts` |
| FR-DSK-03 | It must manage locations, plugins, accounts and settings, and let the user respond to prompts. | Must | Done | through the web UI (FR-DSK-11): e2e `locations.spec.ts`, `plugins.spec.ts`, `accounts.spec.ts`, `settings.spec.ts`, `actions.spec.ts` |
| FR-DSK-04 | It must keep a tray icon: closing the window keeps the jobs going. | Must | Done | *by hand*; starting in the tray: `IntegrationTests` |
| FR-DSK-05 | It must notify through the system (toasts on Windows, `notify-send` on Linux) while the window isn't looked at, and in the page while it is, for this computer's downloads and the server shown, by its name. | Should | Done | `IntegrationTests`, `HostTests`, `FollowTests`; e2e `transfers.spec.ts`; `NAQEL_TOAST_SMOKE=1` |
| FR-DSK-06 | One app must run per data folder; a second start hands its links to the first. | Must | Done | `IntegrationTests` |
| FR-DSK-07 | It should start with the system, in the tray, when the user asks. | Should | Done | `IntegrationTests` |
| FR-DSK-08 | It should open `magnet:` links and `.torrent` files when the user asks. | Should | Done | `IntegrationTests` |
| FR-DSK-09 | It must manage a Naqel Server through `Naqel.Client`, one connection at a time with a switcher, checking versions. | Must | Done | `ConnectionTests`, `SwitcherTests`, `FollowTests`, `HostTests`; e2e `desktop.spec.ts`; *by hand* |
| FR-DSK-12 | It must keep a server's API key, never its password, in the desktop's keyring on Linux, or where there's none and on Windows in a file encrypted for the data folder. | Must | Done | `ConnectionTests` (the keyring in CI) |
| FR-DSK-10 | Its windows must draw their own title bar, keeping the system's dragging and snapping. | Should | Done | `WebWindowTests`; *by hand* (dragging, snapping) |
| FR-DSK-11 | It must show the web UI, the same as the server's, in its window, with its API private to that window, and pick local folders and take links handed over through a bridge to the host. | Must | Done | `DesktopServerTests`, `HostTests`, `WebWindowTests`; `host.test.ts`; e2e `desktop.spec.ts`; *by hand* (the web view on Windows and Linux) |
| FR-DSK-13 | It should save files and folders of a location, this computer's or a server's shown in its window, in a folder the user picks, as transfers of its own that continue after a break or a restart. A server's page must not learn where they go, nor be able to ask the app for anything else but to show those transfers. | Should | Done | `SaveToDeviceTests`, `WebWindowTests`, `ClientTests`; `useSaveToDevice.test.ts`, `host.test.ts`; *by hand* (the web view) |

### 3.8 Server

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-SRV-01 | The server must run Naqel in-process on its data folder and offer every contract operation over HTTP. | Must | Done | `ServerTests`, `ClientContractTests` |
| FR-SRV-02 | The API must be versioned under `/api/v1`, with `/api/info` outside the version saying the supported contract versions. | Must | Done | `ServerTests` |
| FR-SRV-03 | Errors must be problem details carrying the contract's error code, with a fitting HTTP status, in production too. | Must | Done | `ServerTests` |
| FR-SRV-04 | The API must be described by OpenAPI, served and written at build time, with an operation id per operation. | Must | Done | `ServerTests`; CI's check that it's current |
| FR-SRV-05 | Without a password the server must be open and say so; with one, every endpoint but those needed to sign in must need a sign-in or an API key. | Must | Done | `AccessTests` |
| FR-SRV-06 | The password must be settable, changeable (with the current one) and removable through the API, any but an empty one, with the web UI showing how strong it looks and enforcing nothing; the configuration may give the one the server starts with, taken again only when it changes. | Must | Done | `AccessTests` |
| FR-SRV-07 | Signing in with the password must give the browser a cookie; a new password must end earlier sign-ins. | Must | Done | `AccessTests`, e2e `sign-in.spec.ts` |
| FR-SRV-08 | The user must be able to make, list and remove API keys, shown only when made. | Must | Done | `AccessTests` |
| FR-SRV-09 | The events must accept an API key as `access_token` for browsers. | Should | Done | `AccessTests` |
| FR-SRV-10 | The server must be available as a Docker image for linux/amd64 and linux/arm64. | Must | Done | `smoke-test.sh`; CI |
| FR-SRV-12 | An app with an API key must get links that sign a browser in once, within a minute, so its key never reaches a page. | Must | Done | `AccessTests`, `DesktopServerTests` |
| FR-SRV-11 | Sign-ins through a browser for services (OAuth) should redirect back to the web UI. | Should | Planned (phase 14): designed with the first plugin that signs in this way | — |
| FR-SRV-13 | A client must be able to read and write the files of a location over the API: read any part of a file, or of a folder or several files and folders as a ZIP file, and write a file in parts of any size, which continue after what arrived when a connection broke. A file must get its name only once all of it is there, and an upload nobody continues must be deleted. | Must | Done | `NaqelContractTests` (in-process and over the API), `LocationContentsTests`, `ServerTests` |

### 3.9 Client

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-CLI-01 | `Naqel.Client` must implement the contracts over a server's API, failing with the server's error codes, and with `Failed` when the server can't be reached or isn't Naqel. | Must | Done | `ClientContractTests`, `ClientTests` |
| FR-CLI-02 | It must send an API key with every request and the events. | Must | Done | `ProtectedClientContractTests`, `AccessTests` |

### 3.10 Web UI

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-WEB-01 | The server must serve the web UI at its address. | Must | Done | `ServerTests`, e2e |
| FR-WEB-02 | It must ask for the password when there's one and return the user where they were going; without one it must warn that the server is open. | Must | Done | e2e `sign-in.spec.ts`, `transfers.spec.ts` |
| FR-WEB-03 | It must show the transfers live, in groups by what they need, *Needs attention*, *In progress*, *Queue* and *Completed*, each with how many it has and what can be done with all of it, every state's progress and details, and how fast they go together, now and over the last five minutes, reconnecting on its own. | Must | Done | `groups.test.ts`, `parts.test.ts`, `speeds.test.ts`, `jobs.test.ts`; `SpeedHistoryTests`, `NaqelContractTests`; e2e `transfers.spec.ts`, `gallery.spec.ts` |
| FR-WEB-04 | It must add links and pause, resume, retry and remove transfers, one at a time or several together, and show a transfer's files, parts, limits and labels beside the list, and change its limits and labels. | Must | Done | e2e `actions.spec.ts`; `actions.test.ts` |
| FR-WEB-05 | It must show plugins' prompts, and let the user respond to them or decline. | Must | Done | e2e `actions.spec.ts` |
| FR-WEB-06 | It must manage locations, plugins, accounts and settings. | Must | Done | e2e `locations.spec.ts`, `plugins.spec.ts`, `accounts.spec.ts`, `settings.spec.ts`; `locations.test.ts`, `plugins.test.ts`, `settings.test.ts`, `server-settings.test.ts` |
| FR-WEB-07 | It must manage the server's password and API keys. | Must | Done | `AccessTests`; e2e `password.spec.ts` |
| FR-WEB-08 | It should work on a phone's screen, in light and dark, following the system until light or dark is chosen. | Should | Done | e2e `transfers.spec.ts` (phone, light or dark), `layout.spec.ts` (every page on a phone) |
| FR-WEB-09 | It should tell the user when a transfer completes or fails, with a way to see it; failures stay until dismissed. | Should | Done | e2e `transfers.spec.ts` |
| FR-WEB-10 | Its page title should show the section, and while transfers run, how many and how far. | Should | Done | e2e `transfers.spec.ts`, `gallery.spec.ts` |
| FR-WEB-11 | It should show downloads, uploads, copies and moves in one list, filtered on the page by name, type, location and label, and a group by itself, and start downloads of links, uploads of files and copies between locations, together, from one *New transfer*, which stays on the page as it was until they're added or it's closed. While there are no transfers, it should say what each type goes from and to. | Should | Done | `jobs.test.ts`, `files.test.ts`, `new-transfers.test.ts`, `NaqelContractTests`, `HostTests` (picking files); e2e `actions.spec.ts`, `transfers.spec.ts`, `gallery.spec.ts` |
| FR-WEB-12 | It should have its sections in a side bar, or a bar at the bottom of a phone's screen (the transfers, the plugins' pages, the locations, each below its section in the side bar, the settings, which hold the plugins, accounts and access, and About, on a phone in the settings' menu), at readable addresses, a plugin's by its name, such as `/settings/plugins/yt-dlp`,, and let what's missing, such as a location or a plugin, be made where it's needed, without going to its page first. | Should | Done | e2e `navigation.spec.ts`, `transfers.spec.ts` (on a phone), `plugins.spec.ts`, `desktop.spec.ts`; `plugins.test.ts`, `addresses.test.ts` |
| FR-WEB-13 | It should say what Naqel is: its version, whether it's the desktop app or a server, links to the project, and the open-source libraries it's built on with their licences. | Should | Done | e2e `navigation.spec.ts`, `desktop.spec.ts`; `about.test.ts` |
| FR-WEB-14 | It should show every engine's transfers in one list, with what's particular to a transfer in its row and details, and what's particular to an engine with its plugin. | Should | Done | e2e `engines.spec.ts`, `navigation.spec.ts`; `facts.test.ts` |
| FR-WEB-15 | It should be light, dark or as the system is, chosen once for every browser and the desktop app's window, and shown on the sign-in page too. | Should | Done | `AccessTests` (before signing in); e2e `settings.spec.ts` (the appearance), `sign-in.spec.ts` (before signing in), `gallery.spec.ts`, `transfers.spec.ts`; `appearance.test.ts`, `tokens.test.ts`; `NaqelContractTests`, `WebWindowTests` (the desktop's window) |
| FR-WEB-16 | It should give each loaded plugin with settings or lists of its own a page in the settings, reached from its row among the plugins. | Should | Done | e2e `settings.spec.ts`, `plugins.spec.ts`, `notification-plugins.spec.ts`; `plugins.test.ts`; `NaqelContractTests` |
| FR-WEB-17 | Transfers that failed at the same site for the same reason should be one row, saying how many and why, tried again together, and listing each once asked for. | Should | Done | `groups.test.ts`; e2e `gallery.spec.ts`, `actions.spec.ts` |
| FR-WEB-18 | It should stay usable with thousands of transfers: a group by itself is a table of all its transfers, several of which are selected, as a range or all at once, to pause, resume, retry or remove together. With 5,000 transfers the page should open in under two seconds and scroll without a visible delay. | Should | Done: 5,000 open in 0.9 s, and are paused in 2 s | `rows.test.ts`, `useSelection.test.ts`; e2e `long-lists.spec.ts` |
| FR-WEB-19 | *Copy link* should let the user copy any link a transfer uses, not only the one it was added with: the direct link of each file, those that led to it, such as a file host's, and a torrent file's magnet link. They're kept with the transfer, encrypted, until it's removed. | Should | Done | `RealDebridTorrentTests`, `RealDebridDownloadTests`, `RedirectTests`, `NaqelContractTests`; `links.test.ts`; e2e `layout.spec.ts` |
| FR-WEB-20 | The labels transfers and rules have already should be offered wherever labels are given, in *New transfer*, a transfer's details and a rule, found by typing a part of them. | Should | Done | e2e `actions.spec.ts` |

### 3.11 Engines, sites and later apps

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| FR-ENG-01 | BitTorrent must be available through an engine plugin on MonoTorrent that comes with Naqel, for `magnet:` links and `.torrent` files. | Must | Done | `BitTorrentPluginTests`; smoke test |
| FR-ENG-02 | A `.torrent` file downloaded over HTTP should be taken over by the BitTorrent engine, as a new job linked to the download, which stays with its file; a setting, on by default, turns this off. | Should | Done | `BitTorrentPluginTests`, `JobManagerTests`, `NaqelContractTests`; `server-settings.test.ts`; e2e `continued.spec.ts`, `settings.spec.ts` |
| FR-ENG-03 | A torrent must save into a location of any kind that can be written to, into a folder of the computer on the desktop, and to an upload link; one added to a location that can only be read must be refused at once, saying why. Its torrent file may be in any location. | Must | Done | `BitTorrentPluginTests`, `TorrentInOrderTests`, `JobManagerTests`, `NaqelContractTests` |
| FR-ENG-04 | A finished torrent should seed until it has uploaded as much as it downloaded, then complete; the ratio is a setting. | Should | Done | `BitTorrentPluginTests` |
| FR-ENG-05 | DHT, port forwarding (UPnP, NAT-PMP) and local peer discovery should be on, each a setting that can turn it off. | Should | Done | `BitTorrentPluginTests` |
| FR-ENG-06 | The engines must be listed through the API, each with its title, what it can do and the plugin it comes from, with an event when they change. | Must | Done | `NaqelContractTests` (in-process and through `Naqel.Client`), `ContractJsonTests`, `ServerTests` |
| FR-ENG-07 | Engines should say what matters about themselves and each job as facts the UIs show without code of their own, such as a torrent's peers and ratio, live. | Should | Done | `NaqelContractTests`, `ContractJsonTests`, `DatabaseTests`, `BitTorrentPluginTests` |
| FR-ENG-08 | Videos and their sound from YouTube, Vimeo and the other sites yt-dlp knows should be available through an engine plugin on yt-dlp that comes with Naqel, *yt-dlp*, which fetches yt-dlp and what it needs from their releases, each checked against its published checksum, and keeps yt-dlp up to date (a setting, on by default), with its version on its plugin's row and an action to update it. | Should | Done | `YtDlpToolsTests`, `YtDlpPluginTests`, `YtDlpOutputTests`, `YtDlpEngineTests`; smoke test |
| FR-ENG-09 | Links to every site yt-dlp knows should go to it by themselves, as the yt-dlp that's there says them, also before it's there, but for domains the user leaves out, cloud drives to begin with, and with others the user adds; *New transfer* should offer, for what looks like a web page no engine knows, to have yt-dlp look for videos on it, asking its site nothing before, and the engines as segments, *Automatic*, each link to the engine for it, or one chosen, such as yt-dlp for a page of another site, one that doesn't take a link refusing it, saying why. | Should | Done | `YtDlpEngineTests`, `YtDlpSitesTests`, `PythonPatternTests`, `YtDlpPluginTests`, `JobManagerTests`, `NaqelContractTests`; `inspections.test.ts`; e2e `engines.spec.ts` |
| FR-ENG-10 | A video's quality should be a setting, the best, up to a height, audio only, or asked each time with the video's own heights; a transfer should have its own, and whether it downloads a link's whole playlist, into a folder of its name, kept with it through a restart and shown in its details, as an engine's settings of a transfer's own. | Should | Done | `YtDlpEngineTests`, `YtDlpOutputTests`, `JobManagerTests`, `NaqelContractTests`, `DatabaseTests`, `ContractJsonTests`; e2e `engines.spec.ts` |
| FR-ENG-11 | A video must save into any location: into a folder location, or a folder of the computer on the desktop, directly, and into another kind, such as WebDAV, SFTP or SMB, or to an upload link, through a copy, doing with a file that's there what the transfer says (FR-JOB-10); a copy that failed or was interrupted must go on without downloading the video again; removed with its data, its files are deleted, a playlist's folder with them, after a restart too. | Must | Done | `YtDlpEngineTests`, `JobFilesTests`, `JobManagerTests` |
| FR-ENG-12 | An engine should be able to look at a link before its transfer is added, running its own logic, and show it as data each UI draws its own way: what's there, with a picture and facts, and blocks of texts, notices, facts, settings with only the choices the link has, and items to choose from as a list or a tree, looking again when what's chosen changes the link; a UI should leave out a kind of block it doesn't know. *New transfer* should have each link's engine look at it as soon as it's there, show in the link's row what the engine has to say about it, and say there why a link can't be read, which may be added all the same. | Should | Done | `NaqelContractTests`, `SettingValuesTests`, `inspections.test.ts`, `views.test.ts`; e2e `engines.spec.ts` |
| FR-ENG-13 | For a video, yt-dlp should show its title, thumbnail, length and channel, and offer the heights it has, each with its size and frame rate, its formats to pick by hand, the kind of file to save it or its sound as, the subtitles it has, to put into the file, and the whole playlist where the link names one. | Should | Done | `YtDlpEngineTests`, `DownloadChoicesTests`, `YtDlpOutputTests`; e2e `engines.spec.ts` |
| FR-ENG-14 | For a torrent of several files, *New transfer* should show its files as a tree of their folders, with their sizes, to choose those to download, a magnet link's once a peer has sent what it holds, or else say that all of it will be; the transfer should download, count and seed only those, after a restart too. | Should | Done | `BitTorrentPluginTests`, `views.test.ts`; e2e `engines.spec.ts` |
| FR-ENG-15 | For a link's whole playlist, *New transfer* should list its videos, with their lengths, to choose those to download, the first 100 of a longer one. | Should | Done | `YtDlpEngineTests`, `DownloadChoicesTests`; e2e `engines.spec.ts` |
| FR-ENG-16 | An engine should be able to show a running transfer as it is now, as data each UI draws its own way: blocks of texts, notices, facts and tables, in groups; a transfer's details should show its groups as tabs beside its own, and ask for them again every few seconds while they're open and in sight, and not otherwise. | Should | Done | `NaqelContractTests`, `useJobView.test.ts`, `views.test.ts`, `facts.test.ts`; e2e `engines.spec.ts` |
| FR-ENG-17 | A torrent's details should show its connected peers, with their clients, how much each has and its speeds; its trackers, with their state, the seeds and peers they count and why one fails; and the torrent's info hash, pieces and how much of it is here. | Should | Done | `BitTorrentPluginTests`; e2e `engines.spec.ts` |
| FR-ENG-20 | A playlist's videos should be saved as each is finished, and one that can't be had should not keep the others from it: the transfer should fail once they are saved, saying how many are missing and why, and go on, after a retry, a pause or a restart, with only what's missing. | Should | Done | `YtDlpEngineTests`, `YtDlpOutputTests` |
| FR-ENG-21 | yt-dlp should keep to a transfer's connections and speed limit, and to the overall limit, which the transfers it runs share, also as they change; a site that says it's asked too much should have the transfer wait and be tried again. | Should | Done | `YtDlpEngineTests` |
| FR-ENG-22 | The user should sign in to the sites yt-dlp knows, an account for each: with cookies exported or copied from a browser, with a user name and a password where yt-dlp can, or with a browser on the same computer; kept encrypted, handed to yt-dlp only in files that are gone with its run, renewed as the site renews them, and sent only to their own site. A link or a transfer that fails for want of an account should say so, with a sign-in beside it, about its site, after which it goes on. | Should | Done | `SiteSignInsTests`, `SiteCookieTests`, `YtDlpSitesTests`, `YtDlpOutputTests`, `NaqelContractTests`; `client.test.ts`, `jobs.test.ts`; e2e `site-sign-ins.spec.ts`; with a real account *by hand* ([manual testing](../guides/manual-testing.md)) |
| FR-ENG-23 | How a video is downloaded and saved should be chosen at once, by a preset, Naqel's own (music, a video every device plays, one to keep with all there is to it) or the user's: its quality, codec and HDR, the kind of file, its subtitles, a cover, details and chapters in it, sponsors and the like cut out or marked, and its name and folders; *New transfer* should start from it, what's changed there winning, one should be able to be for every transfer, and a transfer should go on with the one it started with. | Should | Done | `PresetTests`, `DownloadChoicesTests`, `YtDlpEngineTests`, `YtDlpPluginTests`; `inspections.test.ts`, `plugins.test.ts`; e2e `presets.spec.ts` |
| FR-ENG-24 | Only a part of a video, from a time to another, should be downloadable. | Should | Done | `DownloadChoicesTests`, `YtDlpEngineTests`; e2e `presets.spec.ts` |
| FR-ENG-25 | What can be said of how a video is downloaded and saved should be a default in the plugin's settings and changeable for each transfer, the common ones as fields, among them the language of the sound, a file for each chapter and files kept beside the video, the rarer ones behind *More options*; and any other option of yt-dlp's in one field, which leaves out, saying so, those that run programs, reach other files, sign in, weaken the connection or undo what Naqel does, and any it doesn't know, however they're written. | Should | Done | `ExtraOptionsTests`, `YtDlpEngineTests`, `YtDlpPluginTests`, `DownloadChoicesTests`; `inspections.test.ts`; e2e `presets.spec.ts` |
| FR-ENG-26 | YouTube's playlists and channels should have choices of their own: which parts of a channel, how many videos, since when, and leaving out Shorts, live streams and videos for members, with none of a long one downloaded whole unless asked for; a look should ask YouTube only for a quick list of the first videos, and a download pause between videos as yt-dlp advises, unless switched off. YouTube Music's links should start with the preset for music. | Should | Done | `PlaylistChoicesTests`, `YtDlpEngineTests` |
| FR-ENG-27 | A torrent of any size should save into SMB and SFTP locations directly, and into WebDAV ones and upload links from start to end, without its space on Naqel's computer, and go on after the server was gone. | Should | Done | `TorrentStorageTests`, `TorrentInOrderTests`, `TorrentServerTests`, `TorrentStoreTests`, `PieceBufferTests` |
| FR-ENG-28 | A torrent should seed from the location it's saved in, whatever its kind, where its storage can be read from anywhere in a file. | Should | Done | `TorrentStorageTests`, `TorrentInOrderTests`, `TorrentServerTests` |
| FR-ENG-19 | For a link of a site a plugin resolves, such as a file host's folder, *New transfer* should show what it holds before it's added, a file's name and size, or its files as a tree of their folders to choose from, without using up a download; the transfer should move only those chosen, however the site lists them next time. | Should | Done | `NaqelContractTests` |
| FR-SITE-01 | Links to the file hosts Real-Debrid supports, to their folders and to link containers should be downloadable through the user's Real-Debrid account, by a plugin that comes with Naqel, going on where they stopped, also after a restart, and leaving links to domains the user excludes alone. | Should | Done | `RealDebridDownloadTests`, `RealDebridPluginTests`; `smoke-test.sh`; with a real account *by hand* ([manual testing](../guides/manual-testing.md)) |
| FR-SITE-02 | The user should sign in to Real-Debrid with a code they allow on its page, never giving Naqel their password, and see whose the account is and until when it's premium. | Should | Done | `RealDebridAccountTests`; with a real account *by hand* |
| FR-SITE-03 | A limit of Real-Debrid's that's used up, or a file host that's down, should have a transfer wait and be tried again, and one on a server, whose address Real-Debrid refuses, should say what to change. | Should | Done | `RealDebridDownloadTests` |
| FR-SITE-04 | Magnet links and torrent files should be downloadable through Real-Debrid where the user chooses it, with the files to choose from: Real-Debrid downloads the torrent first, while the transfer waits in the queue saying how far it is, also through a restart, and Naqel then downloads the files from it. What Naqel adds to the account's list it should take out again once the transfer is completed or removed, or the link was only looked at. | Should | Done | `RealDebridTorrentTests`; with a real account *by hand* |
| FR-SITE-05 | The torrents and the downloads in the user's Real-Debrid account, whichever device added them, should be listed on a page of its own, in a list each that's there also when it's empty, each thing once, with its status there and whether a transfer through Real-Debrid has it, which they can be filtered by; the user should be able to add what has none, a torrent with the files selected there, to copy a torrent's magnet link and a download's direct link, and to delete anything there, several at once, after being asked. Nothing should be added or deleted by itself, and a transfer of what the user added there should leave it there. | Should | Done | `AccountPageTests`; e2e `real-debrid.spec.ts`; with a real account *by hand* |
| FR-RES-01 | The user must be able to choose which resolver gets a link, such as Real-Debrid or BitTorrent for a magnet link, for all links in *New transfer* or for one, from those that take it; one whose account is missing must say so and offer the sign-in. | Must | Done | `ResolverTests`, `NaqelContractTests`; e2e `engines.spec.ts` |
| FR-RES-02 | While none is chosen, a link must go to the first resolver that takes it, in an order the user can change. | Must | Done | `ResolverTests`, `NaqelContractTests`; `resolvers.test.ts`, e2e `resolvers.spec.ts` |
| FR-RES-03 | A transfer must say which resolver it has, and one that failed should be able to start over with another that takes its link, only when the user says so. | Must | Done | `ResolverTests`, `NaqelContractTests`; e2e `engines.spec.ts` |
| FR-RES-04 | A torrent file of the user's own device should be usable in *New transfer*, also on a server, and be kept no longer than its transfer. | Should | Done | `NaqelContractTests`; e2e `resolvers.spec.ts` |
| FR-GEN-01 | A link to several things, such as a playlist, a folder or a list of links, should become one transfer or one for each, as the user chooses, saved into the same folder either way. | Should | Done | `NaqelContractTests`, `YtDlpEngineTests`, `RealDebridDownloadTests`; `inspections.test.ts`, e2e `engines.spec.ts` |
| FR-MOB-01 | An Android app should manage and use a server through its API, as the desktop app does when connected. | Should | Planned (phase 15) | — |
| FR-EXT-01 | A browser extension should hand links to the desktop app or a server. | Should | Planned (phase 16, much later) | — |

## 4. External interfaces

| Interface | Description | Where |
|---|---|---|
| REST API | The contracts over HTTP, JSON as `NaqelJson` writes it | `/api/v1`, `/api/info`, described at `/api/openapi/v1.json`, checked in as `src/Server/Naqel.Web/openapi/naqel.json` |
| Events | The contracts' events as a SignalR stream | `/api/v1/events`, method `Subscribe` |
| Access | Signing in, the password and API keys | `/api/v1/auth` |
| Plugin contract | `INaqelPlugin`, `IPluginRegistry` and the contracts a plugin implements; contract version `PluginContract.Version`, which is `Naqel.Abstractions`' own, by semantic versioning | `src/Libraries/Naqel.Abstractions` (`Plugins/`) |
| Plugin packages | NuGet packages tagged `naqel-plugin`, `naqel-abstractions-<version>` and, with a category, `naqel-category-<category>`, a manifest at the root, assemblies in `plugin/` | [libraries](../architecture/app.md#65-plugins-in-naqelabstractions) |
| Libraries | `Naqel.Core` and `Naqel.Http` on NuGet, their public API listed in `PublicAPI.*.txt` | `src/Libraries` |
| Data folder | `naqel.db`, `plugins`, `plugin-data`, `keys`; on the server also `server-access.json`, `server-keys` | [deployment](../guides/deployment.md) |
| Operating system | Tray, notifications, autostart, link handlers, one instance per data folder | `src/Desktop/Naqel.Desktop/Integration` |

## 5. Non-functional requirements

### 5.1 Platforms

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-PLT-01 | The desktop app and the server must run on Windows and Linux. | Must | Done | CI on both |
| NFR-PLT-02 | The libraries must build for netstandard2.0, netstandard2.1 and net8.0 with the same API. | Must | Done | CI, incl. .NET Framework 4.8 on Windows |
| NFR-PLT-03 | The server's image must run on amd64 and arm64. | Must | Done | CI builds both on tags; amd64 smoke-tested |

### 5.2 Security

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-SEC-01 | Secrets (account tokens, secret settings, secret location settings) must never be kept or shown in plain text. | Must | Done | `NaqelContractTests` |
| NFR-SEC-02 | Keys for secrets must be encrypted for the user on Windows; elsewhere the data folder must be private to Naqel's user. | Must | Done | *by design*; [deployment](../guides/deployment.md) |
| NFR-SEC-03 | The server's password and API keys must be kept only as hashes (PBKDF2 for the password). | Must | Done | `AccessTests` |
| NFR-SEC-04 | Guessing the password must be slowed: ten tries a minute per client address. | Must | Done | `AccessTests` |
| NFR-SEC-05 | Plugins must be installed only by the user, from sources the user added; Naqel must never run a program without the user agreeing. | Must | Done | `PluginCatalogTests` |
| NFR-SEC-06 | The server's container must not run as root. | Must | Done | *by design* (`deploy/docker/Dockerfile`) |
| NFR-SEC-07 | Naqel must send nothing about the user anywhere: no telemetry, and the web UI asks nothing of any host but its server (fonts and icons are bundled). | Must | Done | e2e `privacy.spec.ts`; *by design* |
| NFR-SEC-08 | The web UI's sign-in cookie must be HTTP-only and same-site strict. | Must | Done | `AccessTests` |

### 5.3 Reliability

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-REL-01 | A failure must never corrupt data already transferred; a resumed transfer must never splice different content. | Must | Done | `Naqel.Core.Tests` (PropertyTests) |
| NFR-REL-02 | A crash or restart must lose at most progress since the last checkpoint. | Must | Done | `NaqelEngineTests`, `DatabaseTests` |
| NFR-REL-03 | A failing plugin, observer or subscriber must not fail jobs or the app. | Must | Done | `JobManagerTests`, `PluginHostTests`, `EventHubTests` |
| NFR-REL-04 | Long transfers must keep their guarantees over time, against real servers. | Should | Done | soak test |
| NFR-REL-05 | Transfers running at once must never write into each other's files, whatever their write modes, storages and routes: an unfinished file belongs to one transfer, and one file is written by one transfer at a time. | Must | Done | `WholeFileTests`, `WholeFilePropertyTests`, `NaqelEngineTests`, `JobFilesTests`, `TorrentStorageTests` |
| NFR-REL-06 | A file must have its final name only once it's whole and its storage has it for good, on every storage that can rename, so that nothing that breaks off, a power cut included, leaves a file that looks complete. | Must | Done | `WholeFileTests`, `WholeFilePropertyTests`, `DurableWritesTests`, `TorrentStorageTests`, `TorrentStoreTests` |
| NFR-REL-07 | Saved files must be read back from their storage and compared with what was transferred: always before a move deletes an original and for torrents on network storages, and for every transfer where the user turns it on. | Must | Done | `JobMoveTests`, `ReadBackTests`, `EnginePropertyTests`, `WholeFileTests`, `NaqelEngineTests`, `JobFilesTests`, `TorrentStorageTests`; e2e `settings.spec.ts` |

### 5.4 Performance

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-PRF-01 | Progress must reach the UIs a few times a second (every 500 ms by default), batched for all jobs that moved. | Must | Done | `NaqelContractTests` |
| NFR-PRF-02 | The web UI's libraries should stay under 200 KB as sent to the browser, compressed (about 165 KB with Nuxt UI, plus 34 KB of CSS), in a file browsers keep across versions. | Should | Done | `ServerTests`, `smoke-test.sh`; the size by the web UI's build |

### 5.5 Compatibility

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-CMP-01 | A client must be able to tell which contract versions a server supports before using it; from the first public release on, a breaking API change must be a new API version. | Must | Done: the versions are told; new versions for breaking changes from the first release | `ServerTests` |
| NFR-CMP-02 | The libraries' public API must change only deliberately: every change shows in `PublicAPI.Unshipped.txt`. | Must | Done | the build (RS0016, RS0017) |
| NFR-CMP-03 | From the first public release on, data folders must upgrade by themselves through migrations, tested by upgrading an earlier release's schema. | Must | From the first release: migrations run at every start; until then, a data folder from an earlier build may need to be made anew | `DatabaseTests` (a new database) |

### 5.6 Usability

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-USA-01 | The UI must follow the system's light or dark mode. | Should | Done | e2e `transfers.spec.ts`, `settings.spec.ts` (the appearance) |
| NFR-USA-02 | A button must be enabled only when it has something to do. | Should | Done | `actions.test.ts`; e2e `plugins.spec.ts`, `settings.spec.ts` |
| NFR-USA-03 | Errors must say why in words, not codes. | Must | Done | `NaqelContractTests`, `AccessTests` |
| NFR-USA-04 | Sizes and speeds must use decimal units (KB, MB, GB as 1000s) in the UI. | Must | Done | `format.test.ts` |
| NFR-USA-05 | The web UI must be usable with the keyboard and a screen reader: visible focus, labelled controls and fields, progress with its values, live announcements of completed and failed transfers, and no sideways scrolling at 375px. | Must | Done: every page is checked with axe (WCAG 2.2 A and AA) in light and dark, wide and on a phone, in CI, once in Arabic and German too, and was gone through with the keyboard alone (20i); a screen reader itself is still to be tried | e2e `accessibility.spec.ts`, and roles, labels and focus in `layout.spec.ts`, `accounts.spec.ts`; `tokens.test.ts` (contrast) |
| NFR-USA-06 | The web UI must follow the [UI design guide](../guides/ui-design.md): one accent, colour only for state, every value from a design token, and one design in light and dark. | Must | Done | `tokens.test.ts`, `roles.test.ts`, `stylelint.config.mjs` (`npm run check`); review, e2e screenshots |
| NFR-USA-07 | The UI should be in English, Arabic and German, the language chosen in Naqel's settings or the browser's, every message from a catalog with CLDR plurals and numbers, dates and sizes formatted for the language; plugins' words too, where they bring them. | Should | Done: English, Arabic and German in the web UI, the server's errors, the plugins' translations from their own catalogs, their own messages outside the UIs, such as notifications (FR-PLG-15), and the desktop app's own words, the language Naqel's setting or the browser's or system's (12b–12d); Arabic and German drafts until a native speaker reviews them | `catalog.test.ts`, `format.test.ts`, `language.test.ts`, `client.test.ts`, `bidi.test.ts`, `plugins.test.ts`, `facts.test.ts`; `LocalizerTests` (desktop), `ErrorMessagesTests`, `NaqelContractTests`, `PluginTranslationsTests`, `HttpPluginTests`, `BitTorrentPluginTests`; e2e `pseudo.spec.ts`, `settings.spec.ts`, `gallery.spec.ts`, `engines.spec.ts` |
| NFR-USA-08 | The UI must lay out right to left in a right-to-left language. | Should | Done: the layout by the start and end of a line (Stylelint keeps it so), side panels and directional icons by the language's direction, and data isolated in a line; Arabic right to left (12c) | `bidi.test.ts`; `stylelint.config.mjs` (`npm run check`); e2e `layout.spec.ts` (in Arabic), `gallery.spec.ts` (in Arabic) |
| NFR-USA-09 | The UI's words must follow the [glossary](../glossary.md): one word for each thing, the same in every place. | Should | Done: the glossary, whose words never in the UI a test keeps out of the catalog | `catalog.test.ts`; e2e `transfers.spec.ts`, `gallery.spec.ts`, `navigation.spec.ts` (the wording) |

### 5.7 Maintainability

| ID | Requirement | Priority | Status | Verified by |
|---|---|---|---|---|
| NFR-MNT-01 | Warnings must fail the build; every public member must be documented. | Must | Done | the build |
| NFR-MNT-02 | Behavior must be written once below the UIs; the UIs only present it. | Must | Done | review |
| NFR-MNT-03 | Every change must come with tests, each proven able to fail. | Must | Done | review ([contributing](../../CONTRIBUTING.md)) |
| NFR-MNT-04 | CI must build and test on Linux and Windows, and check the Docker image and the web UI. | Must | Done | `.github/workflows/ci.yml` |

## 6. Verification

Each requirement names how it's verified. The test projects and scripts are described in [testing](../guides/testing.md). A requirement whose status becomes Done must name at least one automated test, or say why it's checked *by hand*.

## 7. Out of scope

- Breaking DRM, or getting around a site's terms.
- Processing files after a download, such as unpacking or converting.
- Scheduling, such as time windows or limits by time of day.
- Following a channel, a feed or a folder, so that what's new in it becomes a transfer by itself.
- More than one user, user accounts or roles.
- Apple's platforms (macOS, iOS).
