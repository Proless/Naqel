# Releasing

Each part has its own version: the app's (the server and the desktop app) in `src/Directory.Build.props`, which also holds the shared suffix (`VersionSuffix`), the libraries' (`Naqel.Core`, `Naqel.Http`) in `src/Libraries/Directory.Build.props`, and `Naqel.Abstractions`' and each plugin's in its project. Until CI releases each on its own, a release is the app's: pushing a tag `v<version>`, the app's version, which the libraries' must match for now, makes CI build, test and publish the packages, `Naqel.Abstractions` at its own version, to nuget.org, and the server's Docker image to GitHub's container registry as `ghcr.io/proless/naqel`, for linux/amd64 and linux/arm64.

## Once

- On nuget.org, under your name, *Trusted Publishing*: add a policy for the repository owner `Proless`, the repository `Naqel`, the workflow file `ci.yml` and the environment `nuget`. CI publishes through it with no stored key: the `publish` job trades GitHub's token for a key that lasts an hour ([trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)). The workflow names the policy's owner by profile name, `Proless`; another owner changes it there.

## Each release

1. Check that `main` is green in CI, on Linux and Windows.
2. Run the soak test on both runtimes (.NET Framework only on Windows) and check that it reports no wrong results:

   ```bash
   dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net10.0 -- --minutes 10
   dotnet run --project tests/Libraries/Naqel.Soak -c Release -f net48 -- --minutes 10
   ```

3. Raise the version of each part that changed (`Naqel.Abstractions` by semantic versioning: the major version for a change that breaks plugins), and give its section in `CHANGELOG.md` the release date. While releases are previews, which aren't tagged `latest`, put the version in the image's name in `deploy/docker/compose.yaml`, `README.md` and `docs/guides/deployment.md`.
4. Move every line of each project's `PublicAPI.Unshipped.txt` into its `PublicAPI.Shipped.txt`, below the `#nullable enable` line, so later changes to that API show up as changes.
5. Commit, push `main`, then tag and push the tag:

   ```bash
   git tag v0.1.0-preview
   git push origin v0.1.0-preview
   ```

6. CI checks that the tag matches the package version, then publishes. Packages on nuget.org can be unlisted but never deleted, so a broken release is fixed with a new version.
7. The image is tagged with the version, such as `0.1.0-preview`, and also `latest` unless the version is a prerelease. After the first release, check on the repository's Packages page that `naqel` is public and linked to the repository; the image's source label links it, so it takes the repository's visibility.
