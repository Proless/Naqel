# Roadmap

What's planned for Naqel, in the order it's likely to come. What it all leads to is in [What Naqel is for](docs/vision.md). There are no dates, and it changes as Naqel does. Ideas and requests are [issues](https://github.com/Proless/Naqel/issues).

## Until the first stable release

So far there are previews only, for trying Naqel out. Nothing made with one is kept compatible: the API, the plugin contracts and the data folder may change at any time.

1. **Foundations:** guides for contributing, one format for the code, automatic dependency updates and security scanning. *Done.*
2. **Versions and releases:** one version for the app and the libraries, and one of their own for the plugin contracts and each plugin. An *edge* build of every change that passes CI, and *stable* releases made on purpose. Packages for Windows and Linux, a server that runs without Docker, a new Docker image, and the browser tests running again. *Done.*
3. **A review of all the code,** for quality and security. The libraries drop .NET Framework and older versions of .NET. *Done.*
4. **The plugin system:** a review of its contracts before others build on them. *Done.* Then plugins on their own: each has releases of its own, any can use the user's website accounts, and Naqel comes without them, or with all of its own in the *full* packages. *Done.*
5. **Documentation for users:** installing, running a server, settings, plugins, what to do when something goes wrong, and writing a plugin, from a template. *Done.*
6. **Transfers first:** Naqel is a hub for transfers from any source to any destination, not a download manager. One name for a transfer and its source in the texts, the code, the API and the plugin contracts. What fitted only downloads fits every transfer: limits count both ends, its type is in the API and in webhooks, rules go by where something comes from, and copying again skips what's unchanged. *Done.*

It also needs:

- a decision about the name, as there's a courier company called Naqel Express;
- the Arabic and German translations read by native speakers;
- data folders that a newer version upgrades by itself, from that release on.

## After that

- **Transfers that repeat:** a saved transfer, with its source, destination and options and a filter for its files, run by hand, over the API, at a time, when a new file is there, after another transfer, or by a webhook. Mirroring a folder, with a preview of what it would delete, and a history of what ran.
- **API keys** limited to some operations or locations, for automation.
- **More places to transfer to and from:** FTP, S3, Azure Blob and tus.
- **Services that are signed in to through a browser** (OAuth), such as cloud drives, on a server too.
- **Linked servers:** a Naqel Server as a location of another Naqel. Reading and writing its files over the API is built.
- **A choice of format, quality or language** that any plugin can offer in the same way, chosen by the user's rules or by asking.
- **An MCP server** on the API, so an AI assistant can start, watch and explain transfers. An idea so far, not decided.
- **An Android app** that manages a server, as the desktop app can without transfers of its own.
- **A browser extension** that hands links to the desktop app or a server.
- **For the libraries:** packages for dependency injection and logging, splitting a transfer by how fast its parts are, and a builder method for it.

## Not planned

- Getting around copy protection or a site's terms.
- Working on files after a transfer, such as unpacking or converting them.
- Following a channel or a feed for what's new in it.
- Several users or roles on one server.
- Ordering the queue by hand.
- macOS and iOS.
