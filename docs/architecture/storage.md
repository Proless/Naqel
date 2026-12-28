# Any storage, any engine

- **Date:** 2026-12-26
- **Status:** approved on 2026-12-26; its first part, whole files, is built, 21a's trial says torrents can go both ways, and phases 21 to 23 are built, 21g, using the work folder whenever there's room, last
- **Phases:** 21 to 23 of [the app's plan](app.md#8-phases)

Naqel is meant to carry anything from anywhere to anywhere. For links and files it does: Naqel's own engine moves any source to any storage. This plan makes the same true for the other engines, for files on the user's own device, and for copying and moving between locations.

Afterwards, a new storage works with every engine and a new engine with every storage, without either knowing the other.

**Naqel's own disk is small.** The server or the computer Naqel runs on may have little free space, while the storages are large. So content passes through Naqel and isn't kept there: a transfer of any size needs no more than a small, fixed buffer. The one exception is a program that can only work in a real folder, yt-dlp, and that's kept to one video at a time. Whoever has another disk or a share to spare can give it to Naqel as its work folder, and Naqel does more with it.

## 1. Today

| From → to | Today | After this plan |
|---|---|---|
| Link → location | Works | Same |
| Location → link | Works | Same |
| Location → location, copy | Works, always through Naqel; empty folders are left out | On the server where the storage can; empty folders too (23a, done) |
| Location → location, move | Between any two, by renaming where one disk, share or server holds both (23b, done) | Same |
| Video → location | Works, but its last copy into a storage that isn't a folder shows no progress and starts over when interrupted | Shows progress, and continues where the storage can (21e, done) |
| Torrent → location | Any that can be written to, without its space on Naqel's computer: *Folder*, SMB and SFTP directly (21c), WebDAV in order (21d) | Same |
| Video or torrent → upload link | A torrent works, and can't seed (21d); a video is refused | Both work (21e) |
| The computer's files → location, desktop app | Works through *Choose files*, not by dropping them | Both (22c, done) |
| The device's files → location or upload link, browser | Refused, but for files a plugin opens, such as a torrent file | Works (22) |

Four things in the code cause the gaps:

1. **Engines asked whether a destination is a folder on this computer** (`IEngineHost.LocalPath`), not what its storage can do. They say what they need instead now (21b).
2. **An engine could only refuse a storage** (`ITransferEngine.CannotSaveTo`). The manager picks the way to it now (21b), of which there are more with each part.
3. **Saving, naming, deleting and following moved files were written again in each engine:** in `NaqelJob`, `YtDlpJob` and `TorrentJob` with `TorrentPlaces`. The manager does it now, for the first two since 21b and for torrents since 21c.
4. **Storages could copy on their server,** but nothing used it. A target says now which sources it can copy by itself, and every transfer asks (23a).

What stays as it is: sources and targets with their parts, retries and checkpoints; resolvers and how one is chosen; the queue, the rules and the trash.

## 2. The idea

**Storages say what they can do, engines say what they need, and Naqel picks the route.**

### 2.1 What a storage can do

| | Folder | SMB | SFTP | WebDAV | S3 (later) |
|---|---|---|---|---|---|
| Continue a file partly written | Yes | Yes | Yes | No | Yes |
| Several parts at once | Yes | Yes | Yes | No | Yes |
| Read from anywhere in a file | Yes | Yes | Yes | If its server can | Yes |
| Write anywhere in a file | Yes | Yes | Yes | No | No |
| A real path for other programs | Yes | No | No | No | No |
| Copy on the server | By the system | Yes, if the server can, also into another share | No: SSH.NET doesn't offer it | Yes | Yes |
| Move on the server | Same disk | Same share | Same server, signed in as the same user | Same server, signed in as the same user | No |

`StorageAbilities.Of` reads them in one place: the first two from the target a storage opens (`TargetCapabilities`), the others from small interfaces a storage has or doesn't. `LocationInfo.Abilities` tells the UIs. Whether a WebDAV server lets a file be read from its middle, only its answers say, so that isn't among them.

### 2.2 What an engine needs

```csharp
public enum StorageNeeds
{
    Transfers,      // writes whole files through storages' targets: Naqel's own engine
    RandomAccess,   // reads and writes anywhere in files, or from start to end where it must: BitTorrent
    LocalFolder     // a real folder: yt-dlp
}
```

### 2.3 The routes

The first that fits is taken; with *When space is available* (section 4, part 21g), the work folder comes before *In order*, and before *Direct* where the storage can't continue a file:

| Route | When | Space on Naqel's computer |
|---|---|---|
| **On the server** | A copy or a move the storage can do itself | None |
| **Direct** | The storage has what the engine needs: every transfer of Naqel's own engine, and torrents on *Folder*, SMB and SFTP | None but memory |
| **In order** | A torrent, where a file can only be written from its start to its end: WebDAV and upload links | A fixed buffer, 512 MB for each torrent |
| **Through the work folder** | A program that needs a real folder: yt-dlp, for any destination that isn't one. Also torrents and files to storages of the two rows above that can't continue or write anywhere, if the user allows it and there's room (section 4) | What the user gives it; it can be another disk or a mounted share |

- Nothing larger than the buffer is kept on Naqel's own disk unless the user gives the work folder the room.
- The route is picked once the destination is known: after the rules have placed the job (`PlaceAsync`), before any content is written. It follows from the engine's needs and the storage's abilities (`StorageRoutes`), so a restart doesn't change it. With *When space is available*, what a job has in its work folder says which it is, so it stays as it began when the setting changes.
- A destination that's a `file:` folder on the desktop counts as a *Folder* storage, so engines see no difference.

## 3. Contracts

As in the app's plan, these show the shape; names and details are settled as each phase is built.

```csharp
public interface ITransferEngine
{
    StorageNeeds Needs => StorageNeeds.Transfers;     // replaces CannotSaveTo
    // ... the rest as it is
}

public interface IEngineHost
{
    // The job's own folder and what it saved. Asked again after a restart, it answers the same.
    Task<IJobFiles> OpenFilesAsync(JobRequest request, CancellationToken cancellationToken);
    // ... the rest as it is
}

public interface IJobFiles
{
    string WorkFolder { get; }                        // a real folder of the job's own, for an engine that needs one
    Task<IDisposable> ReserveAsync(long length, CancellationToken cancellationToken);   // room in it, before anything is written there
    string? FileName { get; }                         // the name the destination gives its only file, if any
    Task<SavedFile> SaveAsync(string file, string path, string? tag, CancellationToken cancellationToken);   // a file in it is whole
    Task AddAsync(SavedFile file, CancellationToken cancellationToken);   // one the engine saved itself, or found
    Task<IReadOnlyList<SavedFile>> GetSavedAsync(CancellationToken cancellationToken);

    // Files written anywhere in where the job goes, under names of their own until they're whole
    Task<SavedFile> CreateAsync(string path, string? tag, CancellationToken cancellationToken);
    Task<IReadOnlyList<SavedFile>> GetUnfinishedAsync(CancellationToken cancellationToken);
    Task<IStorageFile> OpenAsync(SavedFile file, bool write, CancellationToken cancellationToken);
    Task<SavedFile> CompleteAsync(SavedFile file, long length, CancellationToken cancellationToken);
    Task DeleteAsync(SavedFile file, CancellationToken cancellationToken);
    bool ReadsBack { get; }                           // whether they're compared before that, as the storage has them
    Task<IStorageFile> OpenReadBackAsync(SavedFile file, CancellationToken cancellationToken);
    Task<IReadOnlyList<SavedFile>> FindAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken);   // what's there already
    Task<IReadOnlyList<SavedFile>> ForgetMissingAsync(CancellationToken cancellationToken);   // what the user deleted

    // Whether the four above work where the job goes; otherwise content is saved from its start to its end, as it comes
    bool RandomAccess { get; }
    Task<SavedFile> SaveAsync(ITransferSource content, string path, string? tag, IProgress<TransferProgress>? progress, CancellationToken cancellationToken);
}

public interface IStorageRandomAccess                 // Folder, SMB, SFTP
{
    Task<IStorageFile> OpenAsync(string path, bool write, CancellationToken cancellationToken);
}

public interface IStorageFile : IAsyncDisposable
{
    Task<int> ReadAsync(long position, Memory<byte> buffer, CancellationToken cancellationToken);
    Task WriteAsync(long position, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
    Task FlushAsync(CancellationToken cancellationToken);
}

public interface ICopyingTarget : ITransferTarget     // Folder, SMB, WebDAV
{
    bool CanCopy(ITransferSource source);             // a quick look: the same server, disk or account
}

public interface ICopyingSession                      // what its sessions are too
{
    // False where the server can't after all: the content goes through Naqel then
    Task<bool> CopyAsync(ITransferSource source, ByteRange range, IProgress<long> copied, CancellationToken cancellationToken);
}
```

**A copy on the server is a transfer like any other** (23a): the engine asks the target before it reads anything, so what holds for transfers holds for it too, such as its partial file, its retries, its progress and *If the file exists*. An operation of the storage's own would have needed all that again. How it works is in [the libraries' architecture](libraries.md#55-copies-the-target-makes).

**`SaveAsync` does all that engines did for themselves:** it takes the job's write mode and the next free name, moves the file where that's on the same disk or else copies it, and keeps where it went. So the manager, not the engine, knows a job's saved files, deletes them with the job, and follows them when the user moves them.

**A move on the server is the storage's** (23b): `IStorageMove.TryMoveFromAsync(from, item, path)` renames an item of another storage, a folder with everything in it, and never replaces anything. `null` says it can't, as the two are on different disks, shares or servers: nothing has changed then, and the item is copied. A move is a job of Naqel's own engine whose request says so (`JobRequest.Move`).

**What went with 21b:** `LocalPath`, `CannotSaveTo`, and what `NaqelJob` and `YtDlpJob` did to save, delete and follow files. **What went with 21c:** `TorrentPlaces`, which kept where a torrent's files are, `ITransferEngine.FilesMovedAsync`, and MonoTorrent's resume data. An engine reads a file such as a `.torrent` through its storage, so one in any location can be opened, not only in a *Folder*.

## 4. Space on Naqel's computer

### Room is counted for each disk (done)

- **Before a transfer starts**, what it will write to a local disk is reserved: its files, for a *Folder* on that disk, its buffer, or its video. Transfers that share a disk share its room.
- **2 GB always stays free** on each disk Naqel writes to, as the system and Naqel's database need it.
- **What doesn't fit now waits** in the queue without holding a place, saying how much is missing, and starts by itself once there's room. So does one whose disk fills up while it runs; it continues where it stopped.
- **What could never fit** fails, saying how much it needs and how much there can be. *New transfer* says before it's added what a location lacks, and when a video may need more than the work folder can hold, where the sizes are known.

### The work folder

A real folder Naqel can use where a protocol, an engine or a storage can't do what's needed. It's small and local unless the user says otherwise, and **the more room it's given, the more Naqel does with it**.

**Which folder**

- **By default** `work` in Naqel's data folder, so nothing has to be set up.
- **Any other folder of the computer or the container:** another disk, or a share mounted from a NAS. It has to be a real path, so an SMB, SFTP or WebDAV location can't be one, but the same share mounted can.
- **Preconfigured on the server** as the others are, with `NAQEL_WORKFOLDER`, `NAQEL_WORKFOLDERLIMIT` and `NAQEL_WORKFOLDERUSE`, or `--WorkFolder` and so on:

  ```yaml
  volumes:
    - naqel-data:/data
    - /mnt/nas/naqel-work:/work
  environment:
    NAQEL_WORKFOLDER: /work
    NAQEL_WORKFOLDERLIMIT: 500GB
    NAQEL_WORKFOLDERUSE: when-there-is-room
  ```

- **Changed at any time** in *Settings* › *Transfers*, in both apps. What's set there counts from then on, as with the plugin sources; an empty path goes back to the configured one.
- **Tested before it's kept:** Naqel writes a file there, reads it back, renames and deletes it, and shows the free space and what holds the folder. A configured one that fails the test is said in the UI and the log; transfers that need it wait, and Naqel doesn't quietly use another disk. Naqel never makes the folder itself, so a mount that was forgotten is found at once.
- **After a change**, transfers that have content in the old folder finish there, and new ones use the new one. The old one is left empty.

**What it's used for**

| *Usage* | Videos | Torrents to WebDAV and upload links | Files to a storage that can't continue an interrupted one |
|---|---|---|---|
| **When required** (default) | Yes, unless they're saved to a local disk | In order, through the fixed buffer | Straight through; an interrupted file is sent again from its start |
| **When space is available** | The same | Whole, if they fit: faster, as pieces come in any order, and seeded from there where the storage can't be read from the middle | Collected first, if they fit: retrying the upload needs neither the source nor the user's device again |

- With *When space is available*, what doesn't fit takes the other route at once, rather than waiting.
- A file on Naqel's own computer isn't collected, as it's at hand anyway, nor one that's moved, nor one the storage copies by itself.
- Torrents and files to *Folder*, SMB and SFTP go directly either way, as they gain nothing from it.

**How much of it**

- **The limit** is 10 GB for the default folder, as it shares the disk with Naqel's data. For a folder the user names, it's all that's free but 2 GB, unless they set one.
- **One video at a time (done):** a playlist's next video is downloaded only once there's room for it, so a slow storage doesn't fill the folder. A video needs about twice its size, as its picture and sound are downloaded apart and then joined. yt-dlp asks before each, and waits for the answer; where nothing says how large one is, it's downloaded once it's the transfer's only one there. One that can never fit is passed over, and the transfer says so.
- Everything is deleted as soon as it's delivered, or with its job. What belongs to no job is deleted as Naqel starts.

**When it's a share or another disk**

- **It's watched as locations are:** when it isn't mounted, transfers that need it wait, and nothing is written to the disk below it, until it's back or the user goes on with the folder as it is.
- **Each Naqel has a folder of its own in it**, `.naqel-work/<its id>`, so two can use one share without deleting each other's content.
- The rules of section 8 hold there too: a file is delivered only after it was read whole from the work folder, against the hashes kept as it was written.
- Naqel's database never goes there.

**For a *Folder* location on a local disk (done)**, yt-dlp works in `.naqel-work` inside that location, hidden as the trash is, and saving is only a rename: a video isn't copied, and the work folder's limit doesn't hold it back, only the 2 GB that stay free. A location on a mounted share isn't one, as working over the network would take longer than one copy.

### Delivery

Done for yt-dlp, whose files also go to upload links this way:

- Naqel takes a file from the work folder to its storage as its own engine makes transfers, with parts, retries, the job's limits and a checkpoint, so it continues where the storage can.
- **What the user sees:** the transfer is *Finishing*, with the progress of the delivery. While a playlist's next video still downloads, it stays *Transferring*.
- **A failed delivery fails only the delivery:** retrying it downloads nothing again, and asks the video's site for nothing. What's already made goes first, before a playlist's next video.
- A missing or silent location has the job wait, as today; the file stays in the work folder meanwhile, and counts towards the limit.

## 5. Files from the user's device

Naqel can't fetch these: the browser has to send them, and may be gone halfway. So the device becomes a source like any other, which Naqel's own engine reads from, and everything else follows from that: the queue, progress, limits, rules, labels and any destination, an upload link included.

Built with 22a, the source, the API and `Naqel.Client`, 22b, the web UI (`stores/device-files.ts`), and 22c, the desktop app (`DroppedItems`).

```text
POST /api/v1/device-files                          the paths, sizes and dates of files; answers an id and a link for each file or folder
GET  /api/v1/device-files/{id}                     the same again, to compare files chosen again
POST /api/v1/device-files/next                     which ids can be sent, and which ranges are being sent; waits until Naqel wants part of one, and answers the file, the offset and the length
PUT  /api/v1/device-files/{id}/{file}?offset=...   those bytes
POST /api/v1/device-files/{id}/{file}/refuse       the file was changed or deleted on the device
```

1. The user drops files or folders, or chooses them, says where they go, and gets normal transfers: a folder is one, each file otherwise one.
2. Each has a hidden storage location of its own (`location://device-<id>/`, `DeviceStorage`), as files a plugin opens have. So folders, continuing, and waiting for a location that's gone are the same code as for any other.
3. When a transfer's turn comes, its source asks for a range. The page sends exactly that, 8 MB at a time, below the limits most reverse proxies have, and up to three at once. The transfer reads it straight from the request, which ends once that's done, so the page never sends faster than the destination takes it.
4. A range that breaks off is asked for again from where it broke off, and at once where the page never got the answer that asked for it. One nobody starts sending within 15 seconds is given to whoever asks next, unless the page says it's sending it, as a proxy may take in all of a range before it passes any on. A proxy that refuses 8 MB gets less at once. One request asks for all of a page's files, as a browser allows only about six connections.
5. **Nothing is kept on Naqel's computer** but the names, sizes and dates, unless the work folder is to be used whenever there's room (section 4): then a file for a storage that can't continue one is collected there first, and a transfer of a single file needs the page only until then. Where the destination can continue a file (*Folder*, SMB, SFTP), so does the transfer. Where it can't (WebDAV and most upload links), a file is sent again from its start, by itself, once the device was gone for a minute or Naqel restarted; a shorter break doesn't interrupt it.
6. **When the device is gone** for a minute, neither asking nor sending, or at once where the page says it's being closed, the transfer waits in the queue without holding a place, saying *Waiting for your device*, and continues when it's back. The UI has it under *Needs attention*, as only the user can bring the files back.
7. **After closing or reloading the page**, a browser has lost the files. The transfer offers *Choose the file again*, and continues if its name, size and date are the same. The browser asks before it closes a page that's still sending.

- **A file a plugin opens**, such as a torrent file, is opened. Its row can switch to sending the file itself, and back.
- **The type** of these transfers is *Upload*, wherever they go.
- **The desktop app** reads the computer's files itself, so nothing needs to stay open. For dropped files it needs their paths, which the page never gets. On Linux the window takes what's dropped and has the paths (22c); with a server shown, the app sends the files there itself, for as long as it runs. On Windows the web view takes what's dropped on the page, and keeps the paths behind an interface Avalonia doesn't expose, so the page sends the files as in a browser. *Choose files* reads them by their paths on both.
- **`Naqel.Client`** has the same (`DeviceFileSender`), for the desktop app's servers, the later Android app and scripts.
- **Security:** the same sign-in as the rest of the API; only ranges Naqel asked for are taken, never more than the file's stated size; names are checked as paths within the destination; and what belongs to no transfer is forgotten after a day.

## 6. Torrents without space of their own

### Direct: Folder, SMB and SFTP

Built with 21c. MonoTorrent lets its disk writer be replaced (`Factories.WithPieceWriterCreator`), so Naqel reads and writes a torrent's files itself, in a *Folder* too: there its unfinished files have names of their own as well.

- **There's one writer for all torrents**, which hands each torrent's blocks to its own store. MonoTorrent writes blocks of 16 KB in any order. Those that wait are joined with their neighbours, up to 64 KB, and up to four writes run at once.
- **An error in the writer would have MonoTorrent stop the torrent and forget what it checked.** So a server that's gone is asked again for a minute. After that Naqel stops the torrent itself, which goes back into the queue and is tried again. One that has all its files goes on waiting for its storage instead, and says so.
- **Naqel keeps which pieces are there**, not MonoTorrent: those that were flushed, at least every 30 seconds, and those that came since. After a restart, or when a server may have lost something, only the latter are compared with the torrent's hashes, so a large torrent goes on at once.
- **A file gets its name** once all its pieces are there, are flushed, and were read back and compared with the torrent's hashes. On a *Folder* they're read back only where the user wants that. A piece that isn't right is downloaded again; after three times the transfer fails, naming the files.
- **Files left out** can share a piece with one that's chosen. Their part of it goes into one unfinished file beside the others, to share the piece whole, which is deleted once the torrent isn't shared anymore.
- **A file that's there already** with the same name and length is compared: where it's the torrent's, it's taken as it is. Otherwise it's left alone, and what's right of it is copied rather than downloaded.
- **Peers ask for one block after another**, so up to 1 MB is read at once from a server, and 32 MB for all torrents are kept in memory.

### In order: WebDAV and upload links

Built with 21d. These take a file only from its start to its end, and a torrent's pieces come in any order. So Naqel asks the peers for the pieces in order:

- **The buffer** is a file of a fixed size in the job's work folder, 512 MB unless the user sets another (*Buffer size*, which counts from a torrent's next start). It holds the pieces asked for but not yet passed on, each checked against the torrent before it goes to the storage, and again as it goes, as a slow storage takes it for long enough that the disk could damage it in between. When the storage is slower than the peers, Naqel asks for no more until there's room again. After a restart, what's in it is found by the torrent's hashes.
- MonoTorrent has a mode for watching a video while it downloads, but that also fetches pieces from further on, so it isn't bounded. What chooses the pieces can be replaced too (`ChangePickerAsync`), and ours stays within the buffer.
- **Files are saved in the torrent's order,** the first as its pieces come, and up to three after it that are whole in the buffer. Each goes the way of every other transfer (`IJobFiles.SaveAsync` with a source): under a name of its own first, read back and compared, with the job's *If the file exists*.
- **When an upload breaks off**, that file starts over once the server answers: out of the buffer where that holds all of it, as it does for one of up to half its size, and otherwise it's downloaded again. After three times the transfer fails, saying that the file is too large for the buffer. What the broken upload left on the server, also where Naqel crashed or the server finished it only after it was told to delete it, goes once the file is saved, or with the transfer.
- **What it costs:** it can be slower, as Naqel can't take whichever piece is at hand, and less is shared while downloading: only the files that are saved already, as what's in the buffer is gone from it before a peer could read it. *New transfer* says so for a torrent with such a destination.
- **A file that's there already** with the same name and length is compared where it is, if the server lets it be read from anywhere: where it's the torrent's, it's taken as it is, and otherwise it's dealt with as the transfer says.
- **An upload link** gets each file by itself, and nothing can be read back from it, so the torrent completes without seeding.

