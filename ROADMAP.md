# Roadmap

What's planned for Naqel, in the order it's likely to come. There are no dates, and it changes as Naqel does. Ideas and requests are [issues](https://github.com/Proless/Naqel/issues).

## Until the first stable release

So far there are previews only, for trying Naqel out. Nothing made with one is kept compatible: the API, the plugin contracts and the data folder may change at any time.

1. **Foundations:** guides for contributing, one format for the code, automatic dependency updates and security scanning. *Done.*
2. **Versions and releases:** one version for the app and the libraries, and one of their own for the plugin contracts and each plugin. An *edge* build of every change that passes CI, and *stable* releases made on purpose. Packages for Windows and Linux, a server that runs without Docker, a new Docker image, and the browser tests running again. *Done.*
3. **A review of all the code,** for quality and security. The libraries drop .NET Framework and older versions of .NET. *Done.*
4. **The plugin system:** a review of its contracts before others build on them. *Done.* Then plugins on their own: none comes with Naqel, each has releases of its own, and any can use the user's website accounts. *Done.*
5. **Documentation for users:** installing, running a server, settings, plugins, what to do when something goes wrong, and writing a plugin, from a template. *Done.*

It also needs:

- a decision about the name, as there's a courier company called Naqel Express;
- the Arabic and German translations read by native speakers;
- data folders that a newer version upgrades by itself, from that release on.

## After that

- **More places to transfer to and from:** FTP, S3, Azure Blob and tus.
- **Services that are signed in to through a browser** (OAuth), such as cloud drives, on a server too.
- **Linked servers:** a Naqel Server as a location of another Naqel. Reading and writing its files over the API is built.
- **A choice of format, quality or language** that any plugin can offer in the same way, chosen by the user's rules or by asking.
- **An Android app** that manages a server.
- **A browser extension** that hands links to the desktop app or a server.
- **For the libraries:** packages for dependency injection and logging, splitting a transfer by how fast its parts are, and a builder method for it.

## Not planned

- Getting around copy protection or a site's terms.
- Working on files after a download, such as unpacking or converting them.
- Transfers by the clock, such as at night only.
- Following a channel, a feed or a folder for what's new in it.
- Several users or roles on one server.
- Ordering the queue by hand.
- macOS and iOS.
