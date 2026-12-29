# Naqel

Naqel (ناقل, "carrier") is a download and upload manager with two implementations that share all their logic: a desktop app, complete on its own, that can also act as a Naqel Server's UI; and the server, the same app as a self-hosted service with a REST API and a web UI. Both are for one user with one setup, and build on .NET libraries (`Naqel.Core`, `Naqel.Http`) anyone can use on their own. The apps run on Windows and Linux; a later Android app will manage the server. Apple's platforms aren't supported, so don't add code for them.

One UI for everything: the Vue web UI, on Nuxt UI, is the server's UI and the desktop app's; build UI features there only. What's built and what's next: the phases in [docs/architecture/app.md](docs/architecture/app.md#8-phases) and the status column of [docs/requirements/srs.md](docs/requirements/srs.md).

Each area has a `README.md` for people and a `CLAUDE.md` with its own rules, which applies when working there: read it before changing code in that area.

## The machine

Work goes on wherever the repository is cloned; [development](docs/guides/development.md) says what each part needs. After cloning, set the repo-local identity (below, under *Commits*). On a machine with the .NET SDK, run `dotnet` itself. On a Linux server with Docker and no display:

- **No .NET SDK there, on purpose:** run every `dotnet` command as `build/dotnet.sh <args>`, which runs it in a container on the repository. Don't install the SDK.
- **Node.js is on it** (nvm) for the web UI; browsers for its tests come from Playwright's image.
- **The desktop app runs here only in a container on a virtual display** ([how](src/Desktop/CLAUDE.md)), on Linux; its window tests render headless.
- **Go easy on its CPU:** run no tests on it (see [how to work](#how-to-work)), and build only what a change needs, such as the one project whose generated files it changes, in the background, with the output in a file.

What builds and tests everything, when the user asks for it:

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
(cd src/Server/Naqel.Web && npm ci && npm run generate && npm run check && npm test && npm run build)
docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/smoke-test.sh naqel:dev && deploy/docker/e2e-web.sh naqel:dev
```

Every other command is in [development](docs/guides/development.md) and [testing](docs/guides/testing.md); trying both apps by hand, and what to check, is in [manual testing](docs/guides/manual-testing.md).

## How to work

- **One phase, or one topic, at a time, with tests.** The user reviews when a phase is done, not each change; report then.
- **Branch, then merge, no pull requests:** branch from `main` for each topic, commit, merge it into `main` with a merge commit (`git merge --no-ff`), push `main`, and delete the branch.
- **CI runs the tests, not the machine you work on:** whatever the change, write or change its tests, but run none locally: no unit, web UI or browser tests, no image build. Push, then check CI's result, and fix a red run at once. A change is done once CI is green; report what it said. This goes before what an area's `CLAUDE.md` says about running tests.
- **Commits:** the repository is public. Use the repo-local identity (`61435433+Proless@users.noreply.github.com`) and no AI attribution or co-author lines. One commit per topic, each meant to build and pass on its own. Don't tag or publish unless asked.
- **What a change needs** is the checklist in [CONTRIBUTING.md](CONTRIBUTING.md#what-every-change-needs): no warnings, tests, contracts and generated files current, docs current (area README and CLAUDE.md, guides, architecture, SRS status, `CHANGELOG.md` for the libraries), no secrets.
- **No backward compatibility until the first public release:** Naqel is still in development, with no users to keep working. Don't keep old code, functions, addresses or settings alongside their replacements, and don't add redirects, fallbacks or migrations for older versions: change every caller, the tests and the docs together, and remove what's replaced. The releases so far, such as `0.1.0-preview`, are for testing only, not the first public release. This holds until the user explicitly says otherwise, whatever is released meanwhile; only then do NFR-CMP-01 and NFR-CMP-03 apply.
- **Decisions are the user's:** ask before choosing a framework, a dependency, a layout or anything else costly to undo.
- **CI** builds and tests on Linux and Windows and checks the Docker image (`.github/workflows/ci.yml`); check the run with `gh api`. With every push to `main` it also publishes the server's image as `ghcr.io/proless/naqel:main`, for trying it out, without waiting for the tests. Races and platform behaviour often show only on Linux; where a failure can't be understood from CI's logs, ask before reproducing it locally with `NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test …`.
- **Line endings:** the repository stores LF. On Windows, files are checked out as CRLF, and the Write tool and `sed -i` produce LF, so normalize new or edited files there: `perl -pi -e 's/(?<!\r)\n/\r\n/' <files>`. On Linux, files stay LF; a shell script with CRLF doesn't run.

## TODO

### The name

- [ ] Look into the name clash with the courier company Naqel Express before investing in branding.

### Libraries

- [ ] Optional: add a `WithAdaptiveSplitting` builder method.
- [ ] Optional: smarter split sizes. Today a split always halves what's left of the slowest part.
- [ ] Protocol packages from the roadmap: `Naqel.Tus`, `Naqel.Ftp`, `Naqel.S3`, `Naqel.AzureBlob`.
- [ ] `Naqel.Extensions` for dependency injection and `Microsoft.Extensions.Logging`.
