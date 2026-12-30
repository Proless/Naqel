# Releasing

GitHub builds, tests and publishes everything; nothing is published from anyone's computer. [ci.yml](../../.github/workflows/ci.yml) does it.

## Versions

Naqel has one version, which the desktop app, the server, the libraries and what plugin authors use, `Naqel.Plugins.Testing` and the template (`Naqel.Templates`), share. It's in `src/Directory.Build.props`, follows [semantic versioning](https://semver.org), and is the one being worked towards, so it's always higher than the last release's.

Two things have a version of their own.

**The contracts**, `Naqel.Abstractions` and `Naqel.Plugins`, share one, in `src/Libraries/Contracts.props`. It says which plugins fit: a change that breaks a plugin raises the major version, an addition the minor one. They're published with the rest when it's new. CI loads the plugins last released for this major version with the contracts as they are now (`build/check-released-plugins.py`), so a break can't go unnoticed.

**Each plugin** has one in its project file. It's raised only when the plugin changes: its own code, a library it carries, such as `Naqel.Http`, or a package it uses, or when the contracts have a new major version, for which it's built anew. A release publishes only the plugins that are new, always without a suffix, also with a preview of Naqel, and a new version of Naqel leaves the others as they are. Whether a plugin fits a Naqel is never read from its version, but from the version of the contracts it's built against ([more](../plugins/writing.md#versions)).

The version of the app and the libraries, by build; a plugin's has the suffix only in the last two:

| Build | Version | From |
|---|---|---|
| Stable | `0.4.0` | the tag `v0.4.0` |
| Preview of a release | `0.4.0-preview.1` | the tag `v0.4.0-preview.1` |
| Edge | `0.4.0-edge.123` | every push to `main`, numbered by its CI run |
| On your computer | `0.4.0-dev` | any other build |

`python3 build/release.py check`, which CI runs, fails when something changed since the last release and the version, the contracts' own or a plugin's own isn't higher.

## Edge

Every push to `main` that passes all of CI replaces the last edge build: the pre-release [edge](https://github.com/Proless/Naqel/releases/tag/edge) with the packages, and the image `ghcr.io/proless/naqel:edge`. The libraries' and plugins' packages aren't published from there, as nothing can be deleted from nuget.org; they're among the run's artifacts. Its packages were installed by CI only where [what makes them changed](testing.md#what-ci-runs); a release's always are.

## A release

There's no stable release until what the [roadmap](../../ROADMAP.md) asks for is done; until then, only previews.

1. See that `main` is green, and try the edge build [by hand](testing.md#by-hand).
2. Tag that commit with the version in `src/Directory.Build.props`, and push the tag:

   ```bash
   git tag v0.4.0
   git push origin v0.4.0
   ```

3. CI builds and tests it again, and then publishes the image (as `0.4.0`, and `latest` for a stable one), the NuGet packages, and the release on GitHub with the packages, their checksums and a list of what changed. A tag that isn't the code's version fails at once.
4. Raise the version in `src/Directory.Build.props` to the next one, with the first change after it.

If a run fails halfway, run its failed jobs again. Never move a published tag: raise the version and release that.

Publishing to nuget.org needs no stored key. It uses [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), whose policy on nuget.org names this repository, the workflow `ci.yml` and the environment `nuget`, so renaming any of them breaks it.

## The packages

| Package | What it is |
|---|---|
| `naqel-desktop-windows-x64-setup.exe` | The installer, for the user alone and without administrator rights |
| `naqel-desktop-windows-x64.zip` | The same app to unpack anywhere |
| `naqel-desktop-linux-x64.deb` | For Debian 12, Ubuntu 22.04 and later |
| `naqel-desktop-linux-x64.tar.gz` | For other distributions, which need WebKitGTK 4.1 |
| `naqel-server-linux-x64.tar.gz`, `naqel-server-linux-arm64.tar.gz` | The server, with `install-server.sh`, which installs it as a systemd service |
| `naqel-server-windows-x64.zip` | The server to run by hand |

All of them have .NET in them. They aren't signed, so Windows warns about them.

To build one yourself, build the web UI, then name the app and the system; it lands in `artifacts`:

```bash
npm --prefix src/Server/Naqel.Web run build
python3 build/package.py server linux-x64
python3 build/package.py desktop win-x64      # on Windows
```

The installer also needs [Inno Setup](https://jrsoftware.org/isinfo.php), and the `.deb` `dpkg-deb`; without them those are left out. `build/test-packages.sh` installs the Linux packages in containers and tries them out, and `build/Test-Packages.ps1` the Windows ones on the computer it runs on.
