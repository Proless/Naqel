# Manual testing

How to try the desktop app and the server by hand, from this repository, and what to check. The automated tests ([testing](testing.md)) cover the logic, the API and the web UI in a headless browser; what only a person can check is here: the desktop app's window, tray, notifications and system integration, real downloads and torrents on the internet, and the desktop app managing a server.

Try a change on Windows and on Linux where it touches the desktop app, and say in its pull request what you tried, where.

## What you need

- **The server:** a machine with Docker, Linux or Windows; nothing else, as the image builds everything.
- **The desktop app:** Windows 10 or 11, or a Linux desktop, with a display, and the .NET 10 SDK and Node.js 24 or later. On Linux it needs WebKitGTK (`libwebkit2gtk-4.1-0` on Debian and Ubuntu, `webkit2gtk4.1` on Fedora).
- **A browser** for the server's web UI.

Keep what you try apart from your own Naqel: the commands below use folders and a container of their own.

## The server

Build the image from the repository, and run it with a folder for downloads and BitTorrent's port:

```bash
docker build -f deploy/docker/Dockerfile -t naqel:dev .
mkdir -p ~/naqel-test/downloads && sudo chown 1654:1654 ~/naqel-test/downloads
docker run -d --name naqel-test -p 8080:8080 -p 6881:6881 -p 6881:6881/udp \
  -v naqel-test-data:/data -v ~/naqel-test/downloads:/downloads naqel:dev
```

Open `http://<host>:8080`. The server runs as user 1654, so the downloads folder must be writable by it; without `sudo`, `chmod 777 ~/naqel-test/downloads` does too. It starts without a password, which every page warns about, so setting one from the banner is the first thing to try. A password given as `-e NAQEL_PASSWORD='…'` instead is the one it starts with: *Access* changes and removes it as any other, a restart with the same value keeps the change, and a restart with another value replaces it.

