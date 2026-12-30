# BitTorrent

Downloads `magnet:` links and torrent files, with the files you choose, into any location, and seeds them until a ratio you set. It's an engine on [MonoTorrent](https://github.com/alanmcgovern/monotorrent).

- **What to download:** *New transfer* shows a torrent's name, its size and a tree of its files to choose from; a magnet link's once a peer has sent them, or, after 30 seconds without one, that all of it will be downloaded.
- **Where it's saved:** directly into folders and SMB and SFTP locations; file by file, through a buffer of a fixed size, into WebDAV locations and to upload links. The work folder holds whole torrents only where you use it for everything.
- **Seeding:** from where it was saved, but for upload links and servers that only read files from their start.
- **While it runs,** the transfer's details show its peers, its trackers, with why one fails, and the torrent itself.

Its settings are the ratio to seed to, the network (the port, DHT, port forwarding and local peer discovery) and the buffer's size. How to open its port for a server is in [Running a server](../../docs/server.md#torrents).