**With the work folder used whenever there's room** (21g), and room for all of a torrent there, the buffer has a place for every piece instead of a window:

- The pieces come in any order, the rarest first, and all of them can be shared at once, so it's as fast as any other torrent. Each file is saved once it's whole, and one whose upload breaks off is sent again without downloading any of it.
- Once nothing's missing and only files are left to save, the transfer is *Finishing*.
- It's seeded from the storage where that can be read from the middle, and the buffer goes at once. Where it can't be, or it's a link, it's seeded from the work folder, which keeps it until the ratio is reached.
- Without room for it as it starts, it goes in order at once. After a restart it goes on the way it began, also where the setting is another by then.

### Seeding

**Seeding only reads.** So a torrent seeds from the storage it's saved in, where that can read from anywhere in a file. Nothing is kept on Naqel's computer for it. Where a storage can't, and for an upload link, the torrent completes without seeding.

### The trial

21a answered this on 2026-12-26, before anything is built on it, with a throwaway program on `Naqel.Smb`, `Naqel.Sftp`, `Naqel.WebDav` and MonoTorrent 3.0.2. A torrent of 3.2 GB (43 files, pieces of 4 MB) came from four seeds, and everything, Samba, OpenSSH, Apache and rclone too, ran on one computer with six cores. MonoTorrent itself takes 66 to 77 MB/s there into a local folder, so nothing can show more than that.

