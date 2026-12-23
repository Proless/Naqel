# Development

How to set up, build and run every part of Naqel. [Testing](testing.md) covers the tests, [deployment](deployment.md) running the server for real, and [contributing](../../CONTRIBUTING.md) how changes are made.

## What you need

| For | Needs |
|---|---|
| The .NET projects | The .NET 10 SDK (`global.json` pins the feature band), or only Docker, through `build/dotnet.sh` |
| The web UI (`src/Server/Naqel.Web`) | Node.js 24 or later |
| The Docker image, browser tests and smoke test | Docker with BuildKit |
| The public API lists | PowerShell 7 (`pwsh`), in the SDK image too |

### Without the .NET SDK

On a machine with Docker but no SDK, such as a Linux server, `build/dotnet.sh` runs any `dotnet` command in a container on the repository, as your user, with NuGet's packages kept in `~/.cache/naqel-sdk`. Its image is `build/sdk.Dockerfile`: the SDK, with fontconfig for the headless window tests.

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --project tests/App/Naqel.Application.Tests
NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test --solution Naqel.slnx
build/dotnet.sh --shell -c "pwsh build/Sync-PublicApi.ps1"
```

`NAQEL_DOCKER_ARGS` passes more options to `docker run`, such as a port to publish.

## Building

```bash
dotnet build Naqel.slnx
```

Warnings are errors, and the projects under `src` use the recommended analyzers and need XML docs on every public member.

The web UI builds on its own, into the server's `wwwroot`:

```bash
cd src/Server/Naqel.Web
npm ci
npm run generate   # the API's types, from openapi/naqel.json
npm run check      # the type check, and Stylelint keeping components to the tokens
npm run build      # into ../Naqel.Server/wwwroot
```

## Running

### The desktop app

```bash
dotnet run --project src/Desktop/Naqel.Desktop -- [<links>] [--data <folder>] [--minimized]
```

It keeps its data in Naqel's folder in your local application data, or `--data`. Its window shows the web UI that `npm run build` in `src/Server/Naqel.Web` last built, copied into its `wwwroot` when it's built, in the system's web view: WebView2 on Windows, which Windows 11 has (older Windows 10 may need [its runtime](https://developer.microsoft.com/microsoft-edge/webview2/)), and WebKitGTK on Linux (`libwebkit2gtk-4.1-0` on Debian and Ubuntu, `webkit2gtk4.1` on Fedora). On some NVIDIA drivers WebKitGTK shows a blank window; `WEBKIT_DISABLE_DMABUF_RENDERER=1` works around it. In a debug build, the web view's developer tools open from its context menu. Built on Windows, it targets Windows for its toast notifications; `-p:NaqelPortable=true` builds the Linux flavour there too. It needs a display.

### The server

```bash
dotnet run --project src/Server/Naqel.Server -- --data ./server-data --urls http://localhost:5080
NAQEL_DOCKER_ARGS="-p 127.0.0.1:5080:5080" build/dotnet.sh run --project src/Server/Naqel.Server -- --urls http://0.0.0.0:5080 --data /home/naqel/server-data
```

Its web UI is served once it's built into `wwwroot`. Its configuration is listed in [deployment](deployment.md#configuration).

### The web UI with hot reload

Start the server on port 5080, then:

```bash
cd src/Server/Naqel.Web
npm run dev        # http://localhost:5173, with /api sent to the server; NAQEL_SERVER=http://… for another
```

### The console host and the samples

```bash
dotnet run --project samples/Naqel.ConsoleHost -- <links> --to ./downloads
dotnet run --project samples/Naqel.ConsoleHost -- plugins install Naqel.Plugin.Http --source feed
dotnet run --project samples/Naqel.Samples -- all
```

[samples](../../samples/README.md) describes them.

### Plugins

The desktop app and the server bring the plugins in `src/Plugins`: building them packs each into `plugins` next to the app (`src/Plugins/Bundled.targets`), and their first start installs them. The desktop app also makes your Downloads folder its `downloads` location. To try another build of a plugin, pack it into a folder, add the folder as a plugin source in the settings, and install it from there; it loads at once. The console host brings none:

```bash
dotnet pack src/Plugins/Naqel.Plugin.Http -c Release -p:PackPlugins=true -o feed
```

## Changing things

### The public API

The libraries (`Naqel.Abstractions` with the plugin contracts), `Naqel.Contracts` and `Naqel.Client` list their public API in `PublicAPI.Unshipped.txt`. A change fails the build with RS0016 (missing) or RS0017 (removed) until the list matches:

```bash
pwsh build/Sync-PublicApi.ps1    # run it until it reports no changes, then review the diff
```

### The server's API

The server's build writes its OpenAPI description to `src/Server/Naqel.Web/openapi/naqel.json`. After changing an endpoint or a contract's data, build the server, run `npm run generate` in the web UI, and commit both files; CI fails while either is out of date.

### The database

The schema is one EF Core migration, `Initial`, in `src/App/Naqel.Data/Migrations`. While Naqel is in development it isn't added to but made anew after a schema change, so there's never code for older databases:

```bash
dotnet tool restore
rm src/App/Naqel.Data/Migrations/*.cs
dotnet ef migrations add Initial --project src/App/Naqel.Data --framework net10.0 --output-dir Migrations
```

A database made before then no longer opens: delete `naqel.db` from the data folder, and Naqel makes a new one.

### Line endings

The repository stores LF. Windows checkouts get CRLF; shell scripts stay LF everywhere (`.gitattributes`).
