# Plugins

The plugins that come with Naqel. A plugin adds protocols, sites, storage kinds, engines, observers or account providers to the app, through the contracts in [`Naqel.Abstractions`](../Libraries/Naqel.Abstractions) (namespace `Naqel.Plugins`), the only part of Naqel it shares with the app; any library it uses, `Naqel.Core` included, it carries in its package.

| Plugin | What |
|---|---|
| `Naqel.Plugin.Http` | HTTP and HTTPS downloads and uploads, from `Naqel.Http`, with a User-Agent setting, which applies to the next request |
| `Naqel.Plugin.WebDav` | WebDAV, from `Naqel.WebDav`: a folder on a WebDAV server, such as Nextcloud, ownCloud or a NAS, as a kind of location, with its URL, user name and password |
| `Naqel.Plugin.Sftp` | SFTP, from `Naqel.Sftp`: a folder on an SSH server, such as a NAS, a VPS or any Linux machine, as a kind of location, signed in to with a password or a private key, the server's host key shown for you to confirm before anything is signed in with, and checked from then on |
| `Naqel.Plugin.Smb` | SMB, from `Naqel.Smb`: a folder in a share on a NAS, a Windows computer or a Samba server as a kind of location, without mounting it, with the server, the share, a user name and a password, over SMB 2 and 3. Torrents are saved and seeded there directly. It carries [SMBLibrary](https://github.com/TalAloni/SMBLibrary) under the LGPL-3.0, whose text is in its `licenses` folder |
| `Naqel.Plugin.Ntfy` | A notification to each ntfy topic you add when a transfer completes or fails, each with its URL, an access token, and a switch for each, and a test notification from its dialog |
| `Naqel.Plugin.Gotify` | A notification to each Gotify server you add when a transfer completes or fails, each with its URL, an app token, and a switch for each, and a test notification from its dialog |
| `Naqel.Plugin.Webhook` | Webhooks, as many as you add: each gets the transfers that complete or fail, as its switches say, as JSON in a POST request to its URL, with no authentication, a bearer token, basic authentication or a header of your choice, and a test from each ([what it sends](#webhooks)) |
| `Naqel.Plugin.BitTorrent` | BitTorrent, as an engine on MonoTorrent 3.0.2: `magnet:` links and `.torrent` files, these in any location, saved without their space on Naqel's own disk: directly into folder, SMB and SFTP locations, and file by file, through a buffer of a fixed size, into WebDAV ones and to upload links, or whole through the work folder where that's used whenever there's room. They're seeded from there until a ratio, but for upload links and servers that only read files from their start. Its settings are for seeding, the ratio, for the network, the port, DHT, port forwarding and local peer discovery, and for storage, the buffer's size. In *New transfer*, a torrent shows its name, size and files, a tree of its folders to choose those to download; a magnet link's once a peer has sent what it holds, within 30 seconds, or else it says that all of it will be downloaded. A transfer counts, completes and seeds by the files chosen. Its details show, as they are now, its peers (their clients, how much each has, and the speeds), its trackers (whether each works, the seeds and peers it counts, and why one fails) and the torrent (its info hash, pieces and how much of it is here) |
| `Naqel.Plugin.YtDlp` | *yt-dlp*: videos and their sound from YouTube, Vimeo and more than 1,600 other sites, all that yt-dlp knows, as an engine on [yt-dlp](https://github.com/yt-dlp/yt-dlp), which it fetches and keeps up to date itself, in a quality of your choice, a video or a whole playlist, into any location ([how](#yt-dlp)) |
| `Naqel.Plugin.RealDebrid` | *Real-Debrid*: links to the file hosts it supports, their folders and link containers, downloaded through your Real-Debrid account ([how](#real-debrid)) |

## yt-dlp

The *yt-dlp* engine runs [yt-dlp](https://github.com/yt-dlp/yt-dlp) for the links it takes. Naqel doesn't ship yt-dlp: the first look at a video in *New transfer*, the first video transfer, or *Update yt-dlp* in the plugin's settings, fetches it into the plugin's data folder (`tools/`) from its GitHub releases, with what it needs, [Deno](https://github.com/denoland/deno) for YouTube and ffmpeg from [yt-dlp's builds](https://github.com/yt-dlp/FFmpeg-Builds) to join a video's picture and sound. Each file is checked against the checksums its release publishes, and refused if it doesn't match. yt-dlp's checksums must also be signed with its project's key, which the plugin has; Deno's and ffmpeg's releases aren't signed, so for them it's the checksums alone. Together they take about 500 MB. With *Update yt-dlp automatically* on, it looks for a new yt-dlp once a day, before a transfer, as sites change often; *Update yt-dlp* gets the newest of all three at once. Its version is on the plugin's row. They run on Windows and Linux with glibc (the Docker image's), on x64 and Arm64.

| Setting | What |
|---|---|
| Excluded domains | Links to every site yt-dlp knows go to it by themselves, but not to these domains and their subdomains, one per line. It starts with cloud drives, such as drive.google.com and dropbox.com, whose links are of files of any kind |
| Additional domains | Links to these domains go to yt-dlp too, one per line, such as a site it doesn't support directly whose pages have videos; one here wins over an excluded one |
| Update yt-dlp automatically | Looks for a new yt-dlp once a day |
| *Videos* | How every video is downloaded and saved, unless a preset or a transfer says otherwise ([options](#options)) |

**Which links go to it:** those of every site yt-dlp knows, which it says itself, anew with each new version; a list of them comes with the plugin for a Naqel that doesn't have yt-dlp yet. Sites yt-dlp marks as broken, those it knows only to refuse, and plain files, such as a picture or an archive, aren't among them. For a link that looks like a web page of any other site, *New transfer* offers *Search for videos with yt-dlp*, which finds a video built into many pages; where it finds none, the page itself is downloaded. yt-dlp can also be chosen for all links of *New transfer*, as the resolver behind *More options*. Films protected against copying (DRM), such as Netflix', can't be downloaded, and yt-dlp says so.

In *New transfer*, yt-dlp looks at each link it takes as soon as it's there, and shows what it found in the link's row: the video's title, thumbnail, length and channel, and what it can download:

| Field | What it offers |
|---|---|
| Preset | How to download and save it, all at once: Naqel's own or one of yours ([presets](#presets)). The other fields start from it, and what you change wins |
| Quality | *Best*, each height the video has, with its size and a high frame rate, *Audio only*, and *Choose formats*. It starts from the plugin's setting, or the nearest the video has |
| Video format, Audio format | Every format yt-dlp lists, for *Choose formats*; the audio's for *Audio only* too |
| Save as | Original, MP4, MKV, or WebM where the video has formats that fit in one; for *Audio only*, original, M4A, MP3 or Opus |
| Subtitles | The languages the video has, any number of them, put into its file |
| Audio language | Where the video has its sound in several, such as dubbed ones on YouTube |
| Whole playlist | Where the link names a playlist besides a video: every video in it, into a folder of the playlist's name. A link to a playlist itself always downloads all of it |
| Videos | A playlist's or a channel's first 100 videos, with their lengths, all chosen at first but for those that are private or haven't begun: leave out those you don't want |
| Channel content, Maximum videos, Exclude, Published since | For [playlists and channels](#youtubes-playlists-and-channels) |
| More options | The other [options](#options), and *Start time* and *End time*, for only that part of the video, such as from `1:30` to `4:00`: ffmpeg downloads it then, which keeps to no speed limit, and it starts and ends where the video can be cut, a few seconds around |

A playlist's videos aren't looked at one by one, which would ask its site for much: its qualities are any there may be, a video without one downloads the next one below, and its subtitles are chosen by the codes of their languages. A link yt-dlp can't read says why in its row, and can be added all the same. The first look fetches the programs. A transfer's details show what it chose.

A transfer to a location on a disk of Naqel's computer downloads into a hidden folder there, `.naqel-work`, and any other into Naqel's work folder (`work` in its data folder, or one you name in the settings). Each video, once it's whole, is moved to its place on the same disk, or copied anywhere else, such as to a mounted share, WebDAV, SFTP or SMB, or to an upload link, keeping, replacing or failing on a file that's there as the transfer says. Once all is downloaded and only that copy is left, the transfer is *Finishing*; if it fails, or Naqel restarts meanwhile, the video is saved without downloading it again. The work folder's limit holds for videos too: one is downloaded once there's room for up to twice its size, a playlist's next while those before it are saved, so a playlist can be larger than the folder; one that needs more than the limit is passed over, saying so. A link that isn't a folder's (it doesn't end with `/`) takes one file, so not a playlist, nor files kept beside a video. Pausing stops yt-dlp, and resuming carries on from what it downloaded. Removing a transfer with its files deletes the videos it saved, and a playlist's folder once it's empty. Without *Whole playlist*, a link to a video in a playlist downloads only that video.

A video of a playlist that can't be had, such as a private one, doesn't keep the others from being saved: the transfer fails once they are, saying how many are missing and why, and *Retry* asks only for those. A site that says it's asked too much has the transfer wait 20 minutes, and then go on.

*Connections* is how many pieces of a stream (HLS or DASH) are downloaded at once; a video in one piece comes over one connection. The overall speed limit is shared by the videos that download; a limit that changes has yt-dlp start again where it was.

### Options

What can be said of how a video is downloaded and saved is the same in three places: under *Videos* in the plugin's settings, for every transfer; in a preset; and in *New transfer*, for one, where the rarer ones are behind *More options*. A transfer's own win over its preset's, and a preset's over the settings'.

| Option | What it does |
|---|---|
| Quality | The best, up to a height, audio only, or, in the settings, ask each time with the video's own; a preset can leave it to the settings |
| Codec | Prefers H.264, H.265, VP9 or AV1 where the video has it, even at a lower resolution |
| No HDR | Leaves out HDR, where there's a picture without it |
| Save as, Save audio as | The file type: original, MP4, MKV or WebM; for audio only, original, M4A, MP3 or Opus, taking what the site has in it before converting |
| Audio language | The language to hear, where the video has several; a preset that says none leaves it to the settings |
| Subtitles | Those languages, such as `en, de`, or `all`, where the video has them, put into the file; not the ones a site makes from the sound, which *New transfer* offers |
| File name | `{title}`, `{artist}`, `{channel}`, `{date}`, `{number}` in the playlist, `{site}` and `{id}`, with any text around them; a `/` makes a folder, such as `{channel}/{date} {title}`. What a video doesn't have is left out. A playlist's videos still go into its folder |
| Cover, Metadata, Chapters | Puts the thumbnail, the title, channel, date and description, and the chapters into the file |
| Split by chapters | Instead of one, in a folder of the video's name, such as an album's songs, where the video has chapters |
| SponsorBlock segments, Segment types | On YouTube, removes sponsors, reminders to subscribe, intros and the like, or marks them as chapters, as viewers reported them to [SponsorBlock](https://sponsor.ajay.app), which yt-dlp then asks, naming the video only in part |
| Save as separate files | Files of their own next to the video's, as media servers read them: its thumbnail, subtitles (those named, or all), description, or its metadata as JSON |
| Extra options | yt-dlp's own, for everything else, as on its command line, over as many lines as you like |

**Extra options** are any of [yt-dlp's](https://github.com/yt-dlp/yt-dlp#usage-and-options) that say how to reach a site, what to choose or what becomes of the file, such as:

```
--proxy socks5://host:1080
--sleep-interval 5 --max-sleep-interval 15   # between videos, so a site isn't asked too much
--match-filters "duration > 60 & !is_live"
--extractor-args "youtube:player_client=tv"
```

They come last, so they win over the fields. Those that could do harm are ignored, and never reach yt-dlp: what runs programs or brings in code (`--exec`, `--downloader`, `--postprocessor-args`, `--plugin-dirs`), reaches other files (`--output`, `--paths`, `--config-locations`, `--print-to-file`), signs in, for which there's *Accounts*, or lets others read what's sent (`--no-check-certificates`); so are those for what Naqel does itself, such as its limits, and any it doesn't know, also a newer yt-dlp's. *New transfer* and the transfer's details say which. *Validate options*, in the settings and in a preset, has yt-dlp check them without downloading anything. They aren't kept encrypted, and show in the transfer's details, so don't put a password there.

### Presets

A preset says all of them at once. Naqel has three:

| Preset | What it does |
|---|---|
| Music | The sound alone, as M4A, which needs no converting on YouTube, with its cover, artist and chapters, named by its title |
| Maximum compatibility | Up to 1080p in MP4, as H.264 and AAC and without HDR, where the video has it so, as every TV and phone plays |
| Archive | The best there is in MKV, with the cover, the details, the chapters and all subtitles |

Add your own under *Preset* in the plugin's settings. With *Default preset*, one is used for each transfer that chooses no other, also one added without *New transfer*.

A transfer keeps to its preset, or the settings, as they were when it started. One added with a preset that was removed before it started fails, saying so.

### YouTube's playlists and channels

Paste a link to a playlist, to a channel (`youtube.com/@name`) or to one of its tabs, or choose *Whole playlist* for a video in one. *New transfer* lists its first 100 videos with one quick look, a few requests to YouTube, and offers:

| Field | What it does |
|---|---|
| Channel content | Its videos, Shorts or live streams, any of them; its videos unless you choose others |
| Maximum videos | How many, from the top of the list, where a channel has its newest. It starts at 100 for a channel, and for a playlist of more, so none is downloaded whole by mistake; empty it for all |
| Exclude | Shorts, live streams, or videos for members only |
| Published since | Only videos from that day on, under *More options*. A channel ends at the first older one, without asking for the others |

What hasn't begun yet is left out by itself. Each goes into a folder of the playlist's or the channel's name; number them with `{number}` in the [file name](#options). A retry, or the same transfer going on, asks only for what's missing.

**Single or separate transfers:** under *Add as* in its row, a playlist or a channel is one transfer, or one for each video chosen, to pause, retry and remove by itself, with the same options and into the same folder. *Separate transfers* adds only the videos listed, the first 100, and they have no `{number}`, as a video alone isn't at a place in a list.

**Limiting requests to YouTube:** with a playlist or a channel, and from the sixth transfer within ten minutes, yt-dlp pauses 10 to 20 seconds before each video and a little between its requests, its own advice so YouTube doesn't turn you away. *Limit requests to YouTube* in the settings switches that off. Naqel's limit of transfers per site, in *Settings* › *Transfers*, counts all of YouTube's addresses as one.

Links to YouTube Music start with the preset *Music*, unless one of yours is for every transfer.

**Signing in to a site:** some videos are for members only, or for those old enough, and some sites, YouTube among them, turn away servers they take for bots. The link's row in *New transfer*, or the failed transfer, says so then, with *Sign in*, which goes on with it once you're signed in; *Accounts* has it too, as *Video sites (yt-dlp)*, an account for each site. Sign in with:

| With | How |
|---|---|
| Cookies | Those of a browser that's signed in to the site, exported by an extension as `cookies.txt` or JSON, or copied from a request's `Cookie` header. Sign in in a private window, export them there and close it without signing out, as a browser that stays open changes them ([yt-dlp's words on YouTube's](https://github.com/yt-dlp/yt-dlp/wiki/Extractors#exporting-youtube-cookies)) |
| User name and password | For about 80 sites yt-dlp can sign in to itself, such as Vimeo, not for YouTube |
| Browser on this computer | Where Naqel runs on the computer with the browser, as the desktop app does: the site's cookies are read from it, again every ten minutes while they're used. On Linux from Firefox, Chrome, Chromium, Brave, Edge, Opera and Vivaldi; on Windows only from Firefox, as the others let no other program read theirs |

Naqel keeps them encrypted. yt-dlp gets them from files only Naqel's user can read, which are deleted as soon as it's done, and sends each only to its own site, so a link that leads to another site's video works too. The cookies a site renews are kept. Signing out forgets them here; the browser stays signed in. **A site can block an account that downloads a lot**, so use one you could do without.

## Real-Debrid

[Real-Debrid](https://real-debrid.com) fetches files from many file hosts, such as 1fichier and Rapidgator, for its own subscribers, and hands them out at full speed. Sign in to it in *Accounts*: Naqel shows a code, which you allow on Real-Debrid's page, on any device, so it never sees your password. It's a resolver: from then on, links to the hosts Real-Debrid lists go through your account by themselves, and torrents where you choose *Real-Debrid* in *New transfer*.

- **A file:** *New transfer* shows its name and size before anything is fetched. It downloads over as many connections as Real-Debrid allows for its host, and goes on where it stopped, though Real-Debrid hands out a new link each time.
- **A folder:** *New transfer* lists its files to choose from, and they're saved into a folder of its name. One that's gone doesn't keep the others from being saved; the transfer then fails, naming it. Under *Add as*, *Separate transfers* makes a transfer for each file chosen instead, into the same folder.
- **A link container:** a web link to a `.dlc`, `.ccf` or `.rsdf` file is read by Real-Debrid, and its links are downloaded as a folder's are.
- **A torrent:** a magnet link or a torrent file goes to BitTorrent unless you choose *Real-Debrid* as its resolver, or move it above BitTorrent in *Settings* › *Transfers* › *Resolvers*. *New transfer* lists the torrent's files to choose from. Real-Debrid downloads those itself, so no peer sees your address, while the transfer waits, saying how far it is; torrents it has already are there at once. Naqel then downloads the files from it, into any location, also a WebDAV one, which BitTorrent can't. The torrent is in your list at Real-Debrid meanwhile, and taken out again once the transfer is completed or removed. If Real-Debrid refuses one, the transfer's details offer *Retry with BitTorrent*.
- **A limit that's used up, or a host that's down:** the transfer waits, saying why, and is tried again by itself: every hour for a limit, after 15 minutes for a host.
- **Your account's torrents and downloads:** while you're signed in, *Real-Debrid* in the side bar lists both, *Torrents* and *Downloads*, whichever device added them, each with its status there and, in the column *Naqel*, whether it was *Added* as a transfer through Real-Debrid; *Filter* shows only those *Not added*, or *Added*. What was downloaded from a listed torrent belongs to the torrent, so it isn't under *Downloads* too. *Add to Naqel* opens *New transfer* with it, a torrent with the files you selected on Real-Debrid's site, or all of them to choose from where you haven't yet; what you added there yourself stays there, whatever becomes of the transfer. *Copy download link* copies where a download can be had directly, and *Copy magnet link* a torrent's magnet link. *Delete from Real-Debrid* deletes it from your account, after asking; a transfer goes on if Real-Debrid has its files already. Select several to add, copy or delete them together. Nothing is added or deleted by itself.
- **Several accounts:** the first is used, and the next where it can't be, such as once its limit is used up.

| Setting | What |
|---|---|
| Simultaneous transfers | The most that run at once through Real-Debrid, whatever their hosts; empty for Naqel's general setting |
| Remote traffic | For links to file hosts with Naqel on a server or behind a VPN, whose addresses Real-Debrid refuses otherwise; torrents went without it when tried. It counts against the account's remote traffic. Real-Debrid checks no links for such an address, so *New transfer* shows no names or sizes, and each file gets its name once it's fetched |
| Excluded domains | Links to these domains and their subdomains go through Real-Debrid only where you choose it, one per line, such as a cloud drive's you'd rather download from directly |

*Check account* shows the account's name and when Premium expires. Links that need a password at their host aren't supported.

## Webhooks

Add webhooks on the Webhook plugin's page in the settings (*Settings* › *Plugins* › *Webhook*), each with a name, a URL, its authentication and a switch for transfers that complete and for those that fail:

| Authentication | Sent as |
|---|---|
| None | Nothing |
| Bearer token | `Authorization: Bearer <token>` |
| Basic | `Authorization: Basic <user name:password in Base64>` |
| Custom header | A header you name, such as `X-Api-Key`, with its value |

Tokens, passwords and header values are kept encrypted, as Naqel keeps every secret, and never shown again; basic authentication and tokens are for https or a trusted network. Each transfer goes to every webhook that wants it at once, as a `POST` with `Content-Type: application/json; charset=utf-8`, `User-Agent: Naqel/<version>` and `X-Naqel-Event: completed` or `failed`. A webhook that can't be reached, or answers with anything but a 2xx status, is a warning in the server's log; the others get it all the same.

The body, for a transfer that failed (`WebhookPluginTests` checks it word for word):

```json
{
  "event": "failed",
  "title": "Transfer failed",
  "message": "Große Datei.iso: The server has no such file",
  "time": "2026-12-16T12:00:00+00:00",
  "webhook": "Home Assistant",
  "transfer": {
    "id": "3f2a9c1e5b7d4e8a9c0b1d2e3f4a5b6c",
    "name": "Große Datei.iso",
    "reference": "https://example.com/files/Gro%C3%9Fe%20Datei.iso",
    "destination": "location://downloads/",
    "engine": "naqel",
    "state": "Failed",
    "error": {
      "kind": "NotFound",
      "message": "The server has no such file"
    }
  }
}
```

| Field | What |
|---|---|
| `event` | `completed` or `failed`, or `test` for a test, whose `webhook` and `transfer` are `null` |
| `title`, `message` | What a notification says, in Naqel's language: the transfer's name, and for a failure why, in English |
| `time` | When it happened, ISO 8601 |
| `webhook` | The webhook's name |
| `transfer.id` | The transfer's id in Naqel's API (`/api/v1/jobs/<id>`) |
| `transfer.name` | Its name as the web UI shows it: its one file's, or the last part of its link |
| `transfer.reference` | What it transfers: a link, or a file in a location |
| `transfer.destination` | Where it saves, such as a location's folder |
| `transfer.engine` | The engine that ran it: `naqel`, Naqel's own, for HTTP and the locations, or one a plugin brings, such as `bittorrent` |
| `transfer.state` | `Completed` or `Failed` |
| `transfer.error` | For a failure, its kind, such as `NotFound`, `Network` or `Unauthorized`, and its message; `null` for one that completed |

Letters beyond ASCII come escaped, such as `Gro\u00DFe` for `Große`, which any JSON parser reads as the same text.

*Send a test notification* in a webhook's dialog sends a test with its settings as they're typed, saved or not, with `X-Naqel-Event: test` and this body, its `time` when it's sent (`WebhookPluginTests` checks it too):

```json
{
  "event": "test",
  "title": "Test from Naqel",
  "message": "This is a test notification.",
  "time": "2026-12-16T12:00:00+00:00",
  "webhook": null,
  "transfer": null
}
```

## Installing your own

Anyone can write a plugin and install it, whatever it's called. *Settings* › *Plugins* › *Add plugin* has *Install from file* and *Install from folder*, in the desktop app and in a server's web UI alike. They take:

- the folder the plugin's project is built into, such as `bin/Debug/net10.0`, with nothing packed;
- its NuGet package, such as one you downloaded, or that package extracted into a folder;
- a ZIP file of either folder.

It's copied into Naqel's plugins folder like any other plugin, and loads at once. Installing it again, also in the same version, replaces it, so trying a change is a build and an install. It's marked *Local*, and no source updates it, nor does a new version of Naqel replace it, unless it can no longer load.

To pack one of the plugins here:

```bash
dotnet pack src/Plugins/Naqel.Plugin.Http -c Release -p:PackPlugins=true -o feed
```

A folder of packages, such as `feed`, can also be a plugin source in the app's settings, for the catalog to list.

## How the catalog finds plugins

Every plugin package has the NuGet package type `NaqelPlugin`, which the build targets of `Naqel.Abstractions` give it. The catalog asks nuget.org, and any other feed that knows package types, for that type alone, so a plugin is found whatever its id. Tags say the rest, without downloading anything: `naqel-plugin`, which finds plugins in feeds that don't know package types, `naqel-abstractions-<version>` for the contracts it's built against, and `naqel-category-<category>`. To have yours found, push its package to nuget.org.

## Who a plugin is from

A plugin runs with all of Naqel's rights, and its name says nothing about who made it, so the catalog says who offers it:

- ***Official*** are those that come with Naqel, or that Naqel's account on nuget.org owns.
- **From nuget.org**, the owners are the accounts nuget.org says own the package, and *Verified* means nuget.org keeps the start of its id for them. What a package says of itself counts for nothing.
- **From any other source** nobody checks who made what, so the source as a whole is who it's from.

A source that says it signs every package, as nuget.org does, is held to that: a package it didn't sign, or that was changed since, isn't installed. A folder, or a source that says nothing of it, has only its own word.

Before the first plugin from an owner or a source is installed, the app asks. Naqel remembers who each installed plugin is from, and offers updates from them alone: another's plugin with the same id is no update, and the app asks before it takes the place of the one installed. The catalog shows the home page and the licence, too. A source that doesn't answer within ten seconds is said, and the others are searched all the same.

## Coming with Naqel

`Bundled.targets` packs the plugins listed in it into `plugins` next to the desktop app and the server whenever they're built or published, and their first start installs them. A new plugin that should come with Naqel goes into its `BundledPlugin` items.

## Versions

Each plugin has its own version, in its project, which has nothing to do with Naqel's and is raised only when the plugin changes ([releasing](../../docs/contributing/releasing.md#versions)).

Whether a plugin works with a Naqel is decided by the plugin contracts, `Naqel.Abstractions`, alone. A plugin records the version of them it's built against, and runs on any Naqel whose contracts have the same major version and are no older. Built against 3.1, it runs with 3.1 and 3.4, but not with 3.0, which may lack something it uses, nor with 4.0. Naqel checks it in the catalog, before it installs a plugin and each time it loads one, and says so where one doesn't fit.

The contracts are all a plugin shares with Naqel. Any library it uses, `Naqel.Core` too, it carries in its own folder and loads from there, so it runs with the very version it was built and tested with, and a change inside Naqel's can't break it.

## Writing a plugin

A plugin is a .NET 10 class library with:

- a class implementing `INaqelPlugin`, whose `Register` adds what it offers to the `IPluginRegistry`: its settings (`AddSettings`, a `SettingSet` with a check of their values together if it needs one, read with `GetBoolean`, `GetNumber` and `GetLines`), in groups of their own where there are many (`AddSettingGroup`, and each setting's `Group`), such as BitTorrent's seeding and network; for something the user wants several of, such as webhooks, a kind of entry (`AddEntryKind`), whose entries it reads through `IPluginContext.Entries`; and actions the user runs from its settings or an entry's with the values typed (`AddAction`), such as a test notification. The app gives each plugin with any of them a page in its settings, a section for each group and list;
- for a service the user chooses for a link, such as one that fetches files for its subscribers, a resolver with a name (`TransferResolver`, `AddResolver`), for links, destinations or both; Naqel's own engine moves what it finds, with files to choose from, waiting and going on where it stopped,
- for a protocol or a site whose links it takes without being chosen, a resolver without a name, which says when it's asked with its `Role`: sites before protocols;
- for a kind of storage, such as a cloud drive, a `StorageKind` (`AddStorageKind`), which storage locations then use; its `Prepare` runs before a location is added, changed or tried, and throws a `SettingConfirmationException` for a value the user has to confirm first, such as a server's host key;
- in any settings with a secret, `IsAddress` on those that say which server it's for, such as its URL, host or port: Naqel then asks for the secret again when one of them changes, rather than send it to another server;
- for a protocol, an engine (`ITransferEngine`, `AddEngine`), whose transfers can have settings of their own (`JobSettings`), and which can look at a link in *New transfer* before it's added (`InspectAsync`): it runs whatever it needs, such as asking the site what it has, and answers a `PluginView`, which *New transfer* shows in the link's row: a title, a picture and facts, and blocks, each saying what it is, never how it looks, as every UI draws them its own way, on a wide screen or a phone: a text (`TextBlock`), a notice (`NoticeBlock`, info, warning or danger; worded as `<key>.title` and `<key>.text`), facts (`FactsBlock`), fields (`FieldsBlock`, only the settings and choices that fit the link, each one of its `JobSettings`) and items to choose from (`ItemsBlock`, a list or a tree of `ViewItem`s, such as a torrent's files, whose chosen leaves' ids, separated by commas, are the value of a job setting that's a `Multiple` choice with no choices, titled as that setting; only sent where they aren't all). `RefreshOn` has it look again when one of them changes; a UI leaves out a kind of block it doesn't know; an engine without it has its `JobSettings` offered as they are. Before it saves anything of a job, and once it knows what the job holds, an engine asks where that goes (`IEngineHost.PlaceAsync`, with its files' names and what else it knows, such as a video's channel), as the user can have rules for it, and saves into the answer. An engine that makes its files in a folder, as a program of its own does, does so in the transfer's work folder and has Naqel save each once it's whole, into a storage of any kind (`IEngineHost.OpenFilesAsync`, an `IJobFiles` with `WorkFolder` and `SaveAsync`); one that writes into a storage itself tells Naqel what it saved (`AddAsync`). Naqel then deletes them with the transfer and finds them where the user moves them; what else an engine has in the location, such as an unfinished file, it says itself (`FilesOfAsync`). A running transfer can show itself the same way, with more than its facts say (`IEngineJob.GetViewAsync`, for an engine whose `Capabilities.JobViews` is set), such as a torrent's peers: a view the details ask for again every two seconds while they're open, so answer from what's at hand; it's to look at, so it has no fields or items, and adds tables (`TableBlock`, a `TableColumn` of a fact's kind for each column and a `TableRow` of `TableCell`s for each row, such as a peer, with what to say while there are none) and groups (`GroupBlock`, blocks under a title, each a tab of the details beside the transfer's own);
- optionally, pages of its own in the side bar (`AddPage`, a `PluginPage` with a key, a title, an icon, whether it's live, and the service whose accounts it's about, if any), such as Real-Debrid's of the account: it responds to each `PageRequest`, what's typed, the button pressed and the rows it's for, with a `PageResponse`, a `PluginView` with buttons (`ActionsBlock`) and buttons on a table's rows (`TableBlock.Actions`, for several at once with `Selectable`), which ask first where they say what to know before (`Confirm`) or copy a text of their rows (`Copies`, `TableRow.CopyTexts`), links for *New transfer* and the resolver they're for, and what happened, in Naqel's language; it never adds transfers itself
- optionally, work of its own (`AddBackgroundWork`), such as watching a service, which starts once Naqel is ready and ends soon after its token is canceled, as the plugin is unloaded or Naqel stops; a plugin class that's `IAsyncDisposable` is disposed then, to close what it keeps open;
- optionally, prompts for the user while it works, instead of failing (`IUserPrompt`: a job's from `IEngineHost.PromptFor` or the `JobContext` its resolvers get, a sign-in's in `IAccountProvider.SignInAsync`): a `PromptRequest`, a key, a title and a `PluginView`, such as a video with a field of its qualities, whose buttons (`ActionsBlock`) are its responses, one with a `Url` opening a page instead, such as a service's sign-in page. `PromptAsync` waits for the `PromptResponse`, the button pressed, or `null` if the user declined, and what's typed (`Values`); the job awaits the response meanwhile.
- a reference to `Naqel.Abstractions`, and `<NaqelPlugin>true</NaqelPlugin>` in its project: the package's build targets then write the manifest, `plugin.json` (its id from `PackageId`, its name from `Title`, its version, description and authors, its home page from `PackageProjectUrl` and licence from `PackageLicenseExpression`, and the version of `Naqel.Abstractions` it's built against, the oldest it needs), and make `dotnet pack` pack the plugin as the catalog installs it: tagged `naqel-plugin` and `naqel-abstractions-<version>`, with the manifest at its root and every assembly it needs, except `Naqel.Abstractions`, in `plugin/`;
- optionally, what it's mostly for, `<NaqelPluginCategory>storage</NaqelPluginCategory>` in its project, by which the apps list plugins, installed (from the manifest's `category`) and in a source (from the package's tag, `naqel-category-storage`): one of [the categories](#categories). Any other fails the build; a plugin without one is listed as *Uncategorized*;
- optionally, its translations into other languages than English: `locales/<language>.json`, packed into `plugin/locales/`, ICU MessageFormat nested by name, with keys from its ids, such as `settings.<key>.title` and `.description`, a choice's `settings.<key>.choices.<value>`, `entryKinds.<kind>.title` and its settings' and actions', `settingGroups.<key>.title`, `actions.<key>.title`, `facts.<key>.title`, `engines.<name>.title`, the settings an engine's transfers choose for themselves (`ITransferEngine.JobSettings`, such as yt-dlp's quality) as `jobSettings.<key>.…`, a page's `pages.<key>.title` and `.description`, its fields as `pages.<key>.fields.<field>.…` and its buttons as `pages.<key>.actions.<action>.title`, a view's groups as `groups.<key>.title` and tables as `tables.<key>.title` and `.empty`, their columns as `tables.<key>.columns.<column>.title` and a text in one as `.values.<text>`, a prompt's `<key>.title`, its fields as `<key>.fields.<field>.…` and its buttons as `<key>.actions.<action>.title`, and `description`. Anything without a translation shows in its English.

### Categories

| `NaqelPluginCategory` | Shown as | For plugins that |
|---|---|---|
| `protocol` | Protocols | add a way to transfer, such as FTP, tus or Usenet |
| `media` | Media | get videos, music, podcasts or pictures from sites |
| `file-host` | File hosts | download from file hosts, or through a service for them |
| `storage` | Storage | add a kind of storage for locations, such as FTP or S3 |
| `search` | Search | have a page to find something to transfer |
| `automation` | Automation | add transfers by themselves, such as links another program hands over |
| `notification` | Notifications | tell the user or a service what happened |
| `integration` | Integrations | connect Naqel to another app, such as a media server or a home automation system |

A plugin has one category, the one it's mostly for: Real-Debrid also resolves torrents, but it's `file-host`. In code they're the constants of `PluginCategories`.

`Naqel.Plugin.Http`'s project shows how little a plugin takes.