| Question | Good enough | Result |
|---|---|---|
| Direct onto Samba and OpenSSH: speed | At least half of the same share mounted as a *Folder* | **Yes:** SMB 52 to 67 MB/s, mounted 54; SFTP 48, mounted 49 |
| In order onto WebDAV: speed | At least half of uploading the same file by itself | **Yes, as far as MonoTorrent goes:** Apache 69 MB/s, as fast as into a local folder, but 38% of an upload by itself (184); rclone 74 of 92; a server that takes 20 MB/s, 19.4 either way |
| In order: space used | Never more than the buffer, also when the storage is much slower than the peers | **Yes:** 512 MB at most, also with that server and peers three times as fast |
| Content | Identical, every time | **Yes, with MonoTorrent's own cache off.** With it on, files had holes after the server was gone for 5 minutes |
| The server is gone for 15 seconds, and for 5 minutes | Direct: goes on without starting over. In order: only the file being written starts over | **Yes**, for both |
| Seeding from each | A peer gets the whole torrent | **Yes:** from SMB with 33 MB/s, SFTP 36, WebDAV 43; also from a torrent that's still going in order |
| Processor and memory | No more than twice a *Folder*'s, and the buffer | **Yes, with writes of up to 64 KB:** processor time 0.8 to 1.3 times a *Folder*'s; memory at most 132 MB for SMB, 137 for SFTP and 118 in order, against 76 to 96 |

