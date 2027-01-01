# Development

How to get Naqel onto your computer, build it, run it and test it, on Windows or Linux. Every command is run from the repository's root and is the same in PowerShell 7 and in a Linux shell, unless it says otherwise.

## 1. Install the tools

| Tool | Version | Needed for |
|---|---|---|
| [Git](https://git-scm.com/downloads) | any recent one | getting the code |
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0, any update of it | everything in C#: the libraries, the server, the desktop app and the plugins |
| [Node.js](https://nodejs.org/en/download) | 24 or later | the web UI, which the server and the desktop app both show |

`global.json` asks for the .NET 10 SDK, so a newer major version alone isn't enough; several can be installed beside each other. `fnm` and `nvm` take Node.js's version from `src/Server/Naqel.Web/.nvmrc`.

On Windows, `winget` installs all of them:

```powershell
winget install Git.Git Microsoft.DotNet.SDK.10 OpenJS.NodeJS.LTS
```

On Linux, take .NET from [Microsoft's page for your distribution](https://learn.microsoft.com/dotnet/core/install/linux).

**The desktop app** also needs the system's web view:

- **Windows:** WebView2. Windows 11 has it; an older Windows 10 may need [its runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
- **Linux:** WebKitGTK, which is `libwebkit2gtk-4.1-0` on Debian and Ubuntu and `webkit2gtk4.1` on Fedora, and a desktop session to show the window in.

**Only for some changes:**

| Tool | Needed for |
|---|---|
| [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) | updating the public API lists (`build/Sync-PublicApi.ps1`) |
| [Python 3](https://www.python.org/downloads/) | [making the packages](releasing.md#the-packages), and checking the versions and the links in the Markdown files, as CI does |
| [Docker](https://docs.docker.com/get-started/get-docker/) | the tests against real storage servers and in a browser, the server's image, and building [without the .NET SDK](#without-the-net-sdk) |

Any editor works. Visual Studio 2026, Rider and Visual Studio Code with the C# Dev Kit all open `Naqel.slnx` and follow `.editorconfig`.

## 2. Get the code

```bash
git clone https://github.com/Proless/Naqel.git
cd Naqel
```

## 3. Build it

The web UI comes first, because building the desktop app copies it:

```bash
npm --prefix src/Server/Naqel.Web ci
npm --prefix src/Server/Naqel.Web run build
dotnet build Naqel.slnx
```

A warning fails the build, so it ends with none.

## 4. Run it

### The server

```bash
dotnet run --project src/Server/Naqel.Server
```

Open <http://localhost:5080>. It starts without a password and keeps its data in `server-data` in the repository, which Git ignores. Delete that folder to start from nothing.

Options go after `--`, and then replace the ones above. A relative data folder would be in the server's project, so give a full path:

```bash
dotnet run --project src/Server/Naqel.Server -- --data /srv/naqel-test --urls http://localhost:8080
```

### The desktop app

```bash
dotnet run --project src/Desktop/Naqel.Desktop -- --data ./desktop-data
```

It has its own server inside, so nothing else has to run. Closing its window keeps it in the tray; quit it from there. Without `--data` it uses the data of the Naqel you may have installed. Its first start asks whether to use Naqel on this computer or [only servers](../install.md#the-desktop-apps-first-start); with this computer, it makes your real Downloads folder the place where downloads go.

### The web UI, updated as you type

Start the server as above, then in a second terminal:

```bash
npm --prefix src/Server/Naqel.Web run dev
```

Open <http://localhost:5173>. Changes to the web UI show at once, and the API is the server's on port 5080, or another's whose address is in the environment variable `NAQEL_SERVER`.

## 5. Test it

```bash
dotnet test --solution Naqel.slnx
npm --prefix src/Server/Naqel.Web test
```

The [testing guide](testing.md) says how to run only some of them and how to write new ones.

## Common changes

### Before you commit

These put the C# code in the format CI checks (for the plugins, with `plugins/Plugins.slnx`), and check the web UI's types and styles:

```bash
dotnet format whitespace Naqel.slnx
dotnet format style Naqel.slnx --severity warn
npm --prefix src/Server/Naqel.Web run check
```

### The server's API

The web UI's client is generated from the server's API, in two steps whose results are both committed:

```bash
dotnet build src/Server/Naqel.Server               # writes src/Server/Naqel.Web/openapi/naqel.json
npm --prefix src/Server/Naqel.Web run generate     # writes src/api/schema.d.ts from it
```

### A public API

The libraries, `Naqel.Contracts` and `Naqel.Client` list their public members in `PublicAPI.Unshipped.txt`. After a change the build fails with `RS0016` or `RS0017` until the list matches:

```bash
pwsh build/Sync-PublicApi.ps1
```

Run it until it reports no changes, then look through the diff for anything made public by mistake.

### The database

While Naqel is in development, its schema is a single migration that's made anew rather than added to:

```bash
dotnet tool restore
git rm src/App/Naqel.Data/Migrations/*.cs
dotnet ef migrations add Initial --project src/App/Naqel.Data --framework net10.0 --output-dir Migrations
```

A data folder from before then no longer opens; delete it.

### A plugin

Naqel's own plugins are in [plugins](../../plugins/README.md), with a solution of their own, `plugins/Plugins.slnx`. To try a change to one, or a plugin of your own, build it, and install the folder it's built into, such as `plugins/ntfy/src/Naqel.Plugin.Ntfy/bin/Debug/net10.0`, with *Settings* › *Plugins* › *Add plugin* › *Install from folder*. It replaces the one with the same id, and stays until you remove it. [More about it](../plugins/writing.md#try-it).

### A dependency

Every NuGet package's version is in `Directory.Packages.props`, never in a project; `plugins` has one of its own for what only plugins use. The [coding guide](coding.md#dependencies) says when a new one is worth it.

## Without the .NET SDK

On a Linux machine with Docker, `build/dotnet.sh` stands in for `dotnet` in any command here and runs it in a container:

```bash
build/dotnet.sh build Naqel.slnx
NAQEL_DOCKER_ARGS="-p 127.0.0.1:5080:5080" build/dotnet.sh run --project src/Server/Naqel.Server -- --urls http://0.0.0.0:5080
```

[Build tooling](../../build/README.md) says more.

## When something doesn't work

| What you see | What to do |
|---|---|
| `A compatible .NET SDK was not found` | Install the .NET 10 SDK. A newer major version doesn't stand in for it |
| The server answers, but its page isn't found | Build the web UI, then start the server again |
| The desktop app shows an old web UI, or none | Build the web UI, then the desktop app, which copies it |
| A blank window on Linux with an NVIDIA card | Start it with `WEBKIT_DISABLE_DMABUF_RENDERER=1` |
| `RS0016` or `RS0017` | [Update the public API lists](#a-public-api) |
| The data folder no longer opens after an update | The schema changed: delete the folder |
