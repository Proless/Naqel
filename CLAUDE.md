# Naqel

Naqel (ناقل, "carrier") is becoming a download and upload manager with two implementations that share all their logic. The desktop app is complete on its own, and can also connect to a Naqel Server and act as its UI. The server is the same app as a self-hosted service, with a REST API and a web UI. Both are for one user with one setup, and build on reusable .NET libraries that anyone can use on their own. The libraries, the desktop app and the server exist; the server's web UI is being built (phase 7). The apps run on Windows and Linux; a later Android app will manage the server. Apple's platforms (macOS, iOS) aren't supported, so don't add code for them.

## Layout

| Path | What |
|---|---|
| `src/Libraries/Naqel.Core` | Package `Naqel.Core`, namespace `Naqel`: the transfer engine, contracts, resolvers, storages (`Naqel.Storage`), `Naqel.Files`, `Naqel.Streams` |
| `src/Libraries/Naqel.Http` | Package `Naqel.Http`: HTTP sources and targets, `BearerTokenHandler`, `ChunkedUploadTarget`, HTTP resolvers |
| `src/Libraries/Compat` | Polyfills compiled into each library on netstandard |
| `src/App/Naqel.Plugins` | The plugin contracts: the engine contract and the hooks (net10.0, API list kept, not packed yet) |
| `src/App/Naqel.Manager` | The job manager, storage locations and Naqel's own engine (net10.0, not a package) |
| `src/App/Naqel.Contracts` | Every operation and event the UIs use, with the data they carry (net10.0, API list kept, not packed yet) |
| `src/App/Naqel.Application` | `NaqelApp`: the contracts in-process, on the manager, the plugins and the database, in one data folder |
| `src/App/Naqel.Data` | The database: SQLite through EF Core with migrations, secrets encrypted with data protection |
| `src/App/Naqel.Client` | `NaqelClient`: the contracts over a server's REST API, and its events over SignalR (net10.0, API list kept, not packed yet) |
| `src/Desktop/Naqel.Presentation` | The desktop UI's view models, on the contracts, ReactiveUI with its source generators and DynamicData, with no UI framework |
| `src/Desktop/Naqel.Desktop` | The desktop app (assembly `Naqel`): Avalonia 12 with Semi.Avalonia and Ursa, the window, dialogs and tray, running `NaqelApp` in-process; every window is a `NaqelWindow`, with its own title bar (`Themes/NaqelWindow.axaml`); `Integration` has one app per data folder, autostart, torrent registration and system notifications. Targets `net10.0-windows10.0.19041.0` when built on Windows (`-p:NaqelPortable=true` for `net10.0`) |
| `src/Server/Naqel.Server` | The server: `NaqelApp` on its data folder (`--data`, `NAQEL_DATA`), with jobs saved only to storage locations; the contracts as a REST API under `/api/v1` with an OpenAPI description, errors as problem details with the contract's code, and the events as a SignalR stream; an optional password (`--password`, or set through the API) with a sign-in cookie, and API keys (`Access`), kept as hashes in `server-access.json`. Its Docker image is the `Dockerfile` at the root, for linux/amd64 and linux/arm64, with the HTTP plugin in a feed of its own; `deploy/docker/smoke-test.sh` checks it as a user would |
| `src/Server/Naqel.Web` | The server's web UI: Vue 3, TypeScript, Vite and Naive UI, built into the server's `wwwroot`; its client typed from `openapi/naqel.json`, which the server's build writes, through `src/api/schema.d.ts`, which `npm run generate` writes (both checked in); Vitest unit tests next to the code, Playwright browser tests in `e2e` |
| `src/Plugins/Naqel.Http.Plugin` | Naqel.Http as a plugin for the app; packs with `-p:PackPlugins=true` |
| `samples/Naqel.Samples` | Console sample against real public servers |
| `samples/Naqel.ConsoleHost` | Runs `NaqelApp` from the console through the contracts, on its data folder; `plugins search/install/remove/list` |
| `build/Sync-PublicApi.ps1` | Updates the `PublicAPI.Unshipped.txt` lists from the build |
| `tests/Libraries/Naqel.Core.Tests` | Tests for both libraries: net10.0 (net8.0 build) and net48 (netstandard2.0 build) |
| `tests/App/Naqel.Manager.Tests` | The manager with fake engines, Naqel's engine with real files, the plugin host and catalog |
| `tests/App/Naqel.Application.Tests` | The app through its contracts on a real database (`NaqelContractTests`, run in-process by `NaqelAppTests`), the database's stores, the contracts' JSON |
| `tests/Desktop/Naqel.Presentation.Tests` | The view models on a real `NaqelApp`, with a UI thread of the tests' own; `Schedulers.cs` makes ReactiveUI surface changes at once on it, as the app's dispatcher does |
| `tests/Desktop/Naqel.Desktop.Tests` | The window rendered headless through Skia, saving screenshots to its output's `screenshots` folder; the system integration on a temporary home and registry key. `NAQEL_TOAST_SMOKE=1` also shows a real toast |
| `tests/Server/Naqel.Server.Tests` | The server in-process through `WebApplicationFactory`, on a real `NaqelApp`: its API, errors, events over SignalR and OpenAPI description; `NaqelClient` against it, through the app's contract tests (`ClientContractTests`, and `ProtectedClientContractTests` with a password and an API key) and its own; the password, sign-ins and API keys (`AccessTests`) |
| `tests/App/Naqel.TestPlugin` | A plugin the host's tests load from a folder, never referenced directly |
| `tests/Libraries/Naqel.Soak` | Long runs against real servers, net10.0 and net48 |
| `docs/architecture/app.md` | The plan for the app: plugin kinds, contracts, engines, phases |
| `docs/architecture/libraries.md`, `docs/guides/releasing.md` | How the libraries work and why; how to release |

