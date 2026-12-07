# Naqel

Naqel (ناقل, "carrier") is a download and upload manager with two implementations that share all their logic: a desktop app, complete on its own, that can also act as a Naqel Server's UI; and the server, the same app as a self-hosted service with a REST API and a web UI. Both are for one user with one setup, and build on .NET libraries (`Naqel.Core`, `Naqel.Http`) anyone can use on their own. The apps run on Windows and Linux; a later Android app will manage the server. Apple's platforms aren't supported, so don't add code for them.

One UI for everything: the Vue web UI, on Nuxt UI, is the server's UI and the desktop app's ([ADR-0018](docs/adr/0018-one-web-ui-for-desktop-and-server.md), [ADR-0019](docs/adr/0019-nuxt-ui-for-the-web-ui.md)); build UI features there only. What's built and what's next: the phases in [docs/architecture/app.md](docs/architecture/app.md#8-phases) and the status column of [docs/requirements/srs.md](docs/requirements/srs.md). Why things are the way they are: [docs/adr](docs/adr/README.md).

## Where things are

| Path | What |
|---|---|
| `src/Libraries` | `Naqel.Core`, `Naqel.Http`, `Compat` (polyfills): the NuGet packages |
| `src/App` | The app's core: `Naqel.Plugins`, `Naqel.Manager`, `Naqel.Contracts`, `Naqel.Application`, `Naqel.Data`, `Naqel.Client` |
| `src/Desktop` | `Naqel.Desktop` (assembly `Naqel`): the web UI in an Avalonia window, tray, system integration |
| `src/Server` | `Naqel.Server` (ASP.NET Core), `Naqel.Web` (Vue web UI) |
| `src/Plugins` | `Naqel.Http.Plugin` |
| `tests` | The same groups as `src`; the web UI's tests live with it |
| `samples` | `Naqel.Samples` (the libraries), `Naqel.ConsoleHost` (the app from the console) |
| `build` | `dotnet.sh` (the SDK in Docker), `sdk.Dockerfile`, `Sync-PublicApi.ps1`, `check-links.py` |
| `deploy/docker` | The server's `Dockerfile`, `compose.yaml`, `smoke-test.sh`, `e2e-web.sh` |
| `docs` | `requirements/srs.md`, `adr/`, `architecture/` (`app.md`, `libraries.md`), `guides/` (development, testing, deployment, releasing) |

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

Every other command is in [development](docs/guides/development.md) and [testing](docs/guides/testing.md).

## How to work

- **One phase, or one topic, at a time, with tests.** Explain the change and wait for review before moving on.
- **Pull requests, always** ([ADR-0016](docs/adr/0016-pull-requests-by-convention.md)): branch from `main` (or from the open branch it builds on), commit, push the branch, and open a pull request with `gh api repos/Proless/Naqel/pulls -f title=… -f head=<branch> -f base=main -F body=@<file>`, its body following `.github/pull_request_template.md` and ending with the Claude Code footer. Never push to `main`. Only `gh api` works here, not `gh pr`. The user reviews and merges; don't merge.
- **Commits:** the repository is public. Use the repo-local identity (`61435433+Proless@users.noreply.github.com`) and no AI attribution or co-author lines. One commit per topic, each building and passing on its own. Don't push, tag or publish unless asked.
- **What a change needs** is the checklist in [CONTRIBUTING.md](CONTRIBUTING.md#what-every-change-needs): no warnings, tests proven able to fail, contracts and generated files current, docs current (area README and CLAUDE.md, guides, architecture, SRS status, an ADR for a decision, `CHANGELOG.md` for the libraries), no secrets.
- **No backward compatibility until the first public release:** Naqel is still in development, with no users to keep working. Don't keep old code, functions, addresses or settings alongside their replacements, and don't add redirects, fallbacks or migrations for older versions: change every caller, the tests and the docs together, and remove what's replaced. This holds until the user says which release is the first public one; from then on, NFR-CMP-01 and NFR-CMP-03 apply.
- **Decisions are the user's:** ask before choosing a framework, a dependency, a layout or anything an ADR would record, and record what's decided.
- **CI** builds and tests on Linux and Windows and checks the Docker image (`.github/workflows/ci.yml`); after pushing, check the run with `gh api`. Races and platform behaviour often show only on Linux: reproduce them with `NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test …` in a loop before fixing.
- **Line endings:** the repository stores LF. On Windows, files are checked out as CRLF, and the Write tool and `sed -i` produce LF, so normalize new or edited files there: `perl -pi -e 's/(?<!\r)\n/\r\n/' <files>`. On Linux, files stay LF; a shell script with CRLF doesn't run.

## TODO

### The name

- [ ] Look into the name clash with the courier company Naqel Express before investing in branding.

### The app

The phases in [docs/architecture/app.md](docs/architecture/app.md#8-phases); next is 10 (BitTorrent).

- [ ] A page per engine in the side bar's *Main* group, with *Transfers* as the overview of them all (phase 10): the engines listed in the contracts, with an event when they change, and what an engine's page shows designed with BitTorrent.

### Libraries

- [ ] Update the design doc's roadmap (section 9): drop the URL registry, which resolvers replaced ([ADR-0003](docs/adr/0003-resolvers-instead-of-a-url-registry.md)). Answer open question 2 (batches): that's the manager's job.
- [ ] Optional: add a `WithAdaptiveSplitting` builder method.
- [ ] Optional: smarter split sizes. Today a split always halves what's left of the slowest part.
- [ ] Protocol packages from the roadmap: `Naqel.Tus`, `Naqel.Sftp`, `Naqel.Ftp`, `Naqel.S3`, `Naqel.AzureBlob`.
- [ ] `Naqel.Extensions` for dependency injection and `Microsoft.Extensions.Logging`.
