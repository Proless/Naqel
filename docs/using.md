# Transfers and locations

The desktop app and a server's web UI are the same, so this is about both.

A transfer moves data from a source to a destination. Its type follows from the two:

| Type | From | To |
|---|---|---|
| Download | A link | A location |
| Upload | A location, or files on your device | A link, or from your device also a location |
| Copy, move | A location | A location, the same or another. A move deletes the originals |

## Adding a transfer

Choose *New transfer*, and say what goes where:

- **From:** paste links, one or many, drop files, or choose files, a folder, or something from a location. A link can be a web address, a `magnet:` link or a torrent file.
- **To:** a location, a folder in it, or a link, such as a WebDAV folder's.

Naqel looks at each link and shows what it found, such as a file's size, a torrent's files or a video's qualities, to choose from. The [plugins](plugins/README.md) decide which links it knows. For a link that several can take, *Resolver* under *More options* chooses one; otherwise it's the first that takes it, in the order under *Settings* › *Transfers* › *Resolvers*.

| When | Then |
|---|---|
| A file with that name is there already | *If the file exists* decides: keep both, replace it, skip it, skip it only if it's unchanged, or fail |
| You copy files between locations | *Move* instead deletes each original once its copy is checked |
| Files come from the device your browser is on | Keep the page open until they're transferred |

## While it runs

*Transfers* sorts them into those that need attention, are in progress, wait in the queue, or are completed. Pausing, quitting Naqel or losing the connection doesn't lose what's transferred: it goes on where it stopped, if the other side allows that.

*Details* shows a transfer's files, connections and errors, and sets limits and labels for it alone. *Remove from list* keeps its files; *Remove and delete files* doesn't.

## Sign in to websites

Some files are only for those who are signed in. A transfer that fails for that reason has *Sign in*; *Settings* › *Accounts* › *Websites* has it any time, with an account for each site. Sign in with:

| With | How |
|---|---|
| Firefox on this computer | Sign in to the site in Firefox, with the option to stay signed in. Naqel reads the site's cookies there, again every ten minutes while they're used. Only where Naqel runs on the computer with Firefox, as the desktop app does: Chrome, Edge and the others keep theirs from other programs on Windows |
| Cookies | For every site. Sign in in a private window, export the cookies with a browser extension as `cookies.txt` or JSON, or copy the `Cookie` header of a request, and close the window without signing out |
| User name and password | For sites that ask for them in a dialog of the browser's own, such as a NAS or a web server's folder, and those a plugin can sign in to. Not for a sign-in on a page of the site |

Naqel keeps them encrypted and sends them only to the site they're for, never on to another a link leads to. A password goes only over an encrypted connection, unless you gave the site's address with `http://`. The cookies a site renews are kept. Signing out forgets them here; Firefox stays signed in. **A site can block an account that's used a lot**, so use one you could do without.

Every transfer over HTTP uses these accounts, also one Naqel makes for a plugin, without the plugin seeing them. A plugin that signs in to sites itself, such as yt-dlp, gets them only if it says so: *Can use your website accounts* is shown before you install it.

## Locations

A location is a place Naqel saves to and reads from, set up once under *Locations*:

| Kind | What it is |
|---|---|
| Folder | On the computer Naqel runs on. In Docker, one that's mounted into the container |
| SMB | A folder in a share on a NAS or a Windows computer, without mounting it |
| SFTP | A folder on a server you reach over SSH. Compare the host key it shows with the server's own before you confirm it |
| WebDAV | A folder on Nextcloud, ownCloud or a NAS. For Nextcloud, the URL is in the *Files settings* there; make an app password for Naqel |

*Test* tries one out. One of them is the default, where transfers go unless you say otherwise.

A location can have a limit of its own for how many transfers use it at once, for a server that takes more or fewer than others, or a slow disk.

*Files in …* opens a location to look through it, and to copy, move, rename or delete files there, or save them to the device you're on. What you delete goes to the location's trash, and uses space until you empty that.

## Rules

Under *Settings* › *Transfers* › *Rules* you can say where transfers go by the type of the transfer or its files, the site or location they come from, or their labels, into folders with placeholders, such as `Videos/{channel}`. The first rule that matches counts. A transfer you give a location yourself goes there.

## Copying again

With *Skip unchanged files* as *If the file exists*, a folder copied again transfers only what's new or changed: a file with the same size and modification time is left as it is, and any other is replaced. *Skip* leaves whatever is there.

For that, a file keeps the modification time of its source, in folders and over SMB and SFTP. WebDAV can't keep it: there, a file of the same size counts as unchanged unless its source is newer. A move leaves the original of a file it skips.

## The settings

Under *Settings* › *Transfers*:

| Setting | What it does |
|---|---|
| Simultaneous transfers | How many run at once, 3 at first. The others wait |
| Simultaneous transfers per site or server | For sites and servers that turn away too many at once. Counts transfers to it as well as from it, also over a location, which can have a limit of its own |
| Connections per transfer | More can be faster with servers that limit each one |
| Speed limit | For all transfers together |
| If the file exists | What *New transfer* starts with |
| Automatically open transferred torrent files | Starts the torrent, in the same location |
| Check files after saving | Reads each file back and compares it. Slower, for storage you don't fully trust |
| User-Agent | What Naqel says it is to every site, for one that lets only browsers in |

The others are *Plugins*, *Accounts* for the websites and services you sign in to, *Appearance*, *Language* (English, Arabic and German), and *Access* on a server or *Desktop* in the desktop app.

### The work folder

Some files can't go straight to their place: a video is put together first, and some torrents go to storage that only takes whole files. That happens in the work folder, which is in Naqel's data folder unless you name another. Give it a disk with room, and a limit if the disk is also for other things. Naqel always leaves 2 GB free.

## Only in the desktop app

- Closing the window keeps Naqel in the tray, where it goes on. Quit it from there.
- Under *Settings* › *Desktop*, it can start with the system, and open `magnet:` links and torrent files.
- The switcher in the title bar goes between this computer's Naqel and your servers. Add one with its address and its password; Naqel keeps an API key, encrypted or in the system's keyring, not the password. Under *Servers…* you connect to one, or change its name, address and password, such as after it moved or got a new password.
- It can also be used with [only your servers](install.md#the-desktop-apps-first-start), without transfers on this computer. *Settings* › *Desktop* then opens the app's own settings instead of the server's. A server's files you save on this computer are saved while Naqel runs; what wasn't finished when you quit it has to be saved again.
