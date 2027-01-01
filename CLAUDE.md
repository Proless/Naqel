# Naqel

Naqel (ناقل, "carrier") is a self-hosted hub for data transfers: it moves data from any source to any destination, between protocols, services and storage, inside a network or outside it. It has two implementations that share all their logic: a desktop app, complete on its own, that can also act as a Naqel Server's UI, or only that; and the server, the same app as a self-hosted service with a REST API and a web UI. Both are for one user with one setup, and build on .NET libraries (`Naqel.Core`, `Naqel.Http`) anyone can use on their own. The apps run on Windows and Linux; a later Android app will manage the server. Apple's platforms aren't supported, so don't add code for them. Its goal, what it holds to and where it's going are in [docs/vision.md](docs/vision.md): weigh a new feature against it.

**Everything is a transfer** from a source to a destination, in the code, its comments, the texts and the plugins:

- Naqel *transfers*. *Download* and *upload* are two of a transfer's types, beside *copy* and *move*, and are said only of the type, of what HTTP or another protocol itself does, and of what a person does in a browser. Never call Naqel a download manager, nor build something that works only for downloads.
- What a transfer starts from is its *source*, and where it goes its *destination*. Either can be a link or a location; *link* is only for a link.
- A plugin adds sources, destinations, storage or a service; say that of it, not that it downloads. The words are in the [UI design guide](docs/contributing/ui-design.md#one-word-for-each-thing).

One UI for everything: the Vue web UI, on Nuxt UI, is the server's UI and the desktop app's; build UI features there only.

Each area has a `README.md` for people and a `CLAUDE.md` with its own rules, which applies when working there: read it before changing code in that area. The guides in [docs/contributing](docs/contributing) are the rules for everyone, Claude too: [development](docs/contributing/development.md), [architecture](docs/contributing/architecture.md), [coding](docs/contributing/coding.md), [UI design](docs/contributing/ui-design.md), [testing](docs/contributing/testing.md) and [releasing](docs/contributing/releasing.md). An area's `CLAUDE.md` adds how things are built there. [ROADMAP.md](ROADMAP.md) has what's planned; keep it current instead of lists elsewhere. The guides for users and plugin authors are in [docs](docs/README.md): a change to what they say, such as a setting's name, changes them too. A changelog is written for the first stable release, not before.

## The machine

Work goes on wherever the repository is cloned. What to install is in [development](docs/contributing/development.md). After cloning, set the repo-local identity (below, under *Commits*). On a machine with the .NET SDK, run `dotnet` itself. On a Linux server with Docker and no display:

- **No .NET SDK there, on purpose:** run every `dotnet` command as `build/dotnet.sh <args>`, which runs it in a container on the repository. Don't install the SDK.
- **Node.js is on it** (nvm) for the web UI.
- **The desktop app runs here only in a container on a virtual display** ([how](src/Desktop/CLAUDE.md)), on Linux; its window tests render headless.
- **Go easy on its CPU:** run no tests on it (see [how to work](#how-to-work)), and build only what a change needs, such as the one project whose generated files it changes, in the background, with the output in a file.

What builds and tests everything, when the user asks for it:

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
npm --prefix src/Server/Naqel.Web ci
for step in generate check test build; do npm --prefix src/Server/Naqel.Web run $step; done
```

Every other command is in the guides and in its area's `README.md` and `CLAUDE.md`.

## How to work

- **One topic at a time, with tests.** The user reviews when a topic is done, not each change; report then.
- **Branch, then merge, no pull requests:** branch from `main` for each topic, commit, merge it into `main` with a merge commit (`git merge --no-ff`), push `main`, and delete the branch.
- **CI runs the tests, not the machine you work on:** whatever the change, write or change its tests, but run none locally: no unit, web UI or browser tests. Push, then check CI's result, and fix a red run at once. A change is done once CI is green; report what it said. This goes before what an area's `CLAUDE.md` says about running tests.
- **Commits:** the repository is public. Use the repo-local identity (`61435433+Proless@users.noreply.github.com`) and no AI attribution or co-author lines. One commit per topic, each meant to build and pass on its own. Don't tag or publish unless asked.
- **What a change needs** is the checklist in [CONTRIBUTING.md](CONTRIBUTING.md#what-every-change-needs): no warnings, tests, contracts and generated files current, the area's `README.md` and `CLAUDE.md` current, no secrets.
- **No backward compatibility until the first public release:** Naqel is still in development, with no users to keep working. Don't keep old code, functions, addresses or settings alongside their replacements, and don't add redirects, fallbacks or migrations for older versions: change every caller and the tests together, and remove what's replaced. The releases so far, such as `0.1.0-preview`, are for testing only, not the first public release. This holds until the user explicitly says otherwise, whatever is released meanwhile; only then does keeping older versions working count.
- **Decisions are the user's:** ask before choosing a framework, a dependency, a layout or anything else costly to undo.
- **CI** builds and tests on Linux and Windows (`.github/workflows/ci.yml`, and `plugins.yml` for the plugins); check the run with `gh api`. Races and platform behaviour often show only on Linux; where a failure can't be understood from CI's logs, ask before reproducing it locally with `NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test …`.
- **Releases** are CI's ([releasing](docs/contributing/releasing.md)): each push to `main` that passes replaces the edge build, and a tag `v<version>` is a release, which only the user decides on. A plugin in [plugins](plugins/CLAUDE.md) is released alone, by its own tag `<folder>-v<version>`, also only the user's decision. What installs Naqel is in [deploy](deploy/CLAUDE.md).
- **Format:** run `dotnet format whitespace Naqel.slnx` and `dotnet format style Naqel.slnx --severity warn` (for the plugins, `plugins/Plugins.slnx`) before committing C#; CI's `format` job fails otherwise. Every text file is LF in every checkout, on Windows too (`.gitattributes`).
- **Dependabot** opens pull requests for newer dependencies each week. The user decides about each; CI's result says whether it works.
