# src

How code is written is in the [coding guide](../docs/contributing/coding.md). Rules for every project under `src`; each group's `CLAUDE.md` adds its own.

- **Build rules:** warnings are errors, `AnalysisMode=Recommended`, and every public member needs XML docs. Use `ConfigureAwait(false)` in library and app code.
- **Public API:** projects that track it (`TrackPublicApi` isn't `false`: the libraries (`Naqel.Abstractions` with the plugin contracts), `Naqel.Contracts`, `Naqel.Client`) list every public member in `PublicAPI.Unshipped.txt`. A change fails with RS0016/RS0017 until `pwsh build/Sync-PublicApi.ps1` (run until it reports no changes) updates the list; review the diff for members made public by mistake.
- **Where code goes:** behaviour belongs below the UIs (App), never in a UI alone. Local I/O with no dependencies stays in `Naqel.Core`; every remote protocol or service gets its own package or plugin built only on the public contracts. Resolvers are core abstractions; there is no registry.
- **No Apple platforms:** Windows and Linux only; don't add code for macOS or iOS.
- **Versions:** the apps and the libraries have the one in `src/Directory.Build.props`. Each plugin has its own (`VersionPrefix` in its project), raised when it, a library it carries or a package it uses changes, or the contracts' major version does. `Naqel.Abstractions` has its own too, that of the plugin contracts, by semantic versioning: a change that breaks a plugin raises the major version, an addition the minor one; a plugin built against it runs on the same major version and no older (`PluginContract.Supports`). Set no version in any other project. `build/release.py check`, in CI, fails when something changed since the last release and its version isn't higher; [releasing](../docs/contributing/releasing.md) says the rest.
- **README:** a user-visible change updates the group's `README.md`.
