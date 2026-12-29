# Testing

What only a person can check, such as the desktop app's window, tray and notifications, real torrents, and the desktop app managing a server, is in [manual testing](manual-testing.md).

Every change comes with tests, and each new test is proven able to fail: plant the bug it guards against, see it fail, and restore the code. Tests prefer deterministic fakes, such as in-memory sources and targets and fake `HttpMessageHandler`s, over real servers; the soak test and the samples cover real servers.

## The tests

| Where | What | Runs on |
|---|---|---|
| `tests/Libraries/Naqel.Core.Tests` | The libraries: examples and property-based tests (CsCheck) of the engine, files, streams, HTTP, and storages, all by one set of tests (`StorageTests`, `WholeFileTests`) and WebDAV, SFTP and SMB by some of their own (against fake servers) | .NET 10 (the net8.0 build), and .NET Framework 4.8 on Windows (the netstandard2.0 build) |
| `tests/Libraries/Naqel.Soak` | Long runs against real servers, checking every result | .NET 10 and .NET Framework 4.8 |
| `tests/App/Naqel.Manager.Tests` | The manager with fake engines, Naqel's engine with real files, the plugin host and catalog | .NET 10 |
| `tests/App/Naqel.Application.Tests` | The app through its contracts on a real database (`NaqelContractTests`), the database's stores, the contracts' JSON | .NET 10 |
| `tests/App/Naqel.TestPlugin` | A plugin the tests load from a folder; never referenced directly | — |
| `tests/Plugins/Naqel.Plugin.Ntfy.Tests`, `Naqel.Plugin.Gotify.Tests`, `Naqel.Plugin.Webhook.Tests` | Each notification plugin loaded from its build output, its list and translations, and what it sends to each entry, through a fake handler: what the service gets, which events each entry is told of, and a refusal that names the entry while the others still get it; for webhooks, several each signing in its own way, and the JSON the README shows, word for word; their fakes are shared from `tests/Plugins/Notifications` | .NET 10 |
| `tests/Plugins/Naqel.Plugin.YtDlp.Tests` | The yt-dlp plugin loaded from its build output, its settings, check, action and translations; fetching yt-dlp, Deno and ffmpeg from fake releases, checked against their checksums, and updating yt-dlp once a day; what yt-dlp prints read as progress and errors; and its engine under a real manager with a fake yt-dlp in place of the program: the sites it takes, what a look at a link finds and offers, the quality chosen, asked or the transfer's own, the formats, files and subtitles chosen as yt-dlp's arguments, a whole playlist into a folder of its name, saving into a folder location or another storage as the transfer's write mode says, pausing, and deleting the file when removed, after a restart too. Nothing is downloaded from the internet | .NET 10 |
| `tests/Plugins/Naqel.Plugin.RealDebrid.Tests` | The Real-Debrid plugin loaded from its build output, its settings, action and translations; and signing in with a code, its tokens, the links it takes, what *New transfer* shows of a file and a folder, and downloading them under a real manager, against a fake Real-Debrid that answers as the real one does: a new link and server after a restart, files that are gone, an address it refuses and remote traffic, limits that have a transfer wait, a second account, how many run at once, and the page of what's in the account |
| `tests/Plugins/Naqel.Plugin.BitTorrent.Tests` | The BitTorrent plugin loaded from its build output, and its engine under a real manager: downloading from a seed into a folder, onto a server that can be gone, lose power and spoil what it's written, and through a small buffer onto one that takes files only from their start to their end and to a link, seeding from there until its ratio, pausing with limits, removing with its files, continuing after a restart, and refusing a storage it can't save to, against a seed and a tracker of the tests' own on the loopback address, with nothing leaving the machine | .NET 10 |
| `tests/Desktop/Naqel.Desktop.Tests` | The bridge to the web UI, which pages the window keeps, and its title bar headless through Skia (the web view itself can't run headless); the servers it connects to and the switcher between them, against a server in the tests' process, and their keys, in a real keyring where one runs (CI starts GNOME Keyring for it); the system integration on a temporary home and registry key | .NET 10 |
| `tests/Server/Naqel.Server.Tests` | The server in-process as in production; `Naqel.Client` against it, through the app's contract tests with and without a password; access | .NET 10 |
| `src/Server/Naqel.Web/src/**/*.test.ts` | The web UI's logic, with Vitest | Node.js |
| `src/Server/Naqel.Web/e2e` | The web UI in Chromium with Playwright, against the Docker image, several specs at once, each worker with two servers of its own (one open, and another for the tests that change things), beside one with a password, one a test gives a password, and one whose plugins the tests change: a gallery of every row state, light and dark, served by intercepting the list, that the page asks nothing of any host but the server, that axe finds nothing wrong for people with disabilities on any page or dialog, in light and dark, wide and on a phone (`accessibility.spec.ts`), and, pseudo-localized, that every word on every page comes from the catalog | Playwright's image |
| `deploy/docker/smoke-test.sh` | The Docker image as a user runs it, down to a download over HTTP | Docker |

The contract tests (`NaqelContractTests`) are the app's behaviour through `INaqel`; they run in-process (`NaqelAppTests`) and through `NaqelClient` against a server (`ClientContractTests`, `ProtectedClientContractTests`), so both implementations behave the same.

## Running them

```bash
dotnet test --solution Naqel.slnx
dotnet test --project tests/App/Naqel.Manager.Tests
dotnet test --project tests/Libraries/Naqel.Core.Tests -f net10.0 -p:NaqelTarget=netstandard2.1   # the netstandard2.1 build
dotnet test --solution Naqel.slnx --coverage --coverage-output-format cobertura
dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net10.0 -- --minutes 10
```

Tests run on Microsoft.Testing.Platform; xunit v3 filters such as `--filter-class "*AccessTests"` pick some. A property-based failure prints the seed to replay it. Without the SDK, put `build/dotnet.sh` in front of each command ([development](development.md#without-the-net-sdk)).

What every storage guarantees also runs against real servers, OpenSSH, Samba, Apache and rclone in containers, and whole torrents on the first two while they are killed and started again, which needs only Docker:

```bash
build/test-storage-servers.sh
```

The web UI:

```bash
cd src/Server/Naqel.Web
npm test
```

The Docker image, its smoke test and the browser tests, which need only Docker:

```bash
docker build -f deploy/docker/Dockerfile -t naqel:dev .
deploy/docker/smoke-test.sh naqel:dev
deploy/docker/e2e-web.sh naqel:dev          # screenshots in src/Server/Naqel.Web/test-results/screenshots, light and dark, desktop and phone
deploy/docker/e2e-web.sh naqel:dev rules    # only some specs, as Playwright takes them
```

Two tests need more and are skipped otherwise: a real Windows toast with `NAQEL_TOAST_SMOKE=1`, and the registry on Windows.

## Linux, races and platform behaviour

CI runs on Linux and Windows. Races and platform behaviour, such as named pipes being Unix sockets on Linux, often show on one only. Reproduce them in a container with fewer CPUs, in a loop, before fixing:

```bash
NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test --project tests/Desktop/Naqel.Desktop.Tests
```

On Windows, run the tests on Linux in a container on a copy without `bin`, `obj` and `.git` (in PowerShell, from the repository's folder):

```powershell
docker run --rm --cpus=2 -v "${PWD}:/repo:ro" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "mkdir /src && cd /repo && tar --exclude=bin --exclude=obj --exclude=.vs --exclude=TestResults --exclude=.git --exclude=node_modules -cf - . | tar -xf - -C /src && cd /src && dotnet test --project tests/Desktop/Naqel.Desktop.Tests -c Release"
```

That plain SDK image lacks Skia's native libraries, so the headless window tests fail there; `build/sdk.Dockerfile` has them.

## In CI

`.github/workflows/ci.yml`, on every push and pull request:

- **build** (Linux and Windows): builds, checks the docs' links (Linux), checks that the OpenAPI description and the web UI's generated types are current (Linux), checks, tests and builds the web UI (Linux), runs every .NET test, the netstandard2.1 build's tests (Linux), and packs.
- **storages**: runs what every storage guarantees, and whole torrents, against real servers, which are killed meanwhile for the torrents (`build/test-storage-servers.sh`).
- **docker**: builds the image, runs the smoke test and the browser tests, and keeps their results.
- **main-image**: on a push to `main`, publishes the server's image as `ghcr.io/proless/naqel:main`, for trying it out, without waiting for the tests.
