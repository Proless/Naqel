# Architecture

How Naqel is put together, and where to find what. Read it before your first change; [the coding guide](coding.md#where-code-goes) then says where new code goes.

## The idea

Everything is a **transfer** from a **source** to a **destination**. Either can be a link or a place in a **location**, such as a disk, a network share or a server. A download, an upload, a copy and a move differ only in their two ends, so they share one queue, and the same limits, checks and errors.

There are two apps, a desktop app and a server. They're two hosts of the same core and show the same web UI.

## The layers

```
 Naqel.Web ─────────── the web UI, in a browser or in the desktop app's window
     │  REST API and live events
 Naqel.Server ──────── the API            Naqel.Desktop ── the window, the tray, the system
     │                                         │
 Naqel.Contracts ───── every operation and event the UIs use
     │
 Naqel.Application ─── the app: its settings, locations and plugins, in one data folder
     │
 Naqel.Manager ─────── transfers, the queue, engines and the plugin host        Plugins
     │                                                                             │
 Naqel.Core, Naqel.Http, … ── the libraries, usable without the app ◄──────────────┘
```

Each layer uses only those below it.

| Layer | What it does | Read |
|---|---|---|
| **Web UI** | Shows what the API says, and sends what the user does. Both apps show it | [Server](../../src/Server/README.md) |
| **Server** | Translates HTTP to the contracts, and looks after the password and API keys | [Server](../../src/Server/README.md) |
| **Desktop** | Runs the app in its own process, serves it to its window alone, and adds what only a desktop has, such as the tray and folder pickers. It can also connect to servers, or do only that | [Desktop](../../src/Desktop/README.md) |
| **App** | Everything Naqel does, behind one interface, `INaqel` | [App](../../src/App/README.md) |
| **Libraries** | Move the data, for anyone's .NET program | [Libraries](../../src/Libraries/README.md) |
| **Plugins** | Add protocols, sites, services and kinds of storage. Of the app, they know only the plugin contracts | [Plugins](../../plugins/README.md) |

`INaqel` has two implementations: `NaqelApp` runs Naqel in the same process, and `NaqelClient` talks to a server over its API. The same tests run against the API and so cover both.

## What happens to a transfer

1. **It's added:** the UI sends a link or files and a destination to the API.
2. **A resolver takes it.** Resolvers know kinds of links: HTTP is built in, others come from plugins. The user can choose one, otherwise it's the first that fits.
3. **The manager queues it,** and starts it once its turn has come and the limits allow it.
4. **An engine runs it.** Naqel's own uses the libraries; a plugin can bring another, as BitTorrent's does.
5. **The file is saved** where it goes, and gets its name only once it's whole. A move then checks the copy and deletes the original last.
6. **The UI follows along** through events, from the first step to the last.

What's needed to go on after a restart is kept in the data folder all the while, in a SQLite database.

## The repository

| Folder | What's in it |
|---|---|
| [src](../../src/README.md) | Everything that ships: the libraries, the app's core, the desktop app, the server with the web UI, and the template for plugins |
| [plugins](../../plugins/README.md) | Naqel's own plugins, each with releases of its own |
| [tests](../../tests/README.md) | The tests, in the same groups as `src` |
| [build](../../build/README.md) | Build tooling, including building without the .NET SDK |
| [deploy](../../deploy/README.md) | The server's Docker image and service, and the desktop app's installer |
| [docs](../README.md) | The guides, for using Naqel, writing plugins and contributing |

Most folders also have a `CLAUDE.md`. It's written for an AI assistant, and has the detailed rules of that part of the code, which are worth reading before a bigger change there.
