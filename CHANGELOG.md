# Changelog

All notable changes to the Naqel packages. `Naqel.Core`, `Naqel.Http`, `Naqel.WebDav`, `Naqel.Sftp` and `Naqel.Smb` are released together and share one version; `Naqel.Abstractions` has its own, the plugin contracts' version.

## Naqel.Abstractions 2.0.0-preview - unreleased

### Naqel.Abstractions

- `IPluginContext.Environment`, an `IAppEnvironment`: Naqel's version, its language (`Language`, a tag, and `Culture`), and `LanguageChanged` when the user chooses another.
- `IPluginContext.Localizer`, an `IPluginLocalizer`: a plugin's own messages, `messages.<key>` in its `locales/<language>.json` catalogs, formatted as ICU MessageFormat in Naqel's language, or the English in its code. For what a plugin says outside the web UI, such as a notification.
- Kinds of entry: `IPluginRegistry.AddEntryKind(EntryKind)` registers a kind of which the user keeps a list, such as webhooks, each entry with a name and its own values for the kind's settings; both UIs list them with the plugin's settings, and the plugin reads them through `IPluginContext.Entries`, an `IPluginEntries` (`OfKind(kind)`, `PluginEntry`, and `Changed`). Secret settings are kept as the app keeps secrets.
- `SettingDefinition.ChoiceTitles`, names to show for a choice's values, translated as the setting's `choices.<value>`, and `VisibleWhen`, a `SettingCondition`: a setting of a kind of entry or storage that applies only while another has some values, such as a token while the authentication is `bearer`.
- Groups of settings: `IPluginRegistry.AddSettingGroup(SettingGroup)`, a key, a title and a description, and `SettingDefinition.Group`, so the UIs show a plugin's settings in a section for each group, such as BitTorrent's *Seeding* and *Network*. Translated as `settingGroups.<key>.title` and `.description`.
- `IPluginRegistry.AddSettings(settings, check)`: the plugin's check sees all its settings as they would be, saved or not, and refuses, saying why in Naqel's language, a change that doesn't fit together, such as a server's address and a port it can't use; Naqel saves the changes made together only once it agrees, all or none.
- Actions: `IPluginRegistry.AddAction(PluginAction, run)`, something the user has a plugin do from its settings, such as sending a test notification: a button with the plugin's settings, in a group's section, or with a kind of entry's, run with the values typed, saved or not, a kept secret counting where none is typed, and answering what happened in Naqel's language, or throwing why it failed. Translated as `actions.<key>.title` and `.description`, or `entryKinds.<kind>.actions.<key>.…`.
- `IStorageDetails`, a storage that can say where it really is and how much room it has (`GetDetailsAsync`, a `StorageDetails`: its folder's path, the disk, network share or server that holds it, where that's mounted, that one's file system or protocol, the bytes available and the total), each as far as it can say.
- `SettingDefinition.Advanced`: a transfer's own setting most leave as it is, such as a video's file name, which *New transfer* shows only once asked for more, and sends only where it was changed.
- `SettingDefinition.Multiline`, for text or a secret of several lines, such as a private key, which the UIs give a field of several lines.
- `JobRequest.WriteMode` and `JobInfo.WriteMode`: what a job's writes do with a file that's there already, keep both unless it says otherwise, so an engine that writes files itself can do as the job says.
- `IEngineHost.PlaceAsync`: an engine asks where a job's content goes once it knows what the job holds (`JobContent`: its `ContentFile`s, and values such as a video's `channel`) and before it saves any of it, as the user can have rules for that; an engine that doesn't ask saves where the job was added to go.
- `ITransferEngine.FilesOfAsync` and `FilesMovedAsync`: an engine says which files a job has in the location it saves to, and finds them where the user moved them (`ItemMove`), such as to delete them with the job. Without them, an engine's jobs lose track of files moved in Naqel's file manager.
- `IEngineHost.CheckStorageAsync`: an engine that saves files itself asks, before it does, whether what holds the destination's location is there, such as a network share that must be mounted; it fails where it isn't, and the job then waits for it.
- `IStorageFolders`: a storage that can make an empty folder (`CreateFolderAsync`) and delete one only when nothing is in it (`DeleteEmptyFolderAsync`); `DeleteEmptyFoldersAsync` does so for a folder and those it's in, such as after deleting the files they were made for.
- `PathPattern`: a path with names in braces for what's known of a thing, such as `films/{channel}`, each part made one name every system takes, whatever is put in (`Fill`, `FillSegment`, `NamesIn`, and `SafeName` for a single name).
- `StorageMetadata.Path`: the key under which a storage's write says the path it wrote, in its session's metadata, which differs from the one asked for when it kept both files or had to change a name; `IStorage.OpenWrite` asks for it.
- `IPluginRegistry.AddStorageKind` with `prepare`: a kind of storage makes a location's settings ready before it's added or changed, such as with an SFTP server's host key learned on first use, or refuses them, saying why.
- `EngineCapabilities.AcceptsAnyLink`: an engine that takes any link it's chosen for, such as a video engine for a page of a site it doesn't list, which the UIs offer as a choice when adding a link.
- Resolvers to choose: `IPluginRegistry.AddResolver(TransferResolver)`, a resolver with a name and a title that the user can choose for a transfer, for links (`Sources`), destinations (`Targets`) or both, such as a service that fetches files for its subscribers; Naqel's own engine moves what it finds. `HandlesAutomatically` says whether a link goes to it without being chosen, when it's its turn in the user's order. A job says which it has (`JobInfo.Resolver`, `JobRequest.Resolver`); an engine is one for the links it takes itself. Translated as `resolvers.<name>.title`.
- A transfer for each of what a link holds: `ViewItem.Link`, a link to an item alone, and `ViewItem.Folder`, where one transfer for all would put it; where every item of an `ItemsBlock` has a link, the user can have a transfer for each instead of one for all. `ItemsBlock.ListSettings` are the fields that are about the list, which those don't get, and `HasMore` says that there are more than those listed. A source resolver says the link of each source it finds with `ResolvedSource.Link`.
- `NewJob.Folder` and `NewJob.Title`: a job a plugin adds goes into a folder of its destination, also where the user's rules say where that is, and is called something until its files say, such as an episode's title (`JobInfo.Title`).
- `ILinkReader`, in the context a resolver resolves with: reads a small file another link leads to, such as a torrent file on the web or in a storage location, as Naqel's own engine would.
- `ITransferEngine.JobSettings`: settings a job chooses for itself when it's added, such as a video's quality, checked as plugin settings are and translated as `jobSettings.<key>.…`; a job's values are `JobRequest.Settings` and `JobInfo.Settings`, kept with it.
- `ITransferEngine.InspectAsync`: an engine looks at a link before a job is added for it, running whatever it needs, and answers a `PluginView`: a title, a picture and facts, and blocks that say what they are, never how they look, so every UI draws them its own way: `TextBlock`, `NoticeBlock` (of a `NoticeTone`), `FactsBlock`, `FieldsBlock` (the settings that fit the link, such as the qualities a video really has, each with the key of one of its `JobSettings`) and `ItemsBlock`, items to choose from as a list or a tree (`ViewItem`), such as a torrent's files or a playlist's videos, whose ids chosen are a job setting's value. `RefreshOn` names what changes what the link is, such as the whole playlist, so the engine looks again when one changes. A UI leaves out a kind of block it doesn't know. `null`, as unless an engine says otherwise, leaves the `JobSettings` as they are.
- `IEngineJob.GetViewAsync`: a running job shows itself as a `PluginView` too, with more than its snapshot says, such as a torrent's peers and trackers, which a UI asks for again every few seconds while it shows the job; an engine says its jobs have views with `EngineCapabilities.JobViews`. The views gain `TableBlock`, rows of the same facts with a cell for each column (`TableColumn`, `TableRow`, `TableCell`), such as a torrent's peers, translated as `tables.<key>.…`, and `GroupBlock`, blocks under a title of their own, which a UI may show as a tab, translated as `groups.<key>.title`. A job's view is to look at: a UI leaves out its fields and items. A default method, answering none.
- Breaking: `IAccountProvider.SignInAsync` gets the link the account is for (`reference`), such as a transfer's that failed for want of one, or `null`: a provider for many sites asks about its site then. A provider built against 1.0 adds the parameter.
- `IPluginContext.Jobs`, an `IJobs`: a plugin adds jobs of its own (`AddAsync(NewJob)`), such as a feed's new episodes, which run as the user's do and say which plugin added them.
- `ResolvedSource.NameIsPlaceholder`: the last part of its path only stands in for a name its source knows, as in a file host's listing without names; the app saves it under that.
- `JobHost`, where a job's content comes from and how many jobs may run at once from there: `ITransferEngine.HostOf`, and `ISiteHost`, which a source resolver implements too when its links' content comes from another host than theirs or from one that lets only so many jobs run at once.
- `JobError.RetryDelay` and `JobInfo.WaitsUntil`: a job whose failure says how long to wait, as a `TransferException.RetryDelay` does, such as until a file host's limit resets, waits that long in the queue without holding a place, and is then tried again.
- `FactKind.Percent`: a share of a whole, from 0 to 1, shown as a percentage.
- Pages: `IPluginRegistry.AddPage(PluginPage, show)` gives a plugin a page of its own in the UIs' side bar, such as a search, with a key, a title, an icon of those every UI has (`PageIcon`), a description and whether it's `Live`, asked for again every few seconds while it's shown. The plugin responds to a `PageRequest`, what's typed in the page and chosen of it, and the button pressed (`Action`) and, for a table's row, its id (`Row`), with a `PageResponse`: the view as it is then, or `null` to keep what's shown, links for the user to add, which a UI opens in its New rather than adding them, and what happened, in Naqel's language. Views gain `ActionsBlock`, buttons (`ViewAction`, by its `ActionKind`: secondary, primary or danger, the first primary being what Enter in a field presses), a page's and a prompt's, and `TableBlock.Actions`, buttons on each row, a page's only, as a link's view and a job's have nothing to press. A table's row has a small picture at its start (`TableRow.Image`, `ImageType`), such as a found video's. A page's words are its own: `pages.<key>.title` and `.description`, its fields `pages.<key>.fields.<field>.…` and its buttons `pages.<key>.actions.<action>.title`.
- `SettingDefinition.ChoiceFacts`, facts about a choice's values, such as a quality's size, shown after its name; `SettingDefinition.Multiple`, a choice that can have several of its values, separated by commas; and a job setting that's a choice without `Choices` takes any value, as its choices depend on the link.
- `FactKind.Duration`: how long something is, in seconds.
- `IEngineHost.TryLocate`: the storage and path a destination in any location names, so an engine that downloads into a folder of its own can save the result into a location of any kind.
- `ViewAction.Url`: a button that opens a web page (http or https) in the browser instead, such as a service's sign-in page, on a page and in a prompt.
- Plugin categories: a plugin's project says what it's mostly for with `NaqelPluginCategory`, one of `PluginCategories` (`protocol`, `media`, `file-host`, `storage`, `search`, `automation`, `processing`, `notification`, `integration`), which the UIs list plugins by. The build targets write it into the manifest (`PluginManifest.Category`) and the package's tags (`naqel-category-<category>`), and fail for any other; without one, a plugin is listed as uncategorized.
- Breaking: *prompt* and *response* replace *question*, *answer* and *interaction*. `IInteraction.AskAsync` is `IUserPrompt.PromptAsync`, `InteractionRequest` is `PromptRequest`, `InteractionAnswer` is `PromptResponse`, `IEngineHost.InteractionFor` is `PromptFor`, `JobContext.Interaction` is `Prompt`, and `JobState.NeedsAttention` is `AwaitingResponse`. A plugin's catalog has its prompts under the keys it names them by, `prompts.<key>` in Naqel's own plugins.
- Breaking: a prompt is a view. `PromptRequest(Key, Title, View)` prompts with a `PluginView`, what it's about (a title, a picture and facts, such as a video's) and its blocks, such as a text, a captcha's picture and its fields, and its `ActionsBlock`s' buttons are what the user can respond with (`Responses`, at least one, outside any group, which `IUserPrompt.PromptAsync` checks), so one prompt can ask for several things at once, such as a user name and a password, and say what each choice means, such as a quality's size. Its key is required, and its words are its own: `<key>.title`, its fields `<key>.fields.<field>.…` and its buttons `<key>.actions.<action>.title`. `PromptResponse(Action)` is the button pressed, or `null` to decline, with what's typed and chosen in `Values`, by key, as a page's request has them; Naqel refuses a button the prompt doesn't have. `InteractionKind`, and the request's `Message`, `Choices`, `Url`, `Image` and `ImageType`, are gone, as is the response's `Value`. A plugin built against 1.x doesn't load: rebuild it against 2.0.

