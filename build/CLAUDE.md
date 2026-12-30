# build

- `dotnet.sh` mounts the repository at the same path, so `obj` files and the OpenAPI description it writes are valid for both. Run long test runs in the background and read the output from a file; piping into `grep` buffers until the end.
- Its container can't see paths outside the repository and `~/.cache/naqel-sdk` (mounted as `/home/naqel`), so give the server a data folder under `/home/naqel` when running it.
- `release.py` reads the version and the plugin contracts' own, and checks them against the last `v*` tag; CI runs `check` on every push and `suffix <tag>` on a tag. `plugin <tag>` finds a plugin by its folder's name in the tag, for `plugins.yml`. The suffix (`dev`, `edge.<run>`, a preview's, or none) is given to a build as `-p:VersionSuffix=`.
- `check-released-plugins.py` fails when the contracts no longer have what a released plugin uses: keep it, or raise the major version in `src/Libraries/Contracts.props`. Try it on packages of your own with `--from <folder>`.
- `slow-checks.sh` names the folders and files whose changes need each slow check: add there whatever else a storage, or making a package, comes to depend on.
- `package.py` publishes an app with .NET in it and packs it; `test-packages.sh` and `Test-Packages.ps1` install the results. The names of its files are in links, so keep them.
- `Sync-PublicApi.ps1` builds and parses RS0016/RS0017; run it until it reports no changes, then review the diff.