So SMB and SFTP are written directly (21c), and WebDAV in order (21d). One peer of the four with 200 KB/s didn't slow in order down. Not tried: a server that loses power, a real NAS, and the internet's peers.

**What the trial found, which 21c and 21d keep to:**

- **MonoTorrent's cache stays off for our writer.** It counts a block as written while it's only in memory, and a write that fails later is lost without a word: the piece passed its check, and the file has a hole. So a block counts only once the server has it.
- **Neighbouring blocks are joined into writes of up to 64 KB.** Larger ones gain little here, as four connections write at once, but SMBLibrary copies each several times, which took up to 405 MB of memory with writes of 1 MB.
- **After an error, MonoTorrent forgets what it has checked** and reads all of it back. So Naqel stops the torrent itself when the storage stays away, and hands it what was checked when it goes on, which is only right with the cache off.
- **What's written since the last flush is checked again** when a server was gone, as it may have lost power (not tried).
- **Never answer a read with less than was asked:** MonoTorrent sends the peer whatever is in its buffer then. A piece of a file still on its way to WebDAV is waited for.
- **A second peer is asked only for the piece the storage waits for.** Asking for any piece in the buffer downloaded 39% more than the torrent while the storage was slow.
- **A file smaller than half the buffer stays in it until it's whole**, so only a larger one is downloaded again.
- **MonoTorrent makes empty files itself**, at the path it's given, so that's a folder in the work folder, and Naqel makes them in the storage.
- **Apache takes no more than 1 GB in one upload** unless `LimitRequestBody 0` is set. It says so at once, and so must the transfer, rather than trying again.