## Naqel.Core, Naqel.Http, Naqel.WebDav, Naqel.Sftp and Naqel.Smb 0.1.5-preview - unreleased

### Naqel.Sftp

- A new package: `SftpStorage`, a folder on an SSH server, such as a NAS, a VPS or any Linux machine, as an `IStorage` on SSH.NET: listed depth first in name order, read in resumable, parallel ranges, written in parallel parts into a partial file that takes its name once whole (OpenSSH's `posix-rename`, or deleting the file first where a server lacks it), with the folders on the way made, and deleted and moved on the server (`IStorageDelete`, `IStorageMove`), and the room on the server's disk (`IStorageDetails`, OpenSSH's `statvfs`). `SftpOptions` names the server, the port, the user, a password and/or a private key (OpenSSH or PEM text, with its passphrase), the folder (absolute, or within the user's home folder) and the host key's SHA-256 fingerprint, checked on each connection; without one, the key the server shows is kept in `SftpStorage.HostKeyFingerprint`, for the caller to keep. One connection serves every request, opened again once it breaks and closed when idle. Errors are `TransferException`s of the matching kind: a refused sign-in is `Unauthorized`, another host key `AccessDenied`. A write says the path it wrote (`StorageMetadata.Path`), and keeping both or failing looks again before the file takes its name, so a file made meanwhile is kept.

### Naqel.Smb

- A new package: `SmbStorage`, a folder in a share on an SMB server, such as a NAS, a Windows computer or Samba, as an `IStorage` on SMBLibrary (LGPL-3.0), without mounting it, over SMB 2 and 3: listed depth first in name order, read in resumable, parallel ranges, written in parallel parts, each on a connection of its own, into a partial file that takes its name once whole, at once and never over a file made meanwhile unless it's to replace it, with the folders on the way made, and deleted and moved on the server (`IStorageDelete`, `IStorageMove`, `IStorageFolders`), and the room on the server's disk (`IStorageDetails`). `SmbOptions` names the server, the port, the share, the folder in it, and the user with a password and a domain. Paths match whatever their case, and names get the safe form `FileStorage` gives them. Connections are kept for the next request and closed when idle; one that broke or got no answer isn't used again. With SMB 3.1.1 every request is signed; with an older version, only where the server asks for it.

### Naqel.WebDav

- A new package: `WebDavStorage`, a folder on a WebDAV server, such as Nextcloud, ownCloud or a NAS, as an `IStorage` on `Naqel.Http`'s `HttpTransport`: listed and described with `PROPFIND` (one folder at a time, depth first in name order), read with `GET` in resumable ranges, written with `PUT` after making the folders on the way with `MKCOL`, and deleted, moved and copied on the server (`IStorageDelete`, `IStorageMove`, `IStorageCopy`), and the folder's quota (`IStorageDetails`, RFC 4331's `quota-available-bytes` and `quota-used-bytes`). Signed in to through the transport, such as with `HttpTransport.BasicAuthentication`; a refused sign-in is a `TransferErrorKind.Unauthorized` error that says so. A write says the path it wrote (`StorageMetadata.Path`).

### Naqel.Core

- A transfer that fails or is cancelled without a checkpoint to continue it from, as its source has no version or ranges, discards what it wrote, where it left a partial file nothing would find again. So does one that starts over, as its content changed, with what the checkpoint in its store was for.
- `FileTarget` with `FileConflict.KeepBoth` keeps two files of one name apart also when both are written at the same time, the second under the next free name, where they wrote into one partial file before.
- `FileStorage` makes empty folders, and deletes them (`IStorageFolders`).
- `RetryPolicy.MaxRequestedDelay`: the longest delay the other side may ask for before a transfer fails at once instead of waiting, for a caller that waits by itself, such as a queue. None by default, as before.
- `FileStorage` says how much room is free on the file system its folder is on, or would be on once it's made, and which that is (`IStorageDetails`): a disk or a network share, also one mounted in a folder or without a letter on Windows.
- `StorageResolveOptions`: what a write does with a file that's there for one resolution, instead of `StorageTargetResolver.Mode`, passed with `ResolveContext.With`, as `FileResolveOptions` does for `FileTargetResolver`.
- `FileStorage`'s writes say the path they wrote (`StorageMetadata.Path`), the safe name included.
- `FileTarget` with `FileConflict.KeepBoth` keeps a file made while the transfer ran too, taking the next free name, where it replaced it before.

### Naqel.Http

- No changes: released with `Naqel.WebDav`, `Naqel.Sftp`, `Naqel.Smb` and `Naqel.Core`.

## Naqel.Abstractions 1.0.0-preview, Naqel.Core and Naqel.Http 0.1.4-preview - 2026-12-15

### Naqel.Abstractions

- A new package with the contracts and nothing else: `ITransferSource`, `ITransferTarget`, the resolvers, `IStorage` and its capabilities, `ResolveContext`, `SourceInfo`, `Checksum`, `TransferProgress`, `TransferCheckpoint`, `TransferException` and the types they use, moved from `Naqel.Core`, whose namespaces they keep. Implement a source, a target or a resolver against it without the engine. Its .NET 8 build also has the contracts for plugins of the Naqel app, and its package the build targets for one: with `<NaqelPlugin>true</NaqelPlugin>`, a project gets its manifest written and is packed as a plugin.
- Starts at 1.0.0, its own version, by semantic versioning: a plugin built against it runs on a `Naqel.Abstractions` of the same major version and no older (`PluginContract.Supports`), and records the version in its manifest (`PluginManifest.AbstractionsVersion`) and its package's tags (`naqel-abstractions-<version>`).
- `TransferProgress` and `PartProgress` have public constructors, for an engine of another package to report progress.

### Naqel.Core

- Depends on `Naqel.Abstractions`, which has its contracts now; code that uses them changes nothing but, if it references the assemblies by name, the assembly.

## 0.1.3-preview - 2026-12-13

No changes to the packages: released with the app's languages (English, Arabic and German, with right to left), whose changes are in the app, the server and the web UI.

## 0.1.2-preview - 2026-12-12

### Naqel.Core

- A new speed limit applies at once, to reads already waiting at the old one: lifting or raising a limit, with `TransferOperation.SetMaxBytesPerSecond` or `BandwidthLimiter.BytesPerSecond`, no longer leaves a read waiting out its share at the old rate, which with a file's reads of 80 KB at a low rate could be seconds. A lower limit lengthens what's left of the wait the same way.

## 0.1.1-preview - 2026-12-12

No changes to the packages: released with the app's second preview, whose changes are in the web UI.

## 0.1.0-preview - 2026-12-07

The first release: transfers from a source to a target through one shared engine, for files, streams and HTTP. The API may still change before 1.0.

Both packages build for net8.0 (no dependencies), netstandard2.1 (.NET 5 to 7, .NET Core 3.x, Mono, Unity) and netstandard2.0 (.NET Framework 4.6.2 and later), with the same API. They need C# 9 or later.

### Naqel.Core

- `Transfer.From(source).To(target)`, `TransferClient` and `TransferOperation` to run transfers, with immutable `TransferOptions` and `RetryPolicy`.
- The engine: parallel parts, retries with backoff that continue a part where it stopped, response and idle timeouts (including the wait for an upload's answer), a speed limit per transfer or shared through `BandwidthLimiter`, progress through `IProgress<TransferProgress>`, and one restart when the content changes.
- `TransferOperation.SetMaxBytesPerSecond` and `SetMaxConnections` change the speed limit and the number of connections before or while a transfer runs; fewer connections let running parts finish. `BandwidthLimiter.BytesPerSecond` can change at any time, and 0 means no limit.
- A connection that frees up takes the end of the running part with the most left, so a slow part doesn't hold up the end of a transfer, and more connections speed up a transfer that started with one. Targets opt in with `TargetCapabilities.SplittableParts`; files and seekable streams do. `TransferOptions.AdaptiveSplitting`, on by default, turns it off to keep exactly the planned parts.
- `TransferResult.Location` says where the content ended up: the file's path, or the uploaded URL. `TransferResult.TargetMetadata` says what the target created, such as an upload's ETag.
- Progress through `IProgress<TransferProgress>` ends with a final report however a transfer ends (`Completed`, `Failed` or `Canceled`), and lists every part with its range, bytes moved and state, and `TransferResult.SingleConnectionReason` says why a transfer used one connection.
- `TransferFailedException` for every failed transfer, with the error kind, the side that failed, whether it's transient, the failure itself and every failed part; protocol packages derive their own exceptions from `TransferException`.
- Checkpoints: `GetCheckpoint()`, `ResumeFrom(checkpoint)`, and `WithCheckpointStore(ICheckpointStore)` to continue unfinished transfers by themselves, with `FileCheckpointStore`. A checkpoint only continues the same content, by `SourceInfo.Identity` and version, and keeps a fingerprint of the identity rather than the URL.
- Checksum verification with `WithExpectedChecksum(Checksum.Sha256("…"))`, hashed while streaming or by reading the target back.
- Traces and metrics through `ActivitySource` and `Meter`, named in `NaqelDiagnostics`.
- `FileSource` and `FileTarget` in `Naqel.Files`, and `StreamSource` and `StreamTarget` in `Naqel.Streams`. `FileSourceResolver` and `FileTargetResolver` resolve `file:` references, so whole folders copy through resolvers.
- Every retry shows in progress as `Retrying`, with its error, in at least one report, even when the reports come late, such as while the thread pool is busy, or the transfer ends before the next one.
- `ConcatenatedSource` joins ordered pieces, such as stream segments or archive volumes, into one content that can still be split into parallel parts and resumed. `FileTarget.InDirectory` makes names from sources safe on every OS, including names Windows reserves and names too long for the file system.
- The contracts for new protocols: `ITransferSource`, `ITransferTarget`, `ITargetSession` and `IVerifiableSession`. `IAcknowledgingSession` is for targets that keep only what their server acknowledged, such as chunked upload sessions: parts continue from the last acknowledged byte, and checkpoints count only those. `TargetCapabilities.PartSizeMultiple` aligns part sizes to what a target requires.
- Resolving references into sources and destinations into targets, for any protocol: `ISourceResolver`, `ITargetResolver`, `ResolvedSource` and `ResolvedReference`, `RelativePath`, and `Resolve` to follow references across resolvers the caller chooses. A `ResolveContext` carries per-call options for every resolver along the way and a filter on the sources found.
- Storages, in `Naqel.Storage`: `IStorage` lists, describes, reads and writes a place where files live, with `IStorageDelete`, `IStorageMove`, `IStorageCopy` and `IStorageLookup` for what a storage can do besides. `StorageSourceResolver` and `StorageTargetResolver` resolve the references under a root URI for any storage, numbering files that share a path, as Google Drive allows. `FileStorage` is a local folder as a storage.

### Naqel.Http

- `HttpTransferException` with the status code, reason phrase, method and URL of a failed request.
- `HttpSourceOptions` for packages whose services hand out their own links: a stable `Identity`, so a checkpoint fits a new signed link; a `Name`; and `Refresh`, called for a new URL when a link expired (401, 403 or 410), shared by parts that find it expired at the same time.
- `HttpSource`: downloads with range requests, `If-Range` when resuming, a one-byte probe to learn the length and range support, the file name from `Content-Disposition`, and the checksum from `Repr-Digest` or `Digest`. It asks for content unencoded and refuses a response the server compressed anyway, whose bytes, length and ranges wouldn't be the content's.
- `HttpTarget`: uploads with `PUT`, `POST` or a `multipart/form-data` form, and `WithResponseHandler` for the server's answer. A `POST` the server received completely is never sent again.
- `HttpTransport` for the `HttpClient`, the User-Agent and request settings such as `BasicAuthentication`. `HttpTransport.SendAsync` and `HttpTransferException.FromResponse` let packages for particular services make their own API calls the same way.
- `ChunkedUploadTarget`, a base for uploads through upload sessions such as Drive's, OneDrive's, Dropbox's or tus: a package supplies the steps (start, send a chunk, ask where a session stands, and optionally finish or cancel), and the base sends the chunks in order, sends again what the server didn't take, and lets a failed or later transfer continue from what the server acknowledged. `ChunkedUpload.Acknowledged` tells the steps how far the server is.
- `HttpSourceResolver` resolves `http:` and `https:` links into sources, with their name and length, and `HttpTargetResolver` uploads into WebDAV-like folder URLs, one escaped segment per path segment.
- `BearerTokenHandler` adds an OAuth bearer token to every request and gets a fresh one when the server rejects it: a request without a body, or with one in memory such as an API call's JSON, is sent again at once, and a streamed upload is retried by the transfer with the fresh token.
