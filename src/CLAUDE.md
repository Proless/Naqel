# src

Rules for every project under `src`; each group's `CLAUDE.md` adds its own.

- **Build rules:** warnings are errors, `AnalysisMode=Recommended`, and every public member needs XML docs. Use `ConfigureAwait(false)` in library and app code.
- **Public API:** projects that track it (`TrackPublicApi` isn't `false`: the libraries, `Naqel.Plugins`, `Naqel.Contracts`, `Naqel.Client`) list every public member in `PublicAPI.Unshipped.txt`. A change fails with RS0016/RS0017 until `pwsh build/Sync-PublicApi.ps1` (run until it reports no changes) updates the list; review the diff for members made public by mistake.
- **Where code goes:** behaviour belongs below the UIs (App), never in a UI alone (ADR-0004). Local I/O with no dependencies stays in `Naqel.Core`; every remote protocol or service gets its own package or plugin built only on the public contracts. Resolvers are core abstractions; there is no registry (ADR-0003).
- **No Apple platforms:** Windows and Linux only; don't add code for macOS or iOS (ADR-0005).
- **Versions:** one version for everything, in `src/Directory.Build.props`.
- **Docs:** a user-visible change updates the group's `README.md`, the architecture doc where it describes the design, the SRS's status, and `CHANGELOG.md` for the libraries.