## 7. Copying and moving between locations

Both are transfers, with a queue, progress, pause and retry, for files and whole folders.

### Copying

- Within one storage, or between two on the same server signed in to as the same user, the storage copies by itself where it can: WebDAV with `COPY`, SMB with its copy request, folders on one disk through the system.
- Everything else goes through Naqel's memory, as today, without using its disk. So does a copy whose server says it can't, without the user noticing.
- Empty folders are made too, where the storage has folders.

### Moving

1. **On the server where possible:** within one storage, one disk, one share or one server, a move is a rename and takes a moment: of the whole folder where nothing is at its destination, or else of each file. It's noted before it's done, so a restart in between finds what was renamed.
2. **Otherwise file by file:** copy it, check the copy, note that it's there, have the other transfers follow, and only then delete the original. Never in another order, so whatever happens halfway, each file is whole in at least one of the two places.
3. **The check:** the original hasn't changed since it was read, by its version, size and date, and the copy is read back from its storage and compared as a whole (section 8), which takes about as long again. A move on the server has no copy to check. An original that changed is copied again, twice at most, and then stays, and the transfer fails.
4. **A folder** is deleted once it's empty. A file that couldn't be moved stays with its folders while the others go on, and the transfer fails saying which.
5. **After a restart**, a file whose original is gone and whose copy was noted counts as moved.
6. **One file reached through two locations** is never replaced by itself: where a file of the same name and size is at the destination, a small file made beside the original and looked for beside the other tells whether the two folders are one.