## Commands

```bash
dotnet build Naqel.slnx
dotnet test --solution Naqel.slnx
dotnet test --project tests/Libraries/Naqel.Core.Tests -f net10.0 -p:NaqelTarget=netstandard2.1
dotnet pack Naqel.slnx -c Release -o artifacts
dotnet run --project samples/Naqel.Samples -- all
dotnet run --project samples/Naqel.ConsoleHost -- <links> --to ./downloads
dotnet run --project src/Desktop/Naqel.Desktop -- [<links>] [--data <folder>] [--minimized]
dotnet run --project src/Server/Naqel.Server -- [--data <folder>] [--urls http://0.0.0.0:5080]
cd src/Server/Naqel.Web && npm ci && npm run generate && npm run check && npm test && npm run build
cd src/Server/Naqel.Web && npm run dev    # the UI with hot reload, its /api sent to a server on port 5080 (or NAQEL_SERVER)
docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/smoke-test.sh naqel:dev && deploy/docker/e2e-web.sh naqel:dev
dotnet pack src/Plugins/Naqel.Http.Plugin -c Release -p:PackPlugins=true -o feed
dotnet run --project samples/Naqel.ConsoleHost -- plugins install Naqel.Http.Plugin --source feed
pwsh build/Sync-PublicApi.ps1
dotnet tool restore
dotnet ef migrations add <Name> --project src/App/Naqel.Data --framework net10.0 --output-dir Migrations
dotnet run --project tests/Libraries/Naqel.Soak -f net10.0 -- --minutes 2
```

