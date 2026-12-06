# 0022. The plugins that come with Naqel are installed on its first start, and a Downloads location is made the default

- **Status:** Accepted
- **Date:** 2026-12-06
- **Requirements:** FR-PLG-09, FR-LOC-05

## Context

Naqel builds in only local folders and files; every protocol, HTTP too, is a plugin ([ADR-0006](0006-plugins-from-nuget-in-their-own-load-context.md)), loaded and unloaded while Naqel runs ([ADR-0021](0021-plugins-load-and-unload-while-naqel-runs.md)). A fresh install could therefore do nothing: the user had to find the HTTP plugin in the catalog, install it and restart, and on the server add a storage location on a page of its own before *New download* had anywhere to save. The Docker image brought the HTTP plugin in a feed, but only as a catalog source to install from by hand. Naqel should work from its first start, with nothing to set up first, and still let the user change or remove what it starts with.

## Decision

- **Plugins that come with Naqel, installed on its first start.** The desktop app and the server bring a folder of plugin packages, `plugins` next to the app, which the build fills with the plugins in `src/Plugins`. As it starts, Naqel installs from it each plugin it hasn't offered before, which loads like any other, without the network. After that, such a plugin is like any other: its settings, updates from the catalog and removal. Naqel keeps which versions it offered: one the user removed isn't installed again, and a newer version that comes with a newer Naqel updates one that's installed in an older version. The folder is also the catalog's first source, so a removed plugin can be installed again without a network.
- **A Downloads location, made the default on the first start.** On its first start, Naqel makes a folder location named `downloads` and saves there unless told otherwise: on the desktop, the system's Downloads folder (Windows' known folder, `XDG_DOWNLOAD_DIR` on Linux); on the server, the folder its configuration names (`DefaultLocation`), which the image sets to `/downloads`. It's made once: removed, it stays removed.

## Consequences

- Adding a link works on a fresh install, on both, and a server in Docker saves to `/downloads` with no setup beyond mounting it.
- HTTP stays a plugin, updated and removed on its own, and the plugin catalog, settings and failures work for it as for any other.
- The desktop app and the image are bigger by the plugins' packages, and the build packs the plugins for the hosts that bring them.
- The settings keep which bundled plugins were offered, in which version, and whether the defaults were made.
- Tests and hosts without the folder, such as the console host, start with no plugins, as before.

## Alternatives considered

- **Installing from the catalog on the first start:** needs the network, and the HTTP plugin isn't on nuget.org.
- **HTTP and later protocols built in,** as folders are: chosen against, so protocols are updated and removed on their own, like sites and engines.
- **Reinstalling the bundled plugins on every start:** a plugin the user removed would come back.
- **A location for the server's data folder:** would mix downloads with the database and keys, and fill the data volume.
