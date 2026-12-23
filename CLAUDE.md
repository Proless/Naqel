# Naqel

Naqel (ناقل, "carrier") is a download and upload manager with two implementations that share all their logic: a desktop app, complete on its own, that can also act as a Naqel Server's UI; and the server, the same app as a self-hosted service with a REST API and a web UI. Both are for one user with one setup, and build on .NET libraries (`Naqel.Core`, `Naqel.Http`) anyone can use on their own. The apps run on Windows and Linux; a later Android app will manage the server. Apple's platforms aren't supported, so don't add code for them.

One UI for everything: the Vue web UI, on Nuxt UI, is the server's UI and the desktop app's; build UI features there only. What's built and what's next: the phases in [docs/architecture/app.md](docs/architecture/app.md#8-phases) and the status column of [docs/requirements/srs.md](docs/requirements/srs.md).

## Where things are

| Path | What |
|---|---|
| `src/Libraries` | `Naqel.Abstractions` (the contracts, the plugins' too), `Naqel.Core`, `Naqel.Http`, `Naqel.WebDav`, `Naqel.Sftp`, `Compat` (polyfills): the NuGet packages |
| `src/App` | The app's core: `Naqel.Manager`, `Naqel.Contracts`, `Naqel.Application`, `Naqel.Data`, `Naqel.Client` |
| `src/Desktop` | `Naqel.Desktop` (assembly `Naqel`): the web UI in an Avalonia window, tray, system integration |
| `src/Server` | `Naqel.Server` (ASP.NET Core), `Naqel.Web` (Vue web UI) |
| `src/Plugins` | `Naqel.Plugin.Http`, `Naqel.Plugin.BitTorrent`, `Naqel.Plugin.WebDav`, `Naqel.Plugin.Sftp`, `Naqel.Plugin.Ntfy`, `Naqel.Plugin.Gotify`, `Naqel.Plugin.Webhook` (sharing `Notifications/`), `Naqel.Plugin.YtDlp` (video) |
| `tests` | The same groups as `src`; the web UI's tests live with it |
| `samples` | `Naqel.Samples` (the libraries), `Naqel.ConsoleHost` (the app from the console) |
| `build` | `dotnet.sh` (the SDK in Docker), `sdk.Dockerfile`, `Sync-PublicApi.ps1`, `check-links.py`, `release.py` (the parts, their versions and release tags) |
| `deploy/docker` | The server's `Dockerfile`, `compose.yaml`, `smoke-test.sh`, `e2e-web.sh` |
| `docs` | `requirements/srs.md`, `architecture/` (`app.md`, `libraries.md`), `guides/` (development, testing, deployment, releasing), `glossary.md` (the words the UIs use) |

Each area has a `README.md` for people and a `CLAUDE.md` with its own rules, which applies when working there: read it before changing code in that area.

## This machine

Work continues on a Linux server with Docker and no display:

- **No .NET SDK on the machine, on purpose:** run every `dotnet` command as `build/dotnet.sh <args>`, which runs it in a container on the repository. Don't install the SDK.
- **Node.js is on the machine** (nvm) for the web UI; browsers for its tests come from Playwright's image, not the machine.
- **The desktop app can't run here;** its window tests render headless.
- Long builds and test runs go in the background, with their output in a file.

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
(cd src/Server/Naqel.Web && npm ci && npm run generate && npm run check && npm test && npm run build)
docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/smoke-test.sh naqel:dev && deploy/docker/e2e-web.sh naqel:dev
```

Every other command is in [development](docs/guides/development.md) and [testing](docs/guides/testing.md); trying both apps by hand, and what to check, is in [manual testing](docs/guides/manual-testing.md).

## How to work

- **One phase, or one topic, at a time, with tests.** The user reviews when a phase is done, not each change; report then.
- **Branch, then merge, no pull requests:** branch from `main` for each topic, commit, and once it builds and its tests, checks and browser tests pass, merge it into `main` with a merge commit (`git merge --no-ff`), push `main`, and delete the branch. Check CI on `main` after pushing, and fix a red run at once.
- **Commits:** the repository is public. Use the repo-local identity (`61435433+Proless@users.noreply.github.com`) and no AI attribution or co-author lines. One commit per topic, each building and passing on its own. Don't tag or publish unless asked.
- **What a change needs** is the checklist in [CONTRIBUTING.md](CONTRIBUTING.md#what-every-change-needs): no warnings, tests proven able to fail, contracts and generated files current, docs current (area README and CLAUDE.md, guides, architecture, SRS status, `CHANGELOG.md` for the libraries), no secrets.
- **No backward compatibility until the first public release:** Naqel is still in development, with no users to keep working. Don't keep old code, functions, addresses or settings alongside their replacements, and don't add redirects, fallbacks or migrations for older versions: change every caller, the tests and the docs together, and remove what's replaced. The releases so far, such as `0.1.0-preview`, are for testing only, not the first public release. This holds until the user explicitly says otherwise, whatever is released meanwhile; only then do NFR-CMP-01 and NFR-CMP-03 apply.
- **Decisions are the user's:** ask before choosing a framework, a dependency, a layout or anything else costly to undo.
- **CI** builds and tests on Linux and Windows and checks the Docker image (`.github/workflows/ci.yml`); after pushing, check the run with `gh api`. Races and platform behaviour often show only on Linux: reproduce them with `NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test …` in a loop before fixing.
- **Line endings:** the repository stores LF. On Windows, files are checked out as CRLF, and the Write tool and `sed -i` produce LF, so normalize new or edited files there: `perl -pi -e 's/(?<!\r)\n/\r\n/' <files>`. On Linux, files stay LF; a shell script with CRLF doesn't run.

## TODO

### The name

- [ ] Look into the name clash with the courier company Naqel Express before investing in branding.

### The app

The phases in [docs/architecture/app.md](docs/architecture/app.md#8-phases); 12 (languages) and 13 (video) are done, and of 14 WebDAV (14a), SFTP and notifications (14b); the browser extension comes much later (16).

### Libraries

- [ ] Optional: add a `WithAdaptiveSplitting` builder method.
- [ ] Optional: smarter split sizes. Today a split always halves what's left of the slowest part.
- [ ] Protocol packages from the roadmap: `Naqel.Tus`, `Naqel.Ftp`, `Naqel.S3`, `Naqel.AzureBlob`.
- [ ] `Naqel.Extensions` for dependency injection and `Microsoft.Extensions.Logging`.
