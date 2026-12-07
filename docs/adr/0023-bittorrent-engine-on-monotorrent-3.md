# 0023. The BitTorrent engine: MonoTorrent 3.0, folder locations only, seeding to a ratio of 1

- **Status:** Accepted
- **Date:** 2026-12-07
- **Requirements:** FR-ENG-01, FR-ENG-03, FR-ENG-04, FR-ENG-05

## Context

[ADR-0014](0014-monotorrent-as-first-external-engine.md) chose MonoTorrent for BitTorrent. Building it in phase 10 needs more decided: which version, where a torrent's files may go, when a finished torrent stops seeding, and which of BitTorrent's network features are on.

What was found, from the packages themselves:

- **Versions:** 3.0.2 is the last stable release (August 2024), built for .NET Framework 4.7.2, .NET Standard 2.0 and 2.1, and .NET Core 3.0 to .NET 6, which runs on .NET 10. 3.9.0, built for .NET 8, is an alpha (June 2026), marked unstable. Both are MIT-licensed, fully managed, and so the same on Windows and Linux.
- **Fit with `ITransferEngine`:** limits for the engine (`EngineSettings`) and for each torrent (`TorrentSettings`), start, pause, stop and hash checks on `TorrentManager`, events for its state, pieces and peers, and the metadata of magnet links fetched (`WaitForMetadataAsync`) and kept. It keeps its own fast-resume data and magnet metadata in folders it's given.
- **Where files go:** BitTorrent writes pieces at any offset, in any order, and reads them back to check them and to seed. MonoTorrent's writer can be replaced (`Factories.WithPieceWriterCreator`), but Naqel's storages read a file as a source and write it as a target, not both at random; only a folder on disk gives that.

## Decision

- **MonoTorrent 3.0.2,** the stable release, until a newer one is stable.
- **A plugin that comes with Naqel,** `Naqel.BitTorrent.Plugin` in `src/Plugins`, installed on the first start like HTTP ([ADR-0022](0022-preinstalled-plugins-and-first-start-defaults.md)). It claims `magnet:` links and `.torrent` files, and keeps MonoTorrent's fast-resume data and magnet metadata in its data folder.
- **Folder locations only:** a torrent saves straight into a folder location, or a folder of the computer on the desktop, including a network share the system has mounted. A torrent added to another kind of location is refused at once, saying why.
- **Seeding to a ratio of 1:** a finished torrent seeds until it has uploaded as much as it downloaded, then completes. The ratio is a setting of the plugin; a torrent's own can come later.
- **DHT, port forwarding and local peer discovery on,** each a setting of the plugin: DHT finds peers without a tracker, as most magnet links need; port forwarding asks the router, through UPnP or NAT-PMP (Mono.Nat), to open the listening port; local peer discovery finds peers on the local network.

## Consequences

- `magnet:` links and `.torrent` files work from the first start, on the desktop and the server.
- A torrent can't go to a cloud drive or an SFTP server until a later phase writes it in a working folder and copies it when it's done, or a storage can be read and written at random.
- Nothing is copied twice: the files are seeded where they're saved.
- With DHT, local peer discovery and port forwarding on, adding a torrent talks to DHT nodes, the local network and the router, which is what BitTorrent needs; nothing about the user is sent anywhere else (NFR-SEC-07).
- 3.0.2 brings dependencies of its own (Mono.Nat, ReusableTasks, StandardSocketsHttpHandler), all in the plugin's folder; About lists MonoTorrent once the plugin ships.
- Moving to MonoTorrent 3.9 or later is an update of the plugin, checked against these decisions.

## Alternatives considered

- **MonoTorrent 3.9.0 alpha:** newer and built for .NET 8, but not yet stable.
- **Any location, through a working folder:** a torrent downloads and seeds in Naqel's data folder and is copied to the location when it's done; it works everywhere, but the files exist twice while seeding, and the data folder needs room for every torrent.
- **A piece writer on storages:** would let a torrent go anywhere, but needs storages that read and write at random offsets, which most remote ones can't do efficiently.
- **Seeding until removed, or not at all:** the first never ends by itself; the second takes without giving, which BitTorrent depends on.
