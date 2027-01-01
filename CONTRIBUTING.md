# Contributing to Naqel

Thanks for helping. Naqel is MIT-licensed, and so is what you contribute.

| Guide | What it says |
|---|---|
| [Development](docs/contributing/development.md) | What to install, and how to build, run and test Naqel on Windows and Linux |
| [Architecture](docs/contributing/architecture.md) | How Naqel is put together, and where to find what |
| [Coding](docs/contributing/coding.md) | Where code goes and how it's written |
| [UI design](docs/contributing/ui-design.md) | How the UI looks, behaves and speaks |
| [Testing](docs/contributing/testing.md) | Which tests a change needs, and how to run them |
| [Releasing](docs/contributing/releasing.md) | Versions, edge builds, releases and packages |
| [Roadmap](ROADMAP.md) | What's planned, and what isn't |

## Before you start

Small fixes are welcome as they are. For anything bigger, such as a new feature, a new dependency, or a change to the API, the plugin contracts or the layout, open an issue first, so the approach is agreed before the work.

## How a change gets in

1. **Branch** from `main`, named after the change, such as `fix-resume-etag`.
2. **Commit** one topic at a time, each building and passing the tests on its own. The first line says what the commit does, in the imperative (`Add the web UI's frame`), and the rest says why, when that isn't obvious.
3. **Open a pull request** against `main` and fill in its form.
4. **CI must be green,** and the maintainer reviews it. Answer with new commits, and rebase when `main` has moved on.
5. **The maintainer merges it,** keeping its commits.

The maintainer merges their own branches directly, under the same rules.

## What every change needs

- [ ] **It builds without warnings,** on Linux and Windows.
- [ ] **It's tested,** and each new test was [seen failing](docs/contributing/testing.md#what-makes-a-good-test) without the change.
- [ ] **It's in the right place,** as the [coding guide](docs/contributing/coding.md#where-code-goes) says.
- [ ] **What's generated is current:** the [public API lists](docs/contributing/development.md#a-public-api), and the [API description and the web UI's types](docs/contributing/development.md#the-servers-api).
- [ ] **What's written is current:** the guides, and the `README.md` and `CLAUDE.md` of the area it changes.
- [ ] **The version is raised:** it's higher than the last release's, and so is the plugin contracts' own when they changed ([versions](docs/contributing/releasing.md#versions)).
- [ ] **It's safe:** the [security rules](docs/contributing/coding.md#security) are kept.
- [ ] **UI changes are shown** in screenshots, and what no test can see was [tried by hand](docs/contributing/testing.md#by-hand).

## Reporting a bug or asking for a feature

Use the forms for [a bug](https://github.com/Proless/Naqel/issues/new?template=bug.yml) or [a feature](https://github.com/Proless/Naqel/issues/new?template=feature.yml). A security problem is reported privately, as [SECURITY.md](SECURITY.md) says.