**What protects the user's files**

- Files that a transfer not yet completed uses can't be moved: the move fails, naming the transfer. Those that use them after they completed, such as a torrent that seeds, stop until the move is done.
- Completed transfers follow their files into the other location, each as soon as it's there, and a torrent seeds on from there where that storage can (21c), or else stops seeding, which is said before (23c).
- **Removing a move from the list never deletes files.** The option isn't offered, and does nothing when it's asked for, as what it moved may be the only copy.
- A location, or a folder into itself, can't be moved.
- *If the file exists* applies to each file: keep both, replace or fail. A file is replaced only by a whole one that's checked. Folders with the same name are merged.

## 8. Whole files, whatever happens

**A file Naqel calls completed is whole and the same as its source.** That comes before speed and before space, for every route and storage, with any number of transfers at once.

### Where it fell short

Parts, retries and checkpoints already keep content whole for one transfer (`PropertyTests`). Looking at several at once for this plan found gaps. The first part of phase 21 closed the first four, for Naqel's own engine on every storage ([whole files](libraries.md#461-whole-files)), and 21b the fifth ([reading back](libraries.md#651-reading-back)); 21c closed the last, torrents' unfinished files:

| Gap | What happens | Seen |
|---|---|---|
| **Two transfers with *Replace* or *Fail* to one file share its unfinished file**, `name.naqel-part` | Both write into it. The first says it's completed, with a file mixed from both | Reproduced on a *Folder*: 137,856 bytes of one and 262,144 of the other. SMB and SFTP open the file the same way |
| *Keep both* on SMB and SFTP looks for a free name and then makes the file, in two steps | Two transfers in the same moment can get the same name | From the code |
| *Keep both* and *Fail* on WebDAV look first and upload later, straight to the final name | The later one replaces the earlier; what breaks off may stay there under the file's own name | From the code |
| Nothing is forced onto the disk before a file gets its name, or a checkpoint counts it | After a power cut, a completed file can miss content | From the code |
| Content is compared only where the source gives a checksum | A mistake on the way to a storage can go unnoticed | From the code |
| A torrent's unfinished files have their final names | Copying their folder meanwhile copies halves | From the code |

*Keep both*, the default, was right on a *Folder* in the same test.

### Rules for content

1. **A file gets its name only once it's whole.** Until then it has a name of its own that isn't listed, torrents' files too, as Naqel writes their pieces itself: MonoTorrent's own names for unfinished files don't work reliably in the version there is. WebDAV gets the upload under such a name and then a `MOVE`. Only an upload link can't have this.
2. **On the disk before it counts:** content is flushed, where the storage can, before a file gets its name and before a checkpoint says it's there. A *Folder* and SMB can. SSH.NET has no way to ask an SFTP server for it, and WebDAV has none at all, so there a server's power cut can still take what it said it had, and only reading back (rule 4) finds that.
3. **The size is always checked** with the storage after writing, and a checksum wherever the source gives one.
4. **Reading back:** as content passes through, Naqel keeps a hash of every 8 MB, or of larger blocks for a file of more than 32 GB. Once all is written, and before the file gets its name, it can read the file from its storage and compare, without the source. A block that differs is written again, on WebDAV the whole file, and the transfer fails if it still does. On Linux it's read from the disk or the mounted share, not from the system's memory; Windows can't be asked for that.
5. **When it's read back:** always for a move, before the original is deleted, and for a torrent on anything but a *Folder*, against the torrent's own hashes. For all other transfers a setting, *Check files after saving*, turns it on.
6. **From the user's device**, each range comes with a checksum. A file chosen again must have the same name, size and date, and its last range is compared before it goes on.
7. **A source that changes meanwhile** has the file start over, as today.

### Rules for transfers at once