- **What it says:** `docker logs naqel-test`.
- **Starting again from nothing:** `docker rm -f naqel-test && docker volume rm naqel-test-data`, and empty `~/naqel-test/downloads`.
- **Without Docker:** `dotnet run --project src/Server/Naqel.Server -- --data ./server-data --urls http://localhost:5080`, after building the web UI as for the desktop app below ([development](development.md#the-server)).

## The desktop app

Build the web UI, then start the app on a data folder of its own:

```bash
(cd src/Server/Naqel.Web && npm ci && npm run build)
dotnet run --project src/Desktop/Naqel.Desktop -- --data ~/naqel-test/desktop
```

On Windows, in PowerShell:

```powershell
Push-Location src/Server/Naqel.Web; npm ci; npm run build; Pop-Location
dotnet run --project src/Desktop/Naqel.Desktop -- --data $HOME\naqel-test\desktop
```

Without `--data` it uses your real Naqel's data, in `%LOCALAPPDATA%\Naqel` on Windows and `~/.local/share/Naqel` on Linux. Either way its first start makes your Downloads folder the `downloads` location, so what you download there lands in your real Downloads folder.

- **What it says:** what it writes goes to the terminal it was started from.
- **Starting again from nothing:** quit it from the tray, and delete the data folder.
- **A blank window on Linux** with some NVIDIA drivers: start it with `WEBKIT_DISABLE_DMABUF_RENDERER=1`.

## What to check

Each check says where it applies: **both**, the **desktop** app, or the **server**. The web UI is the same in both, so what's checked in one mostly holds for the other; try the desktop app on its own first, then managing the server from it.

Links to try with:

- **A plain download:** a test file such as `https://proof.ovh.net/files/10Mb.dat`, or `100Mb.dat` for one slow enough to pause.
- **A torrent:** a Linux distribution's, which are legal and well seeded: its `.torrent` link, such as those on [releases.ubuntu.com](https://releases.ubuntu.com), or its magnet link.

### The first start (both)

| Do | Expect |
|---|---|
| Open *Settings* › *Plugins* | HTTP, BitTorrent, WebDAV, SFTP, SMB, ntfy, Gotify, Webhook, yt-dlp and Real-Debrid, all loaded and switched on |
| Open *Locations* | `downloads`, marked *Default*: your Downloads folder on the desktop, `/downloads` on the server |
| Look at the side bar | *Transfers*, with a count, *Locations* with a plus for a new one and each location set in below it, and at the foot *Settings*, *About*, whether it's connected, and the switch between light and dark |
| Open *Transfers* before adding anything | *No transfers yet*, the bar a new transfer starts from, and what a download, an upload, a copy and a move go from and to; a phone has *New transfer* above the bar at the bottom instead |
| Open *Settings* › *About* | The version, *The desktop app, on this computer* or *A Naqel Server*, the links, and the libraries with their licences |

### Downloading over HTTP (both)

| Do | Expect |
|---|---|
| Paste the plain download into *From* at the top, and press *Add transfer* | *New transfer* opens in the bar's place with the file as a row, its name, *Download* and its site, beside where it goes; added, it closes, and the transfer shows at once under *In progress*, goes through Preparing and Transferring with its speed and time left, and moves to *Completed* with a toast; the file is in the downloads folder |
| Open the details of a big one while it runs (click its row) | Beside the list, or over it in a window below 1280px: how far it is, each of its parts, its link, destination and times; the list stays in use beside it, and Escape closes it |
| Let a few big ones run together | The heading of *In progress* has their speed together and a graph of the last five minutes, still there after a reload; with more than five, each has one line |
| Set the *Speed limit* in that heading, then *Pause all*, and *Resume all* under *Queue* | The speed follows within a few seconds; nothing queued starts in their place, and all go on where they were |
| Add the slow one, pause it, resume it | It stops and continues where it was, not from the start |
| Set its speed limit in the details while it runs | Its speed follows within a few seconds |
| Remove a completed one with *Also delete* | The row goes, and so does its file |
| Pause a download halfway and remove it without *Also delete* | Nothing of it is left in the downloads folder, no `.naqel-part` either |
| Add the slow one twice with *If the file exists* set to *Replace*, both into one location | The second stays in the queue, saying that another transfer is saving that file, and starts by itself once the first is done; one whole file is there at the end |
| Add a link that doesn't exist, such as `https://example.com/nothing.bin` | It fails, saying why, with a toast that stays until it's closed |
| Add several links of one site that don't exist, then open *New transfer* | One toast counts those that failed; it goes while *New transfer* is open, and is back once it's closed. Under *Needs attention* they're one row, which lists them and tries them all again |

### BitTorrent (both)

| Do | Expect |
|---|---|
| Add a magnet link with *New transfer* | It's a BitTorrent transfer, in *Transfers* with the others: the torrent's facts in its row (seeds, peers, ratio) and all of them in its details, with engine *BitTorrent*; BitTorrent's row in *Settings* › *Plugins* shows its port and DHT nodes |
| Paste a magnet link of a torrent of several files, such as a distribution's set of images or an album under a free licence, in *New transfer* | After a few seconds its row shows its name, size and files in their folders, all selected; leave some out, and the size follows. Added, only those download, the transfer's size and its files are theirs, and it seeds and completes once they're done. A magnet link no peer answers for says its files aren't known yet |
| Wait for it to finish | It seeds until it has uploaded as much as it downloaded, then completes; for a quicker test set *Seeding ratio* to 0 in *Settings* › *Plugins* › *BitTorrent* |
| Open a running torrent's details | Beside *Overview*, the tabs *Peers*, *Trackers* and *Torrent*: the peers connected now, with their clients, how much each has and the speeds, changing every two seconds while it's open; the trackers, *Working* once one answered, with the seeds and peers it counts, or why one fails; the torrent's info hash, pieces and how much of it is here. On a phone, each peer is a block of its values; in Arabic, the tabs and columns run right to left, the addresses still read left to right |
| Add the distribution's `.torrent` link (over HTTP) | The `.torrent` file downloads on *Direct*, then a torrent starts on *BitTorrent*; the download's details say *Continued as* the torrent, and the torrent's *Continues* the download; the `.torrent` file stays |
| Turn off *Automatically open downloaded torrent files* in *Settings* › *Transfers*, and add another `.torrent` link | Only the file downloads |
| Pause a torrent, quit Naqel (or restart the container), start it again, resume | It continues where it was, not from the start |
| Add a torrent of several gigabytes with an SMB or SFTP location under *To*, restart that server while it downloads, and once more while it seeds | It goes on by itself, after a moment in the queue if the server is gone for more than a minute, and doesn't start over. While it seeds, its details say that its files can't be reached until the server is back. In the location its files are there one by one, each once it's whole, and Naqel's own disk doesn't fill |
| Add a torrent of several gigabytes with a WebDAV location under *To*, restart that server while it downloads, and once more while it seeds | Its files are saved one after another, in the torrent's order, and Naqel's own disk never holds more of it than *Buffer size* in *Settings* › *Plugins* › *BitTorrent* (512 MB). The file being uploaded as the server stopped is uploaded again from its start, and downloaded again where it's larger than half the buffer; those saved before stay. It seeds from the server, also what's saved while the rest still downloads |
| Add a torrent with an upload link under *To* | Each of its files is uploaded to the link, and it completes without seeding |
| On the server, with port 6881 published | Peers connect to it as well as from it; a torrent finds peers faster |

### Files from your device (both)

| Do | Expect |
|---|---|
| Drop a folder and a large file on the bar at the top of *Transfers*, and add them to a location | *New transfer* shows both with their sizes, as an *Upload* from *Your device*, and says to keep the page open. They arrive with the same content, the folder in one of its name |
| Do it with a file larger than the free space on the server's own disk, to an SMB or WebDAV location | It arrives, and the server's data folder doesn't grow |
| Switch off the device's network for ten seconds, and for two minutes | It goes on by itself; after a minute it says *Waiting for your device*, and goes on once the network is back |
| Reload the page while it's transferring | The browser asks first. The transfer waits, and offers *Choose the file again*: another file is refused, and with the same it goes on where it was |
| Restart the server while it's transferring | It goes on by itself, the page still open |
| Open the page through the reverse proxy you use, and send a large file | It arrives |

### File hosts through Real-Debrid (both)

This needs a Real-Debrid account, best a premium one, and a link to a file at a host it supports, such as one you uploaded yourself.

| Do | Expect |
|---|---|
| In *Settings* › *Accounts*, press *Sign in* for Real-Debrid | A prompt with a code, whose *Open page* opens Real-Debrid with it filled in. Once you allow it there, the prompt closes by itself within seconds, and the account is listed by its user name. Put aside with *Later*, the prompt opens again with *Sign in* |
| In *Settings* › *Plugins* › *Real-Debrid*, press *Check account* | It shows the account's name and when Premium expires |
| Paste a file host's link into *New transfer* | The file's name and size, resolver *Real-Debrid*, with *Direct* to choose instead. On a server, Real-Debrid refuses the address instead, saying to turn on *Remote traffic*; with that on the row shows only the link, which can be added |
| Add it | It downloads from Real-Debrid under the file's own name, over several connections. Pausing and resuming it, also after a restart, goes on where it was |
| Paste a folder's link into *New transfer*, and leave some files out | Its files with their sizes, and only those chosen are saved, in a folder of its name |
| Do it again with *Add as* › *Separate transfers* | A transfer for each file chosen, all through Real-Debrid, saved into that folder too |
| Add a link whose file is gone | It fails, saying the file is no longer available on its host |
| Set *Simultaneous transfers* to 1 and add two links | One runs, the other is queued, while a transfer from elsewhere starts beside them |
| Paste a magnet link of a torrent under a free licence, such as a distribution's, into *New transfer*, and choose *Real-Debrid* in its row | Its files, to choose from; nothing stays in the list at real-debrid.com while you only look. Added, the transfer waits, saying *Downloading on Real-Debrid* and how far, unless Real-Debrid has it already, then downloads; its details say resolver *Real-Debrid*, engine *Direct*. Once completed, the torrent is gone from the list at real-debrid.com |
| Under *Choose files* › *Files from this device…*, pick a `.torrent` file of the device the browser is on; do it again by dropping one on the bar | Its row in *New transfer* shows its name and files, for BitTorrent and for Real-Debrid |
| Restart Naqel while a torrent waits for Real-Debrid | It goes on waiting, and isn't added there twice |
| Sign out of Real-Debrid, and choose it for a magnet link | Its row says to sign in, with *Sign in*, and shows the files after |
| In a failed transfer's details, press *Retry with BitTorrent* | It starts over with BitTorrent |
| In *Settings* › *Transfers* › *Resolvers*, move *Real-Debrid* above *BitTorrent*, and paste a magnet link | It goes to Real-Debrid with *Automatic* |
| Add a torrent on Real-Debrid's site, select some of its files there, and open *Real-Debrid* in Naqel's side bar | It's listed under *Torrents* within half a minute, *Ready* or how far it is; what was downloaded from it isn't also under *Downloads*. *Add to Naqel* opens *New transfer* with the files selected there; once added, its *Naqel* column says *Added*, and once completed the torrent is still at real-debrid.com |
| Open a link to a file on Real-Debrid's site, and look at the page again | It's listed under *Downloads* |
| Select several of a list, and press *Delete from Real-Debrid* | It asks, naming them, and they're gone from the page and from real-debrid.com, a torrent with its files from *Downloads* too. A transfer of one that was ready goes on |
| Remove the transfer of something in the account | It's *Not added* again |
| Copy a download's link and a torrent's magnet link from their rows' menus | The browser downloads the file from the first; the second is the torrent's, by its hash |
| Open a file of a listed torrent on Real-Debrid's site, twice | It isn't under *Downloads*, as it's the torrent's; once the torrent is deleted there, it is, once |
| Add a torrent that's in the account by its magnet link, and choose *BitTorrent* for it | It stays *Not added*, as that transfer doesn't go through Real-Debrid |
| Add the host's domain to *Excluded domains* | Its links go through Real-Debrid only where it's chosen |
| Sign out | Its links no longer go through Real-Debrid, and its page is gone from the side bar |

### Videos with yt-dlp (both)

| Do | Expect |
|---|---|
| Paste a YouTube link, such as `https://www.youtube.com/watch?v=jNQXAC9IVRw`, into *From* at the top, and add it once *New transfer* shows the video | A transfer on engine *yt-dlp*: Preparing while yt-dlp, Deno and ffmpeg are fetched the first time (about 500 MB, a minute or more), then Transferring with its speed, and it completes with the video in the downloads folder, named after its title. yt-dlp's row in *Plugins* shows its version |
| In *Settings* › *Plugins* › *yt-dlp*, set *Quality* to *Ask each time*, and add another video | A prompt shows the video, its picture and how long it is, and asks which quality, with the video's heights, *Best* and *Audio only*, each with its size; *Download* downloads it. Declining it fails the transfer, saying no quality was chosen |
| In *New transfer*, paste a YouTube link to a video with several qualities and subtitles | After a moment, its row has its thumbnail, title, length and channel, engine *yt-dlp*, and *Quality* with only the heights it has, each with its size. *Audio only* offers *Save audio as* instead of *Save as* and *Subtitles*; *Choose formats* lists its formats. Choose a height, *Save as* › *mkv* and two subtitles: the file has them, to turn on in a player, and the transfer's details show what was chosen |
| Paste several links at once, a video's, a file's and a video's that's private or gone | A row for each, the videos with what they are and what to choose, the one that can't be read saying why with *Try again*. All of them can be added |
| Paste a link to a video on a less known site, such as [arte.tv](https://www.arte.tv/en/) or [media.ccc.de](https://media.ccc.de) | It goes to *yt-dlp* by itself |
| Paste a link to a file in Google Drive or Dropbox | It doesn't; choosing the engine *yt-dlp*, or adding the domain to *Additional domains*, sends it there |
| Paste a link to a web page with a video of a site yt-dlp doesn't know, such as a blog, and press *Search for videos with yt-dlp* in its row | The row becomes the video's, or says that nothing was found, and the page itself is downloaded |
| Paste a link to a web page, choose the engine *yt-dlp* and *Quality* › *Audio only* | It saves the sound only; its details show *Quality: Audio only*. With *Automatic* the same link goes to *Direct*, which downloads the page; with *BitTorrent* it isn't added, saying BitTorrent doesn't take it |
| Paste a link to a YouTube video in a short playlist (`https://www.youtube.com/watch?v=…&list=…`), and turn on *Whole playlist* in its row | The row becomes the playlist's, with how many videos it has. Every video downloads in one transfer, each listed in its details, into a folder of the playlist's name; removing it with its files deletes the folder |
| In the playlist's row, leave some of its *Videos* out | Only those chosen download, into the playlist's folder |
| In the playlist's row, choose *Add as* › *Separate transfers* | The button says how many it adds. Each video chosen is a transfer of its own, called by its title at once, saved into the playlist's folder too; with rules and *To* › *Use rules*, into that folder where they say |
| Download a video into a WebDAV, SFTP or SMB location | It's saved there; downloading it again keeps both, as `name (1).ext` |
| Download a video of some 100 MB into an SMB or SFTP location with a speed limit that has saving it take a minute, and restart Naqel once it's *Finishing* | *Finishing* counts from the start again, at that speed; after the restart it goes on where it was, and yt-dlp doesn't run again |
| In *Settings* › *Transfers*, set the work folder's limit to a little more than twice a playlist's largest video, and download the playlist into a WebDAV location with a speed limit | It's saved whole; the work folder never has more than the limit, and the next video starts once one before it is saved. With a limit smaller than one of the videos needs, the others are saved, and the transfer fails naming the space it needed |
| In *Settings* › *Transfers* › *Work folder*, type a folder that isn't there and choose *Test*, then one that is, and save it | The first says it doesn't exist and isn't saved; the second works, and shows its disk and free space. In the desktop app, *Choose a folder…* picks one |
| In *New transfer*, choose a quality whose size is more than half of what the work folder can hold, and a WebDAV location | It says how much the video may need and how much the work folder holds; with a location on a disk of the computer it doesn't |
| In *Settings* › *Transfers* › *Work folder*, choose *When space is available* under *Usage*, download a torrent and a large file into a WebDAV location, and restart that server while they're uploaded | *New transfer* doesn't say the torrent is downloaded sequentially. Both are in the work folder first, and are uploaded again from there, the file also with its source gone. Once they're saved, and the torrent isn't shared from there, the work folder is empty |
| Download files into a location on a nearly full disk, more than fit | Those that fit are saved; the others wait, saying how much space they need, and start within 30 seconds of files being deleted |
| On a server whose location is on another disk than its data folder, download a large video there | Meanwhile the location has a folder `.naqel-work`, which Naqel's own file browser doesn't show and which is gone afterwards; the video is there as soon as it's joined, without *Finishing* |
| Turn the storage's server off while a video is saved there, and on again later | The transfer waits or fails, saying why; retried, it only saves the video, without downloading it |
| Pause a video halfway and resume it; remove a completed one with *Also delete* | It continues where it was; the file goes, after a restart too |
| Download a playlist that has a private or deleted video | The others are saved as each finishes; then the transfer fails, saying how many of how many are missing and why. *Retry* asks only for those |
| Set the overall speed limit while two videos download | Each goes on, after a moment, at half of it, and the one left at all of it |
| In *New transfer*, choose the preset *Music* for a video, then *Archive* | *Quality* becomes *Audio only*, saved as M4A; then the best, as MKV with the video's subtitles, without the site being asked again. Downloaded, a player shows the cover, the title and the chapters |
| In yt-dlp's settings, add a preset with the file name `{channel}/{date} {title}` and, for YouTube, *SponsorBlock segments* › *Remove*, and download a video of a channel with sponsors with it | The file is in a folder of the channel's name, named by its date and title, and the sponsors' parts are gone |
| In *New transfer*, *Start time* `1:00` and *End time* `1:30` | Half a minute is saved, more or less a few seconds |
| In yt-dlp's settings, under *Videos*, switch on *Cover* and type `--retries 5 --exec "touch /tmp/x"` into *Extra options*, press *Validate options*, and save | It says that yt-dlp takes them, but for `--exec`. *New transfer* starts from them, with *Extra options* behind *More options*, where changing them is for that transfer only; its details name the option left out, and there's no `/tmp/x` |
| Download a video with chapters with *Split by chapters*, and another with *Save as separate files* › *Subtitles* | A folder of the video's name with a file for each; the video with its subtitles as files next to it |
| Paste a link to a YouTube channel | Its newest 100 videos, with *Channel content*, *Maximum videos* 100 and *Exclude*. With *Maximum videos* 3 it downloads three, with a pause between them, into a folder of the channel's name |
| On a server YouTube turns away, or with a video for members only, paste its link into *New transfer* | Its row says that it wants a sign-in, with *Sign in*, whose prompt names the site. With the cookies of an account you could do without, exported as it says, the row becomes the video's, and it downloads. The same from a failed transfer's *Sign in and retry* |
| Sign in to *Video sites (yt-dlp)* in *Settings* › *Accounts* with cookies of another site, or with a user name and password for youtube.com | It asks again, saying that none of the cookies are for the site, or that yt-dlp takes no password there |
| In the desktop app, with Firefox signed in to a site, sign in with *Browser on this computer* | The site's videos for members download; after signing out in Firefox, and ten minutes, they no longer do |
| Press *Update yt-dlp* in yt-dlp's settings | It says the version that's ready |
| Add `not a domain` to *Excluded domains* and save | It's refused, saying it isn't a domain |

### Files, locations and plugins (both)

| Do | Expect |
|---|---|
| In *Locations*, add one of kind *WebDAV* with a Nextcloud folder's URL (*Settings* › *WebDAV* in Nextcloud's Files), your user name and an app password, then browse it under *Choose files* › *From a location…*, and copy a file there | The folder's files and folders show; the copy lands in Nextcloud. A wrong password says the server refused the user name or password |
| Copy a large file, and a folder with an empty folder in it, from one folder of the WebDAV location to another, and the same within an SMB location | The copy takes about as long as the server's disk does, while hardly anything passes the computer Naqel runs on; the empty folder is there too |
| Among a location's files, *Move to…* a folder with a large file, an empty folder and a few small files to a location on another server or disk, and restart Naqel in the middle | A transfer of type *Move*, which goes on after the restart, reads each copy back before its original goes, and at the end the folder is whole in the new place and gone from the old. *Remove* from the list has no option to delete files |
| The same to another folder of the same share or disk | It takes a moment, however large the folder is |
| Among a location's files, *Save to this device* a large file and a folder with a few gigabytes in it, and among the browser's downloads pause each and resume it; do it again with the server restarted in between | The browser says how large each is from the start and goes on where it was. The folder is a ZIP file that opens with the system's own tool and the usual ones, with everything in it, also empty folders and names in Arabic |
| Select several files and folders and choose *Save to this device* | One ZIP file named after the folder they're in, with only those; on the desktop, a transfer for each into the folder picked |
| *Save to this device* a file, pause it in the browser, replace the file on the server with another, and resume | The browser begins anew or says that it failed; it never joins the two |
| Among a location's files, *Move to…* a folder of which a transfer that isn't completed uses a file | The dialog names that transfer, and *Move here* is disabled until it's completed or removed |
| The same through *New transfer*, with *Move* | The move fails, naming that transfer, and nothing has moved. After removing the other transfer, *Retry* moves it |
| Move the folder of a torrent that seeds to an SMB or SFTP location | The torrent seeds on from there, and its details have the new place |
| In *Locations*, *Edit* the WebDAV location from its row's menu, change its name and its folder and leave the password empty | It's called the new name everywhere, its link and kind stay; the new folder shows in its row, and browsing it still signs in with the password kept |
| *Test* a location from its row's menu, then in *New location* type a folder that is a file, such as `/etc/hostname` on the server, and press *Test* | The first says it works, having written and deleted a file; the second that it can be read but not written, and nothing is added |
| Open *Locations* | Each available folder location says how much room its disk has, such as *120 GB free of 500 GB*; a WebDAV location its quota, where the server says one, and an SFTP or SMB location its server's disk |
| Add a location in a folder a network share is mounted in, typing a short name of your own, then unmount the share and add a transfer to it; mount it again | The link has the short name; the location says *Not mounted* and the transfer *Waiting for …*, nothing is saved in the folder below, and the transfer goes on by itself within half a minute of the share's return |
| In *Locations*, add one of kind *SFTP* with an SSH server you can reach (a NAS, a VPS or `localhost`), your user name and password, and an empty *Host key*; test it, then *Edit* it, paste a private key (`~/.ssh/id_ed25519`) and save | It's added with the server's host key fingerprint filled in, as `ssh-keygen -l -f /etc/ssh/ssh_host_ed25519_key.pub` on the server shows it; the test writes and deletes a file; it says how much room the server's disk has; after the edit it still works |
| In *Locations*, add one of kind *SMB* with a share of a NAS or a Windows computer, a folder in it that isn't there yet, your user name and password; test it, download a big file into it and pause and resume that, then restart the server while it runs | The test writes and deletes a file; the row says `//<server>/<share> (SMB)` and the room on its disk; the download makes the folder, goes on from where it was each time, and the file is whole. A wrong password and a share that isn't there each say so |
| In *Settings* › *Plugins*, open *ntfy* and *Add ntfy topic* twice, with *URL* `https://ntfy.sh/<a name of your own>` and another name, the second with *When a transfer completes* off; subscribe to both in the ntfy app or at their addresses, then download a small file and one that fails, such as a link that doesn't exist | The first topic gets a notification for each: *Transfer completed* with the file's name, and *Transfer failed* with the reason; the second only the failure. *Send a test notification* in a topic's dialog sends one with what's typed, before it's added; a topic left out (`https://ntfy.sh/`) isn't added, and says why. *Gotify* works the same with *Add Gotify server* and an app token |
| In *Settings* › *Plugins*, open *Webhook* and *Add Webhook* twice: one to a request inspector of your own, such as a local `nc -l 8099` or a request bin, with *Bearer token*, and one with *Custom header* `X-Api-Key`; then download a small file | Each field shows only for its authentication; each webhook gets the JSON from [the plugins' README](../../src/Plugins/README.md#webhooks), with `Authorization: Bearer …` or `X-Api-Key`, `User-Agent: Naqel/<version>` and `X-Naqel-Event`. An `ftp:` URL is refused when saving; editing keeps the token unless one is typed. *Send a test notification* in a webhook's dialog sends `"event": "test"` with what's typed and the saved token |
| In *Settings* › *Plugins* › *BitTorrent*, change *Seeding ratio* and *Port*, then *Save settings* | The settings are in *Seeding* and *Network*, saved together from the end of the last. They apply at once, without a restart: BitTorrent's row in *Plugins* shows the new port, and a torrent that's seeding goes on |
| Choose *New location…* under *To*, in the bar or in *New transfer* | The new location's dialog opens; once added, *To* has it |
| In *New transfer*, choose a location under *To*, type `a/b` in *Folder* and add a link; then add another with the folder button beside it | The first is saved in `a/b`, made for it; the dialog opens the location's folders, has `a/b` under *Recent*, and takes a new folder's name. In *Settings* › *Transfers*, a folder beside *Default location* is where *New transfer* starts |
| In *Settings* › *Transfers*, add a rule for *Videos* from `youtube.com` into `videos/{channel}`, and one for the label `work` into `work/{type}`; then add a video, a file labeled `work`, and one with neither, all with *To* left at *Use rules* | The video lands in `videos/<its channel>`, the labeled file in `work/Documents` or what it is, the other in the default location; their details say *Use rules*. With a location chosen in *New transfer*, the rules don't count |
| In *Locations*, choose a location, whose files open: rename a folder a completed transfer saved to, move a file into another folder, delete one and press *Undo*, delete it again and restore it from *Trash* | Each shows at once; the transfer's details say where its files are now, and *Remove and delete files* still deletes them. On a WebDAV, an SFTP and an SMB location the same works |
| With a torrent seeding, rename its folder among its location's files, then restart Naqel | It seeds on, before and after. Deleting the folder is refused until the transfer is paused or removed |
| While a transfer runs, rename the folder it saves to | It's refused, naming the transfer |
| Paste a hundred links or more into *New transfer*, one of them not a link any site can have, such as `https://a*b/x`, and add them; paste them again, and press *Cancel* right after *Add* | They're all there at once, in their order, and the one stays in *New transfer*, saying why. Cancelled before they were added, none is; New opened again adds as before |
| Choose a file and a folder of a location under *Choose files* › *From a location…*, paste a link too, and send them all to another location | Two copies and a download, each saying which it is, with how much the files are together where all sizes are known; the folder goes into one of its name. In the list they can be filtered by type and location; the free space beside the location in the side bar follows within five minutes |
| Download the same link into the same location twice, then again with *If the file exists* set to *Replace* in *New transfer*, and once more after choosing *Fail the transfer* in *Settings* › *Transfers* | The second is saved beside the first, as `name (1).ext`; the third replaces the first; the fourth fails, saying the file is there, and *New transfer* starts from the setting. Each transfer's details say what it does. Removing the second with its files deletes `name (1).ext` only |
| Turn on *Check files after saving* in *Settings* › *Transfers*, and download a file of a few gigabytes into a location, once a folder and once a network share | After it's transferred it's *Checking*, with the progress starting anew, about as long as saving took, and then completes. Paused while it's checked and resumed, it checks again without downloading again |
| Paste a link, then go to *Settings* and back before adding it; then press *Cancel* | *New transfer* is as it was, with the link and what was chosen; cancelled, it starts empty the next time |
| On the desktop, choose files under *Choose files* › *Files from this computer…* or a folder under *Folder from this computer…*, or save links to *Folder on this computer…* under *To* | The system's file and folder pickers open, and the transfer uses what was picked; removed with *Also delete*, what it saved is gone from the folder, and the files picked stay |
| Drop a file and a folder from the file manager on the desktop app's window, once with this computer shown and once with a server | *New transfer* opens with both, the folder as a folder. On Linux, with this computer shown, they're a *Copy* from their path; otherwise an *Upload* from *Your device*. They arrive whole, the folder in one of its name; quit the app while one is sent to a server, and it waits there under *Needs attention* |
| Remove BitTorrent in *Settings* › *Plugins*, then add a magnet link | It's refused, with *Find a plugin for magnet links*, which opens the catalog searched for it; install BitTorrent from there and add the link again |
| Turn a plugin off and on in *Settings* › *Plugins* | It's off at once, and on again at once, without a restart |

### Settings, access and the look (both, access on the server)

| Do | Expect |
|---|---|
| Open *Settings*, choose each page in its menu, and make the window narrow | Each page has its own address, such as `/settings/appearance`, and the back button returns to the one before; below 1024px the menu is a page of its own, which each page's arrow leads back to |
| Change *Simultaneous transfers* to 1 and add three downloads | One runs, two wait in the queue |
| Choose *Show all* below a group, or a group's name above it, select one with its box and another with Shift held, then pause and remove them | A table of all of the group's; all between the two are selected, and what's done with them is where the heading was, also after scrolling; none of the others that wait starts in their place while they're paused together |
| Set a speed limit | The total speed stays under it |
| On the server, before anything else: *Set password* in the banner, typing a few passwords first | Under the field, how strong each looks, from weak to strong; any is taken. The banner goes; another browser has to sign in |
| On the server, in *Settings* › *Access*: change the password, make an API key, remove it | Each works at once; changing needs the current password, and signing in elsewhere needs the new one; a key is shown once, and a removed one stops working |
| Switch to dark at the side bar's foot, and make the window narrow (or open the server on a phone) | Light and dark both read well, and in the desktop app the title bar changes with the page; below 1024px the sections are a bar at the bottom, and nothing scrolls sideways |
| Go through *Transfers*, a transfer's details and a page of *Settings* with Tab, Enter and Escape alone | What has the focus is always seen, and everything can be reached; a dialog keeps the focus until it's closed, then it's back where it was |
| In *Settings* › *Language*, choose Deutsch, and make the window narrow | Everything is in German, and the long words wrap rather than scroll sideways |
| In *Settings* › *Language*, choose العربية, then open a transfer's details | Everything is in Arabic and mirrored: the side bar on the right, the details opening on the left, progress filling from the right; links and paths read as they're written, such as `location://downloads/` |

### The desktop app's own (desktop)

| Do | Expect |
|---|---|
| Drag the window by its title bar, maximize it, snap it (Windows), double-click the title bar | It moves, maximizes and snaps as other windows do |
| Close the window | Naqel stays in the tray; its menu has *Show Naqel*, *Pause all*, *Resume all* and *Quit* |
| Let a download finish while the window is hidden or behind another | A notification from the system says so |
| Start a second Naqel with a link: `dotnet run --project src/Desktop/Naqel.Desktop -- --data ~/naqel-test/desktop https://proof.ovh.net/files/10Mb.dat` | No second window: the first comes forward with the link in *New transfer* |
| In *Settings* › *Desktop*, turn on *Open magnet links and torrent files with Naqel*, then click a magnet link in a browser, or open a `.torrent` file | Naqel opens with it in *New transfer* |
| Turn on *Start with the system*, then sign out and in | Naqel starts in the tray |

### The desktop app managing the server (desktop and server)

| Do | Expect |
|---|---|
| In the title bar, open *This computer ▾* › *Servers…*, and add the server's address (`http://<host>:8080`) with its password | The window shows the server's web UI, signed in; the switcher says the server's name; the password isn't kept, only a key the app made there |
| Add a download there | It runs on the server, into its `/downloads` |
| Hide the window and let it finish | The notification comes from the server's download, with the server's name |
| Use the tray's *Pause all* | It pauses the server's transfers, as the server is shown |
| Click a magnet link while the server is shown | It opens in the server's *New transfer* |
| Select a large file and a folder in one of the server's locations, choose *Save to this device*, and pick a folder | The system's dialog names the server. The page says they're being saved, and *Show transfers on this computer* switches to them: one transfer for the file and one for the folder, which has its files as they are, not a ZIP file |
| Quit Naqel while the large file is on its way, and start it again; then restart the server while it is | It goes on where it was by itself after the first, and after the second too, or with *Retry* where the server was away for longer; the file is the same as the server's |
| Switch back to *This computer* | This computer's transfers, as they were |
| Change the server's password in its *Settings* › *Access*, then open it again from the switcher | The app's key still works, as changing the password keeps the keys; *Servers…* › *Remove* removes the server, and its key there |

## When something's wrong

Note what you did, what you expected and what happened, the version from *Settings* › *About*, the system (Windows or which Linux), and what the terminal or `docker logs` said; a screenshot helps. Report it in the repository's [issues](https://github.com/Proless/Naqel/issues), or fix it in a pull request with a test that fails without the fix ([contributing](../../CONTRIBUTING.md)).
