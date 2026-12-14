# Contributing to Naqel

Thanks for helping. This page says how a change gets into Naqel and what it needs to be accepted. Naqel is MIT-licensed, and so is what you contribute.

## Before you start

- **Read what's decided:** the [requirements](docs/requirements/srs.md) say what Naqel must do, and the [architecture](docs/architecture/app.md) how it's built, with the phases still to come.
- **Talk first about anything big:** open an issue for a new feature, a new dependency, or a change to a contract, the API or the layout, so the approach is agreed before the work.
- **Set up:** [development](docs/guides/development.md) lists what you need and how to build and run every part; [testing](docs/guides/testing.md) how to run the tests.

## How a change gets in

A contributor's change reaches `main` through a pull request; the maintainer merges their own branches into `main` directly, once they pass the same checks.

1. **Branch** from `main`, named after the change, such as `web-ui-downloads` or `fix-resume-etag`. A change that builds on another open pull request branches from that one, and its pull request targets that branch.
2. **Commit** one topic per commit, each building and passing the tests on its own. A message has a short summary in the imperative (`Add the web UI's frame`, `Keep the server's assembly name Naqel.Server`), and a body saying why, when that isn't obvious.
3. **Open a pull request** against `main`, filling in the [template](.github/pull_request_template.md): what changes and why, the requirements it touches, how it was tested, and screenshots for UI changes.
4. **CI must be green:** builds and tests on Linux and Windows, the web UI's checks, the Docker image's smoke and browser tests.
5. **Review:** the maintainer reviews it; answer with new commits on the branch. When `main` moves on, rebase onto it.
6. **Merging** is the maintainer's, keeping the topic commits: rebase and merge, or a merge commit, not squash.

## What every change needs

A pull request is ready when:

- [ ] **It builds without warnings** (warnings are errors) on Linux and Windows.
- [ ] **It's tested:** new behaviour has tests, and each new test was seen failing with the bug it guards against planted, then passing. Behaviour of the app goes in the contract tests (`NaqelContractTests`), which run in-process and over the server's API.
- [ ] **It's in the right place:** behaviour below the UIs, never in a UI alone; local I/O without dependencies in `Naqel.Core`, every remote protocol or service in its own package or plugin; no code for Apple's platforms.
- [ ] **Its contracts are up to date:** the public API lists (`pwsh build/Sync-PublicApi.ps1`), and for the server's API the OpenAPI description and the web UI's generated types (`npm run generate`).
- [ ] **Its docs are up to date:** the area's `README.md` and `CLAUDE.md`, the guides for changed commands, the architecture docs for a changed design, the [SRS](docs/requirements/srs.md) for new requirements or a changed status, and [CHANGELOG.md](CHANGELOG.md) for changes to the libraries' packages.
- [ ] **Its versions are raised:** a part that changed since its release has a newer version than that release (`python3 build/release.py check`, which CI runs).
- [ ] **It's safe:** no secrets in code, logs or tests' output; secrets kept encrypted or hashed; nothing sent anywhere without the user asking.
- [ ] **UI changes are shown:** screenshots from the headless window tests or the browser tests; what can't be tested headless, such as the title bar's dragging, tried by hand on Windows and Linux.

## Code style

- **C#:** nullable on, file-scoped namespaces, XML docs on every public member, `ConfigureAwait(false)` outside UI code, one type per file where it's public. Names and comments say what something is for the user, in plain English. The analyzers in `src/Directory.Build.props` are the rules.
- **TypeScript and Vue:** `<script setup lang="ts">`, Nuxt UI's components themed by the design tokens (no hard-coded colours, sizes or shadows), following [the UI design guidelines](docs/guides/ui-design.md) and their review checklist, no hand-written API types (they're generated), logic that can be tested without a browser in plain modules with Vitest tests next to them.
- **Files** are UTF-8 with LF in the repository; shell scripts stay LF on every system.

## Reporting a bug or asking for a feature

Use the issue forms: [a bug](https://github.com/Proless/Naqel/issues/new?template=bug.yml) with what you did, what happened and what you expected, your platform and Naqel's version; [a feature](https://github.com/Proless/Naqel/issues/new?template=feature.yml) with the problem it solves. A security problem goes privately, as [SECURITY.md](SECURITY.md) says.