1. **An unfinished file belongs to one transfer:** its name has the transfer's own id in it, and it's made only if there's none of that name. So no two transfers can write into the same one, not even from two Naqels, or through two locations that lead to one folder.
2. **One transfer at a time for a file:** the manager knows which files are being written, ignoring case where the storage does. A second one for the same file takes the next name with *Keep both*, waits for the first with *Replace*, and fails at once with *Fail*. Naqel's own engine goes by this list. A torrent downloads into its own unfinished files whatever others write, and only takes the name in the last step below, so there's nothing it could wait for. What yt-dlp made goes by the list as it's saved, from the work folder.
3. **The last step is one the storage can't do halfway:** a rename that refuses when something is there, unless it's to be replaced.
4. **What's being written isn't read, moved or deleted.** Transfers, moves and a location's page go by the same list.
5. **Late writes do no harm:** when a request is given up, its connection is closed, and anything of it that still arrives reaches only that transfer's own unfinished file, with the same bytes for the same place.
6. **A connection does one thing at a time** where its library can't do more, as SMBLibrary, which mixed up content in every run of its trial when it shared one.

## 9. In the UI

- **New transfer** says how much room a transfer needs on Naqel's computer, where it needs any, and when there isn't enough. It says when a torrent goes in order, and what that means.
- **New transfer** takes the device's files and folders, dropped or chosen, beside links and locations' files.
- **New transfer**, for files of a location going to one, has *Copy* or *Move*. A file a plugin opens, such as a torrent file, is a link there, which *Direct* transfers itself.
- **A location's files** have *Copy to…* and *Move to…*, in a file's menu and for several selected, with the folder dialog that can now change location. Within the location *Move to…* is done at once, as before; everything else is a transfer. A folder copied to where it is gets a number, and one can't go into itself. What a transfer not yet completed uses can't be moved, which the dialog says, naming it, as far as the UI knows; the server refuses the rest. The list shows what arrived or went once its transfer ended.
- **A transfer's details** say its route, and show a delivery's progress.
- **Transfers** can be filtered by the new type, *Move*. One from the user's device is an *Upload*, to a location as to a link. Removing a *Move* offers no deleting.
- **Settings** have the work folder: where it is, with a folder picker on the desktop, what holds it, its limit, how much is used and free, *Test*, and its usage, *When required* or *When space is available*; and *Check files after saving*.

New words go into the [glossary](../glossary.md) first: *work folder*, *Waiting for your device*, *Waiting for space*, and *move*, which today means only within a location.

## 10. Phases

Each is reviewed before the next starts. Each part is a branch of its own, with tests, merged once it's whole.

### 21. Any engine, any storage

| Part | What | Done when |
|---|---|---|
| First (done) | The gaps of section 8 in what's there now, but for torrents' unfinished files, which 21c brought: an unfinished file for each transfer alone, one transfer at a time for a file, WebDAV under a name of its own, flushing | The tests of section 11 for transfers at once pass on all four storages, and fail without the fix |
| 21a (done) | The trial of section 6; its result is written there | The table there has its answers |
| 21b (done) | Abilities, needs, routes, a job's saved files and reading back in the contracts and the manager; one set of tests every storage passes | Folder, SMB, SFTP and WebDAV pass the same tests, and `LocationInfo` says what each can |
| 21c (done) | Reading and writing anywhere on SMB and SFTP; torrents directly there, their unfinished files under names of their own, in a *Folder* too; seeding from storages | A torrent goes to SMB and SFTP and seeds from there with nothing on Naqel's disk, and survives the server being gone |
| 21d (done) | Torrents in order, to WebDAV and upload links | A torrent larger than the free space arrives on a slow WebDAV server, within its buffer, and seeds from there |
| 21e (done) | The work folder: the default, `NAQEL_WORKFOLDER`, changing it while transfers run, its limit and its test; delivery; yt-dlp on them | A playlist larger than the limit is saved whole into WebDAV; a delivery into SMB continues after a restart; a container with `/work` mounted uses it from its first start; and with the mount gone, nothing is written below it |
| 21f (done) | Room counted for each disk, waiting for space, and all of it in the UI | A full disk has transfers wait and go on, in browser tests |

After 21, every engine saves into every location, whatever room there is on Naqel's own disk, but for a video larger than the work folder may be.

### 22. Files from your device

| Part | What | Done when |
|---|---|---|
| 22a (done) | The device as a source, the API, and `Naqel.Client` | A file larger than the free space arrives identical, also after the connection was lost and the server restarted |
| 22b (done) | Dropping and choosing files and folders in the web UI, waiting for the device, choosing a file again | Browser tests: a folder into SMB, a file into WebDAV, a reload in the middle |
| 22c (done) | Files dropped on the desktop app | A dropped file is copied, on Linux by its path, on Windows sent as a browser does |

### 23. Copying and moving between locations

| Part | What | Done when |
|---|---|---|
| 23a (done) | Copies on the server, also between locations; empty folders | A copy within WebDAV moves no content through Naqel, and a server that can't is copied through it |
| 23b (done) | Moves, with the checks and the order of section 7 | Stopped at every step in tests, no file is ever missing from both places |
| 23c (done) | *Copy to…* and *Move to…* in the UI | Browser tests, for files, folders and several at once |

Moving comes last of these, as it's the only part that deletes the user's files, and builds on all the others.

### 21g. The work folder whenever there's room, last

It was part of 21e, and moved to the end, as nothing else needs it: every engine saves into every location without it, and it only makes some of that faster.

