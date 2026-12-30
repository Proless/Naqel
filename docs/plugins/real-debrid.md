# Real-Debrid

[Real-Debrid](https://real-debrid.com) fetches files from many file hosts, such as 1fichier and Rapidgator, for its own subscribers, and hands them out at full speed. Sign in to it in *Accounts*: Naqel shows a code, which you allow on Real-Debrid's page, on any device, so it never sees your password. It's a resolver: from then on, links to the hosts Real-Debrid lists go through your account by themselves, and torrents where you choose *Real-Debrid* in *New transfer*.

- **A file:** *New transfer* shows its name and size before anything is fetched. It downloads over as many connections as Real-Debrid allows for its host, and goes on where it stopped, though Real-Debrid hands out a new link each time.
- **A folder:** *New transfer* lists its files to choose from, and they're saved into a folder of its name. One that's gone doesn't keep the others from being saved; the transfer then fails, naming it. Under *Add as*, *Separate transfers* makes a transfer for each file chosen instead, into the same folder.
- **A link container:** a web link to a `.dlc`, `.ccf` or `.rsdf` file is read by Real-Debrid, and its links are downloaded as a folder's are.
- **A torrent:** a magnet link or a torrent file goes to BitTorrent unless you choose *Real-Debrid* as its resolver, or move it above BitTorrent in *Settings* › *Transfers* › *Resolvers*. *New transfer* lists the torrent's files to choose from. Real-Debrid downloads those itself, so no peer sees your address, while the transfer waits, saying how far it is; torrents it has already are there at once. Naqel then downloads the files from it, into any location, also a WebDAV one, which BitTorrent can't. The torrent is in your list at Real-Debrid meanwhile, and taken out again once the transfer is completed or removed. If Real-Debrid refuses one, the transfer's details offer *Retry with BitTorrent*.
- **A limit that's used up, or a host that's down:** the transfer waits, saying why, and is tried again by itself: every hour for a limit, after 15 minutes for a host.
- **Your account's torrents and downloads:** while you're signed in, *Real-Debrid* in the side bar lists both, *Torrents* and *Downloads*, whichever device added them, each with its status there and, in the column *Naqel*, whether it was *Added* as a transfer through Real-Debrid; *Filter* shows only those *Not added*, or *Added*. What was downloaded from a listed torrent belongs to the torrent, so it isn't under *Downloads* too. *Add to Naqel* opens *New transfer* with it, a torrent with the files you selected on Real-Debrid's site, or all of them to choose from where you haven't yet; what you added there yourself stays there, whatever becomes of the transfer. *Copy download link* copies where a download can be had directly, and *Copy magnet link* a torrent's magnet link. *Delete from Real-Debrid* deletes it from your account, after asking; a transfer goes on if Real-Debrid has its files already. Select several to add, copy or delete them together. Nothing is added or deleted by itself.
- **Several accounts:** the first is used, and the next where it can't be, such as once its limit is used up.

## Settings

In *Settings* › *Plugins* › *Real-Debrid*:

| Setting | What |
|---|---|
| Simultaneous transfers | The most that run at once through Real-Debrid, whatever their hosts; empty for Naqel's general setting |
| Remote traffic | For links to file hosts with Naqel on a server or behind a VPN, whose addresses Real-Debrid refuses otherwise; torrents went without it when tried. It counts against the account's remote traffic. Real-Debrid checks no links for such an address, so *New transfer* shows no names or sizes, and each file gets its name once it's fetched |
| Excluded domains | Links to these domains and their subdomains go through Real-Debrid only where you choose it, one per line, such as a cloud drive's you'd rather download from directly |

*Check account* shows the account's name and when Premium expires. Links that need a password at their host aren't supported.
