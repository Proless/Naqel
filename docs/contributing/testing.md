# Testing guide

Every change comes with tests. CI runs them on Linux and Windows for every pull request, and a change is done once CI is green.

## Which test to write

| For | Write | In |
|---|---|---|
| a rule, a calculation, a parser | a unit test, or a property-based one (CsCheck) where many inputs matter | the project's tests under `tests` |
| something the app does, whatever the UI | a contract test in `NaqelContractTests`, which runs through the server's API, on the same app the desktop app is | `tests/Server/Naqel.Server.Tests/Contracts` |
| an endpoint, an error, access | a server test, on the server as it runs in production | `tests/Server/Naqel.Server.Tests` |
| a plugin | a test on `FakeNaqel` ([how](../plugins/writing.md#testing)), against a fake of its service | the plugin's `tests` in `plugins` |
| the desktop app's window and system integration | a headless window test | `tests/Desktop/Naqel.Desktop.Tests` |
| the web UI's logic | a Vitest test beside the file | `src/Server/Naqel.Web/src` |
| what only a browser shows | a check in a Playwright test that's on that page already | `src/Server/Naqel.Web/e2e` |

Choose the first that can show the fault: the further down the table, the slower the test.

**Each behaviour is tested once,** there, and not again further down. The contract tests check the app, the API and the client in one, so nothing they check is checked again in the browser. Before writing a test, look for one that's there already:

- One that gets to the same place gets another check, rather than a second test that starts from nothing.
- Another case of a `[Theory]` has to be able to fail while the others pass. Kinds of storage, torrent or file are only multiplied with each other where the one changes what the other does.
- The browser has one path through each feature, as the user takes it, and accessibility, phones and Arabic. Wording, checks of what's typed and what's shown of which data are unit tests.
- A `[Theory]` has a case for each way it can go wrong, about four, and more only for what guards security or content.
- A test that others cover is deleted. What guards against lost data, broken security or a transfer that doesn't go on where it stopped stays, also where it overlaps.

[The tests' readme](../../tests/README.md) lists the projects.

## What makes a good test

- **It has been seen failing.** Put the fault in, watch the test fail, and take the fault out again. A test that has never failed proves nothing.
- **It checks what the user or the caller gets,** not how the code gets there, so it survives a refactoring.
- **Its name says what's true:** `A_queued_transfer_can_be_paused_and_never_starts_until_resumed`.
- **It needs nothing from outside:** no internet, no accounts, nothing left from another test. Services are fakes in the test's own process.
- **It never waits for a fixed time.** It waits for a condition, with a limit, and says what it found when the limit is reached.
- **It lets the system choose its ports,** and keeps its files in a temporary folder of its own.
- **It runs beside the others,** as they all run at once.

A fault that's fixed gets a test that would have caught it. A test that fails now and then is a fault too: find out why, and never just run it again or raise its limit.

## Running them

All of them, one project, or one class:

```bash
dotnet test --solution Naqel.slnx
dotnet test --solution plugins/Plugins.slnx
dotnet test --project tests/App/Naqel.Manager.Tests
dotnet test --project tests/Server/Naqel.Server.Tests --filter-class "*AccessTests"
npm --prefix src/Server/Naqel.Web test
```

With coverage:

```bash
dotnet test --solution Naqel.slnx --coverage --coverage-output-format cobertura
```

When a property-based test fails, it prints a seed that replays it.

### Against real storage servers

What every kind of storage promises is also tested against OpenSSH, Samba, Apache and rclone in containers. It needs Docker and a Linux shell:

```bash
build/test-storage-servers.sh
```

### In a browser

The Playwright tests in `src/Server/Naqel.Web/e2e` run against the server's Docker image, in containers a script starts and removes. It needs Docker and a Linux shell:

```bash
docker build -f deploy/docker/Dockerfile -t naqel:dev .
deploy/docker/e2e-web.sh naqel:dev                    # all of them, with the plugins in artifacts/plugins
deploy/docker/e2e-web.sh naqel:dev files.spec.ts      # or one file
```

Screenshots, and what failed, are in `src/Server/Naqel.Web/test-results`. The README's pictures are two of them: after a change to what they show, copy `screenshots/readme-light.png` and `readme-dark.png` to `docs/images/transfers-light.png` and `transfers-dark.png`.

### Faults that show only on Linux, or only sometimes

Run the test in a container with few processors, several times:

```bash
NAQEL_DOCKER_ARGS="--cpus=2" build/dotnet.sh test --project tests/Desktop/Naqel.Desktop.Tests
```

## By hand

Some things no test here can see. After a change that touches them, try them on Windows and on Linux, and say in the pull request what you tried and where. [Development](development.md#4-run-it) says how to run both apps on data of their own.

| Changed | Try |
|---|---|
| The desktop app's window | Moving, resizing, maximizing, and closing it to the tray; opening it again; light and dark |
| The system integration | A notification, starting with the system, opening a `magnet:` link and a `.torrent` file, with Naqel running and not |
| The desktop app with only servers | The first start's question; no server, one and its removal; saving a server's file and folder; turning this computer on and off under *Settings* › *Desktop* |
| The page as an app's | No browser menu, developer tools, reload, print, search or zoom; no address in the corner when pointing at a link; no hand as the pointer; no selecting outside fields; copy and paste in fields |
| The desktop app on a server | Adding a server, switching to it and back, and the server going away and coming back |
| Transfers | A large download: pause it, quit Naqel, start it again and resume it. It goes on where it stopped |
| BitTorrent | A Linux distribution's torrent, from its magnet link and from its `.torrent` file |
| The web UI | The page in light and dark, on a narrow window (375px), in Arabic, and with the keyboard alone |

## What CI runs

[ci.yml](../../.github/workflows/ci.yml) runs on each push and pull request and weekly, and so does [codeql.yml](../../.github/workflows/codeql.yml). The plugins have [plugins.yml](../../.github/workflows/plugins.yml), which builds and tests them all on Linux and Windows when one of them changes, or what they're made of or tested in, and alone the one that's [released](releasing.md#a-plugins-release).

- **version**: checks the versions, and names the one the others build.
- **build**, on Linux and Windows: builds everything but the plugins, runs every .NET test, and on Linux checks the generated files and the links, tests and builds the web UI, packs the packages, makes a plugin from the [template](../plugins/writing.md) with them, which a server then has to load, and loads the plugins last released with the contracts as they are now.
- **format**: checks that the C# code is written as `.editorconfig` says.
- **storages**: the tests against real storage servers, where the code of the storages or of what saves to them changed.
- **packages**: makes what people install, on Linux and Windows, and, where what makes or installs it changed, installs and starts it.
- **image**: builds the server's Docker image, runs it as a user would, and runs the browser tests against it; in a pull request it also builds it for both platforms.
- **publish-…**: after all of these, publishes [edge builds and releases](releasing.md).
- **CodeQL**: looks for security problems.

The two slow checks, the storages and installing the packages, look at what changed since the last edge build (`build/slow-checks.sh`), and always run for a release and weekly. So an edge build may have a fault in its installer that only the weekly run finds; a release can't.
