# Videos with yt-dlp

The *yt-dlp* plugin, which comes with Naqel, downloads videos and their sound from YouTube, Vimeo and more than 1,600 other sites. Paste a link in *New transfer*, choose a quality or a [preset](#presets), and add it.

Download only what you may: a site's terms and the law where you live still apply.

- [Which links go to it](#which-links-go-to-it)
- [What New transfer offers](#what-new-transfer-offers)
- [Options](#options) and [presets](#presets)
- [Playlists and channels](#playlists-and-channels)
- [Signing in to a site](#signing-in-to-a-site)
- [Settings](#settings)

## How it works

It runs [yt-dlp](https://github.com/yt-dlp/yt-dlp) for the links it takes. Naqel doesn't ship yt-dlp: the first look at a video in *New transfer*, the first video transfer, or *Update yt-dlp* in the plugin's settings, fetches it into the plugin's data folder (`tools/`) from its GitHub releases, with what it needs, [Deno](https://github.com/denoland/deno) for YouTube and ffmpeg from [yt-dlp's builds](https://github.com/yt-dlp/FFmpeg-Builds) to join a video's picture and sound. Each file is checked against the checksums its release publishes, and refused if it doesn't match. yt-dlp's checksums must also be signed with its project's key, which the plugin has; Deno's and ffmpeg's releases aren't signed, so for them it's the checksums alone. Together they take about 500 MB. With *Update yt-dlp automatically* on, it looks for a new yt-dlp once a day, before a transfer, as sites change often; *Update yt-dlp* gets the newest of all three at once. Its version is on the plugin's row. They run on Windows and Linux with glibc (the Docker image's), on x64 and Arm64.

## Which links go to it

Those of every site yt-dlp knows, which it says itself, anew with each new version; a list of them comes with the plugin for a Naqel that doesn't have yt-dlp yet. Sites yt-dlp marks as broken, those it knows only to refuse, and plain files, such as a picture or an archive, aren't among them. For a link that looks like a web page of any other site, *New transfer* offers *Search for videos with yt-dlp*, which finds a video built into many pages; where it finds none, the page itself is downloaded. yt-dlp can also be chosen for all links of *New transfer*, as the resolver behind *More options*. Films protected against copying (DRM), such as Netflix', can't be downloaded, and yt-dlp says so.

## What *New transfer* offers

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
| Channel content, Maximum videos, Exclude, Published since | For [playlists and channels](#playlists-and-channels) |
| More options | The other [options](#options), and *Start time* and *End time*, for only that part of the video, such as from `1:30` to `4:00`: ffmpeg downloads it then, which keeps to no speed limit, and it starts and ends where the video can be cut, a few seconds around |

A playlist's videos aren't looked at one by one, which would ask its site for much: its qualities are any there may be, a video without one downloads the next one below, and its subtitles are chosen by the codes of their languages. A link yt-dlp can't read says why in its row, and can be added all the same. The first look fetches the programs. A transfer's details show what it chose.

## Where a video is saved

A transfer to a location on a disk of Naqel's computer downloads into a hidden folder there, `.naqel-work`, and any other into Naqel's work folder (`work` in its data folder, or one you name in the settings). Each video, once it's whole, is moved to its place on the same disk, or copied anywhere else, such as to a mounted share, WebDAV, SFTP or SMB, or to an upload link, keeping, replacing or failing on a file that's there as the transfer says.

Once all is downloaded and only that copy is left, the transfer is *Finishing*; if it fails, or Naqel restarts meanwhile, the video is saved without downloading it again. The work folder's limit holds for videos too: one is downloaded once there's room for up to twice its size, a playlist's next while those before it are saved, so a playlist can be larger than the folder; one that needs more than the limit is passed over, saying so.

A link that isn't a folder's (it doesn't end with `/`) takes one file, so not a playlist, nor files kept beside a video. Pausing stops yt-dlp, and resuming carries on from what it downloaded. Removing a transfer with its files deletes the videos it saved, and a playlist's folder once it's empty. Without *Whole playlist*, a link to a video in a playlist downloads only that video.

## When something can't be downloaded

A video of a playlist that can't be had, such as a private one, doesn't keep the others from being saved: the transfer fails once they are, saying how many are missing and why, and *Retry* asks only for those. A site that says it's asked too much has the transfer wait 20 minutes, and then go on.

*Connections* is how many pieces of a stream (HLS or DASH) are downloaded at once; a video in one piece comes over one connection. The overall speed limit is shared by the videos that download; a limit that changes has yt-dlp start again where it was.

## Options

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

## Presets

A preset says all of them at once. Naqel has three:

| Preset | What it does |
|---|---|
| Music | The sound alone, as M4A, which needs no converting on YouTube, with its cover, artist and chapters, named by its title |
| Maximum compatibility | Up to 1080p in MP4, as H.264 and AAC and without HDR, where the video has it so, as every TV and phone plays |
| Archive | The best there is in MKV, with the cover, the details, the chapters and all subtitles |

Add your own under *Preset* in the plugin's settings. With *Default preset*, one is used for each transfer that chooses no other, also one added without *New transfer*.

A transfer keeps to its preset, or the settings, as they were when it started. One added with a preset that was removed before it started fails, saying so.

## Playlists and channels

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

## Signing in to a site

Some videos are for members only, or for those old enough, and some sites, YouTube among them, turn away servers they take for bots. The link's row in *New transfer*, or the failed transfer, says so then, with *Sign in*, which goes on with it once you're signed in; *Accounts* has it too, as *Video sites (yt-dlp)*, an account for each site. Sign in with:

| With | How |
|---|---|
| Cookies | Those of a browser that's signed in to the site, exported by an extension as `cookies.txt` or JSON, or copied from a request's `Cookie` header. Sign in in a private window, export them there and close it without signing out, as a browser that stays open changes them ([yt-dlp's words on YouTube's](https://github.com/yt-dlp/yt-dlp/wiki/Extractors#exporting-youtube-cookies)) |
| User name and password | For about 80 sites yt-dlp can sign in to itself, such as Vimeo, not for YouTube |
| Browser on this computer | Where Naqel runs on the computer with the browser, as the desktop app does: the site's cookies are read from it, again every ten minutes while they're used. On Linux from Firefox, Chrome, Chromium, Brave, Edge, Opera and Vivaldi; on Windows only from Firefox, as the others let no other program read theirs |

Naqel keeps them encrypted. yt-dlp gets them from files only Naqel's user can read, which are deleted as soon as it's done, and sends each only to its own site, so a link that leads to another site's video works too. The cookies a site renews are kept. Signing out forgets them here; the browser stays signed in. **A site can block an account that downloads a lot**, so use one you could do without.

## Settings

In *Settings* › *Plugins* › *yt-dlp*:

| Setting | What |
|---|---|
| Excluded domains | Links to every site yt-dlp knows go to it by themselves, but not to these domains and their subdomains, one per line. It starts with cloud drives, such as drive.google.com and dropbox.com, whose links are of files of any kind |
| Additional domains | Links to these domains go to yt-dlp too, one per line, such as a site it doesn't support directly whose pages have videos; one here wins over an excluded one |
| Update yt-dlp automatically | Looks for a new yt-dlp once a day |
| *Videos* | How every video is downloaded and saved, unless a preset or a transfer says otherwise ([options](#options)) |