| Part | What | Done when |
|---|---|---|
| First (done) | The setting and `NAQEL_WORKFOLDERUSE`, off by default; torrents to WebDAV and upload links whole in the work folder, if they fit | A torrent that fits is downloaded in any order and saved to WebDAV; one that doesn't goes in order at once |
| Second (done) | Files to a storage that can't continue an interrupted one, collected first, if they fit | An upload to WebDAV that broke off is sent again without reading the source again |

## 11. Tests

### Whole files

These run for every storage and route, and a part isn't done before they pass on it:

- **Many at once:** dozens of transfers of known, different content into the same few names, in every write mode, started, paused, stopped and resumed at random. At the end every completed file must be exactly one of the sources, and none may be missing. The random choices are repeatable from a number the test prints.
- **Broken off at any moment:** the connection cut, the server restarted, Naqel killed, the disk full, a request given up whose writes arrive late. What's completed is whole, and what isn't doesn't look so.
- **A power cut**, with a storage for tests that forgets everything not flushed.
- **A storage that lies**, changing a byte here and there: reading back must find each.
- **Against real servers** for hours, in the soak test, with Samba, OpenSSH and WebDAV.
- Each of these is shown to fail once with the protection it's for taken out.

### Everything else

- **One set of tests for every storage** (21b): what each must do, and what each says it can. A storage that says it can do something and can't fails there. A new storage only adds its fixture.
- **Every engine with every storage:** a small table of tests with fake engines for each need, so a new route can't break a pair nobody tried.
- **A small disk:** the transfers of 21 and 22 also run in a container whose data is on a disk of 1 GB, with content larger than that. Whatever keeps more than it should fails there.
- **Real servers:** Samba, OpenSSH and WebDAV (Apache and rclone) in containers, with the tests for transfers at once too, from 21b on. A trial of the first part against them found what the servers in memory hadn't shown: Samba and Apache look whether a name is free and then rename, so files that finished in the same moment replaced each other, and Apache refuses a folder another transfer is just making. The servers in memory do the same now.
- **Interruptions** at each step of a delivery, a device's file and a move.
- **By hand, by the user:** a real NAS or Windows server, which there's none of here.

## 12. Risks

| Risk | What's done about it |
|---|---|
| Torrents directly on SMB or SFTP are too slow or fragile | The trial says they aren't (section 6); 21c's tests have the server gone, losing power and spoiling what it's written |
| Torrents in order are too slow, or stall on a rare piece | The trial says they aren't slow, also with a slow peer; the buffer's size is a setting; and it's used only where nothing else works |
| MonoTorrent believes it has pieces that never reached the storage, as the trial saw | Its cache stays off, so a piece counts only once the storage has it; a file counts as there only once its storage has all of it; and Naqel keeps the pieces that are there itself |
| A mounted share as the work folder is slow, or goes away | It's tested before it's kept, watched as locations are, and used for more than videos only if the user says so |
| Something fills Naqel's disk all the same | Room is reserved for each disk, 2 GB stay free, transfers wait, and tests run on a small disk |
| A move loses a file | The original goes last, after its copy was read back and compared; tests stop it at every step |
| Reading back and flushing make transfers slower | Measured in the first part and the trial; reading back is only for moves, torrents on network storages, and who turns it on |
| Several contracts change at once | 21b changes them with every engine, plugin and test in one branch; nothing older is kept |
| WebDAV servers differ in reading from the middle of a file | Asked of each server, and seeding from there offered only where it works |
| A media server or another program looks into `.naqel-work` in a location | It starts with a dot, as the trash does |
| A video is larger than the work folder may be | It's said before it's added where its size is known; a mounted share as the work folder has the room |

## 13. Not in this plan

- Keeping two locations in sync, or watching a folder. Following a folder is out of scope for Naqel as a whole.
- Copies on an SFTP server, until SSH.NET offers them.
- Joining a video's picture and sound without a real folder. ffmpeg needs to go back in the file it writes, for most kinds of file.
- Continuing uploads to WebDAV servers that have a way of their own for it, such as Nextcloud. It would spare starting files over there, and could follow later.
- Mounting a storage so other programs see a real folder: it needs rights a container or a user often doesn't have.
- New storages such as S3, which come with phase 14 and then fit in as they are.

## 14. Decisions

| Question | Decision |
|---|---|
| Space on Naqel's computer | Little is assumed: content passes through, and only what can't work otherwise uses a work folder, within a limit |
| The work folder | Local by default; any other disk or mounted share, set in the UI at any time or preconfigured for Docker, for Naqel to get around what protocols, engines and storages can't do |
| Moving between locations | Included, last |
| Integrity | A completed file is whole and the same as its source, before speed and space; the gaps there are today are closed first |
| Order | What's unsafe today, every engine on every storage, the device's files, copying and moving |
| Using the work folder | *When required* by default; *When space is available* is the user's choice, or `NAQEL_WORKFOLDERUSE`'s; built last, as 21g |
| Limits | The default work folder takes 10 GB at most, one the user names all that's free but 2 GB; 2 GB always stay free; both are settings |
| The originals after a move | Deleted for good, once the copy was read back and compared; a move on the server leaves none |
| Reading back what was saved | Always for moves, and for torrents on network storages; for the rest *Check files after saving*, off by default |
| A transfer from the device to a location | Its type is *Upload*, which the glossary then says too |
