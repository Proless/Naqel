# Transfers and locations

The desktop app and a server's web UI are the same, so this is about both.

## Adding a transfer

Choose *New transfer*, and say what goes where:

- **From:** paste links, one or many, drop files, or choose files, a folder, or something from a location. A link can be a web address, a `magnet:` link or a torrent file.
- **To:** a location, a folder in it, or a link to upload to, such as a WebDAV folder's.

Naqel looks at each link and shows what it found, such as a file's size, a torrent's files or a video's qualities, to choose from. The [plugins](plugins/README.md) decide which links it knows. For a link that several can take, *Resolver* under *More options* chooses one; otherwise it's the first that takes it, in the order under *Settings* › *Transfers* › *Resolvers*.

| When | Then |
|---|---|
| A file with that name is there already | *If the file exists* decides: keep both, replace it, or fail |
| You copy files between locations | *Move* instead deletes each original once its copy is checked |
| Files come from the device your browser is on | Keep the page open until they're transferred |

## While it runs

*Transfers* sorts them into those that need attention, are in progress, wait in the queue, or are completed. Pausing, quitting Naqel or losing the connection doesn't lose what's transferred: it goes on where it stopped, if the other side allows that.

*Details* shows a transfer's files, connections and errors, and sets limits and labels for it alone. *Remove from list* keeps its files; *Remove and delete files* doesn't.

## Locations

A location is a place Naqel saves to and reads from, set up once under *Locations*:

| Kind | What it is |
|---|---|
| Folder | On the computer Naqel runs on. In Docker, one that's mounted into the container |
| SMB | A folder in a share on a NAS or a Windows computer, without mounting it |
| SFTP | A folder on a server you reach over SSH. Compare the host key it shows with the server's own before you confirm it |
| WebDAV | A folder on Nextcloud, ownCloud or a NAS. For Nextcloud, the URL is in the *Files settings* there; make an app password for Naqel |

*Test* tries one out. One of them is the default, where transfers go unless you say otherwise.

*Files in …* opens a location to look through it, and to copy, move, rename or delete files there, or save them to the device you're on. What you delete goes to the location's trash, and uses space until you empty that.

## Rules

Under *Settings* › *Transfers* › *Rules* you can say where transfers go by the type of their files, their site or their labels, into folders with placeholders, such as `Videos/{channel}`. The first rule that matches counts. A transfer you give a location yourself goes there.

## The settings

Under *Settings* › *Transfers*:

| Setting | What it does |
|---|---|
| Simultaneous transfers | How many run at once, 3 at first. The others wait |
| Simultaneous transfers per site | For sites that turn away too many at once |
| Connections per transfer | More can be faster with servers that limit each one |
| Speed limit | For all transfers together |
| If the file exists | What *New transfer* starts with |
| Automatically open downloaded torrent files | Starts the torrent, in the same location |
| Check files after saving | Reads each file back and compares it. Slower, for storage you don't fully trust |
| User-Agent | What Naqel says it is to every site, for one that lets only browsers download |

The others are *Plugins*, *Accounts* for services you sign in to, *Appearance*, *Language* (English, Arabic and German), and *Access* on a server or *Desktop* in the desktop app.

### The work folder

Some files can't go straight to their place: a video is put together first, and some torrents go to storage that only takes whole files. That happens in the work folder, which is in Naqel's data folder unless you name another. Give it a disk with room, and a limit if the disk is also for other things. Naqel always leaves 2 GB free.

## Only in the desktop app

- Closing the window keeps Naqel in the tray, where it goes on. Quit it from there.
- Under *Settings* › *Desktop*, it can start with the system, and open `magnet:` links and torrent files.
- The switcher in the title bar goes between this computer's Naqel and your servers. Add one with its address and its password; Naqel keeps an API key, not the password.
