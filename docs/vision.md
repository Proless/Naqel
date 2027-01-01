# What Naqel is for

Naqel's goal is to be the one place where all your data transfers are set up, run and watched: a self-hosted hub that moves data from any source to any destination, whatever protocol, service or storage is at either end, inside your network or outside it.

It isn't a download manager. A download is one type of transfer, as are an upload, a copy and a move, and all get the same queue, limits, checks and errors.

## Who it's for

- **Anyone with data in more than one place:** a computer, a NAS, a server at home, a cloud, and sites and services that files come from.
- **Those who look after infrastructure,** who move files between systems as part of a workflow, and today do so with scripts nobody watches.

## What it holds to

- **Any source, any destination.** What works for one pair of ends works for every other they can do it for.
- **Your data is safe first.** A file gets its name only once it's whole, an original is deleted only after its copy was checked, and a transfer goes on after a restart.
- **It's yours.** It runs on your own machines, needs no account and no cloud of ours, and sends nothing anywhere by itself.
- **Small at its core.** Protocols, sites, services and kinds of storage are plugins, which anyone can write. There's a package with all of Naqel's own for those who want everything at once.
- **One Naqel everywhere.** The desktop app and the server do the same, with one UI, and everything the UI does, the API does. The app can also do without transfers of its own and only manage servers.
- **The core comes before what's built on it.** It has to be dependable before more is added.

## Where it's going

Much of it is built: transfers over HTTP, SFTP, SMB, WebDAV and BitTorrent, from video sites and file hosts, storage locations, rules, plugins, the API, events and webhooks. The [roadmap](../ROADMAP.md) has what comes next, in order. This is what it all leads to.

### A hub for transfers

- **Transfers that repeat:** saved with their source, destination, options and a filter for their files.
- **What starts them:** you, the API, a time, a new file in a location, the end of another transfer, or a webhook that comes in.
- **Mirroring** a folder, with a preview of what it would delete, and **a history** of what ran, when, and how it went.
- **More ends:** FTP, S3, Azure Blob, tus and cloud drives, by Naqel or by anyone's plugin.
- **Several Naqels together:** one server's files as a location of another, so data moves between sites without a detour.

### Part of other systems

- **For automation:** API keys limited to some operations or locations, and events and webhooks other systems can act on.
- **Notifications** wherever you look: more services beside ntfy, Gotify and webhooks.

### Wherever you are

- **An Android app** that manages a server.
- **A browser extension** that hands links to Naqel.

### For developers

- **The libraries** Naqel is built on, for transfers in any .NET app.
- **Plugins** with contracts that stay stable, a template and test helpers.

### Ideas, not decided

- **AI:** a server for the Model Context Protocol on the REST API, so an assistant can start, watch and explain transfers. Nothing in the core depends on it, and it comes only once the core is solid.

## What it won't be

What's [not planned](../ROADMAP.md#not-planned) is on the roadmap, such as getting around copy protection or working on files after their transfer.
