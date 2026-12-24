# Releasing

Each part of Naqel has its own version and is released on its own, by its own tag, only when it changed:

| Part | Version in | Tag | Publishes |
|---|---|---|---|
| The app | `src/Directory.Build.props` | `v<version>` | the server's Docker image to `ghcr.io/proless/naqel`, for linux/amd64 and linux/arm64 |
| The libraries | `src/Libraries/Directory.Build.props` | `libraries/v<version>` | `Naqel.Core` and `Naqel.Http` to nuget.org |
| The plugin contracts | `src/Libraries/Naqel.Abstractions/Naqel.Abstractions.csproj` | `abstractions/v<version>` | `Naqel.Abstractions` to nuget.org |
| A plugin | its project, such as `src/Plugins/Naqel.Plugin.Http/Naqel.Plugin.Http.csproj` | `plugins/<name>/v<version>`, such as `plugins/http/v0.2.0-preview` | the plugin to nuget.org, where the app's catalog finds it |

The suffix, such as `preview`, is everyone's: `VersionSuffix` in `src/Directory.Build.props`. `build/release.py` knows the parts: `check` fails, in CI too, when a part changed since its last release but its version wasn't raised above it, so a release never publishes a version that's out already; `pending` lists the parts with changes since their release; `packages <tag>` says what a tag publishes, after checking it against the part's version. A part's changes are its projects' folders and those of the projects they reference, as their packages carry them: the HTTP plugin changes with `Naqel.Http`. The app changes with anything in `src` or `deploy/docker`, as it brings everything.

`Naqel.Abstractions` follows semantic versioning, which plugins depend on: a change that breaks a plugin, or a library built on the contracts, raises the major version, and plugins have to be rebuilt and released for it; an addition raises the minor one, and plugins built before go on working. Release `Naqel.Abstractions` before the libraries or plugins that need its new version, and the app with them.

## Once

- On nuget.org, under your name, *Trusted Publishing*: add a policy for the repository owner `Proless`, the repository `Naqel`, the workflow file `ci.yml` and the environment `nuget`. CI publishes through it with no stored key: the `publish` job trades GitHub's token for a key that lasts an hour ([trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)). The workflow names the policy's owner by profile name, `Proless`; another owner changes it there.

## Each release

1. Check that `main` is green in CI, on Linux and Windows.
2. For the libraries, run the soak test on both runtimes (.NET Framework only on Windows) and check that it reports no wrong results:

   ```bash
   dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net10.0 -- --minutes 10
   dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net48 -- --minutes 10
   ```

3. For the yt-dlp plugin, renew the sites and options that come with it, `python3 build/update-ytdlp-sites.py` (Linux on x64), list in `ExtraOptions` what new options a user may give, and run its tests.
4. See what's to release with `python3 build/release.py pending`; each part's version was raised with its first change after its release. Give the libraries' and `Naqel.Abstractions`' sections in `CHANGELOG.md` the release date. While releases are previews, which aren't tagged `latest`, put the app's version in the image's name in `deploy/docker/compose.yaml`, `README.md` and `docs/guides/deployment.md`.
5. For each part released with a public API list (the libraries and `Naqel.Abstractions`), move every line of its project's `PublicAPI.Unshipped.txt` into its `PublicAPI.Shipped.txt`, below the `#nullable enable` line, so later changes to that API show up as changes.
6. Commit, push `main`, then tag each part to release and push its tag, the contracts first:

   ```bash
   git tag abstractions/v1.0.0-preview && git push origin abstractions/v1.0.0-preview
   git tag plugins/http/v0.1.3-preview && git push origin plugins/http/v0.1.3-preview
   git tag v0.1.4-preview && git push origin v0.1.4-preview
   ```

7. For each tag, CI builds and tests everything, checks that the tag matches its part's version, and publishes that part only. Packages on nuget.org can be unlisted but never deleted, and publishing a version nuget.org has already fails, so a broken release is fixed with a new version.
8. The app's image is tagged with the version, such as `0.1.0-preview`, and also `latest` unless the version is a prerelease. After the first release, check on the repository's Packages page that `naqel` is public and linked to the repository; the image's source label links it, so it takes the repository's visibility.
