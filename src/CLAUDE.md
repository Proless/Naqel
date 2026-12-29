# src

Rules for every project under `src`; each group's `CLAUDE.md` adds its own.

- **Build rules:** warnings are errors, `AnalysisMode=Recommended`, and every public member needs XML docs. Use `ConfigureAwait(false)` in library and app code.
- **Public API:** projects that track it (`TrackPublicApi` isn't `false`: the libraries (`Naqel.Abstractions` with the plugin contracts), `Naqel.Contracts`, `Naqel.Client`) list every public member in `PublicAPI.Unshipped.txt`. A change fails with RS0016/RS0017 until `pwsh build/Sync-PublicApi.ps1` (run until it reports no changes) updates the list; review the diff for members made public by mistake.
- **Where code goes:** behaviour belongs below the UIs (App), never in a UI alone. Local I/O with no dependencies stays in `Naqel.Core`; every remote protocol or service gets its own package or plugin built only on the public contracts. Resolvers are core abstractions; there is no registry.
- **No Apple platforms:** Windows and Linux only; don't add code for macOS or iOS.
- **Versions:** each part has its own: the app's (the desktop app, the server and `src/App`) in `src/Directory.Build.props`, the libraries' (`Naqel.Core`, `Naqel.Http`, `Naqel.WebDav`) in `src/Libraries/Directory.Build.props`, and `Naqel.Abstractions`' and each plugin's in its project; the suffix (`preview`) is shared. Raise a part's version when it changes after a release: `build/release.py check`, in CI, fails otherwise, and `build/release.py pending` lists the parts with unreleased changes. Each part is released by its own tag, which `build/release.py` lists. `Naqel.Abstractions`' version is the plugin contracts', by semantic versioning: a change that breaks a plugin raises the major version, an addition the minor one; a plugin built against it runs on the same major version and no older (`PluginContract.Supports`).
- **README:** a user-visible change updates the group's `README.md`.