On a Linux machine without the .NET SDK, such as the Linux server with Docker that work continues on, `build/dotnet.sh` runs any `dotnet` command above in a container on the repository (`build/sdk.Dockerfile`: the SDK, with fontconfig for Skia), as the calling user, with NuGet's packages kept in `~/.cache/naqel-sdk`:

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test --project tests/App/Naqel.Manager.Tests
NAQEL_DOCKER_ARGS="-p 127.0.0.1:5080:5080" build/dotnet.sh run --project src/Server/Naqel.Server -- --urls http://0.0.0.0:5080 --data /home/naqel/server-data
build/dotnet.sh --shell -c "pwsh build/Sync-PublicApi.ps1"
```

Node is on this machine (through nvm) for the web UI. Every test passes there, the headless window tests included; the desktop app itself needs a display, so it isn't run on the server. On Windows, run the tests on Linux in a container on a copy without `bin`, `obj` and `.git` (from the repository's folder, in PowerShell):

```powershell
docker run --rm --cpus=2 -v "${PWD}:/repo:ro" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "mkdir /src && cd /repo && tar --exclude=bin --exclude=obj --exclude=.vs --exclude=TestResults --exclude=.git -cf - . | tar -xf - -C /src && cd /src && dotnet test --project tests/Desktop/Naqel.Desktop.Tests -c Release"
```

That plain SDK image lacks Skia's native libraries and git, so the headless window tests and a plugin catalog test fail there; that's the container, not the code.

Test output on the Windows machine is in German ("gesamt", "fehlgeschlagen").

## Conventions

- **Commits:** the repository is public. Use the repo-local identity (`61435433+Proless@users.noreply.github.com`) and no AI attribution or co-author lines. One commit per topic. Don't push, tag or publish unless asked.
- **Line endings:** the repository stores LF. On Windows, files are checked out as CRLF, and the Write tool and `sed -i` produce LF, so normalize new or edited files there: `perl -pi -e 's/(?<!\r)\n/\r\n/' <files>`. On Linux, files stay LF; leave them so, as a shell script with CRLF doesn't run.
- **Public API:** every public member is listed in each package's `PublicAPI.Unshipped.txt`. A change fails the build with RS0016 (missing) or RS0017 (removed) until the list matches; `pwsh build/Sync-PublicApi.ps1` updates the lists (run it until it reports no changes), then review the diff.
- **Build rules:** warnings are errors, and the libraries use `AnalysisMode=Recommended`. Every public member needs XML docs.
- **Targets:** the libraries build for netstandard2.0, netstandard2.1 and net8.0, with the same API. Consumers need C# 9 or later.
- **Packages:** local I/O with no dependencies stays in `Naqel.Core`. Every remote protocol or service gets its own package built only on the public contracts. Resolvers are core abstractions; there is no registry.
- **Tests:** prefer deterministic fakes (in-memory sources and targets, fake `HttpMessageHandler`s). Prove a new test can fail by planting the bug it guards against, then restore the code. Also run the samples or soak test against real servers when HTTP behavior changes.
- **CI** builds and tests on Linux and Windows (`.github/workflows/ci.yml`). Races and platform behavior, such as named pipes being Unix sockets on Linux, often show only on Linux: reproduce them in the container above, with `--cpus` limited and the tests run in a loop, before fixing.
- **Docs:** update `docs/architecture/libraries.md`, `src/Libraries/README.md` (the packages' readme), `README.md` (about Naqel as a whole) and `CHANGELOG.md` with every user-visible change.
- **Working style:** one phase at a time, with tests. Explain the change and wait for review before moving on.

## TODO

### Before the first release (0.1.0-preview.1)

- [ ] Check that the NuGet IDs `Naqel.Core` and `Naqel.Http` are free.
- [ ] Look into the name clash with the courier company Naqel Express before investing in branding.
- [ ] Add the `NUGET_API_KEY` secret to the repository's `nuget` environment.
- [ ] Release as described in `docs/guides/releasing.md`: soak test on both runtimes, release date in the changelog, move `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt`, tag `v0.1.0-preview.1`.

### The manager app

The plan is [docs/architecture/app.md](docs/architecture/app.md): section 8 lists its phases and which are done, section 9 its decisions.

### Libraries

- [ ] Update the design doc's roadmap (section 9): drop the URL registry, which resolvers replaced. Answer open question 2 (batches): that's the manager's job.
- [ ] Optional: add a `WithAdaptiveSplitting` builder method.
- [ ] Optional: smarter split sizes. Today a split always halves what's left of the slowest part.
- [ ] Protocol packages from the roadmap:
  - [ ] `Naqel.Tus`
  - [ ] `Naqel.Sftp`
  - [ ] `Naqel.Ftp`
  - [ ] `Naqel.S3`
  - [ ] `Naqel.AzureBlob`
- [ ] `Naqel.Extensions` for dependency injection and `Microsoft.Extensions.Logging`.
