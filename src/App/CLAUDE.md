# src/App

The app's core. All projects are net10.0; `Naqel.Plugins`, `Naqel.Contracts` and `Naqel.Client` keep public API lists (not packed yet), the others don't.

- **The contracts are the boundary:** the UIs, the server's API and `Naqel.Client` use only `INaqel`. A new operation or event means: the contract and its XML docs, `NaqelApp`'s implementation, the server's endpoint (`src/Server`), `NaqelClient`'s call, the OpenAPI description and the web UI's generated types, the contract tests, and the SRS.
- **Errors:** an operation that can't be done throws `NaqelException` with a `NaqelErrorCode`; `Naqel.Application/Errors.cs` maps what the manager and plugins throw. Never let another exception type out of `NaqelApp`.
- **Data:** the plugin contracts' records (`JobInfo`, `InteractionRequest`, `SettingDefinition`) are reused in the contracts. Everything must round-trip through `NaqelJson`; add a case to `ContractJsonTests` for new data.
- **Events:** published through `EventHub`; subscribing starts at once, and a subscriber that falls behind gets `FellBehind`.
- **Database:** a schema change is a migration: `dotnet ef migrations add <Name> --project src/App/Naqel.Data --framework net10.0 --output-dir Migrations`. Secrets go through `ISecretProtector`, never plain.
- **Plugins:** the plugin contract's version is `PluginContract.Version`; changing the plugin contracts incompatibly raises it. Plugins load and unload while Naqel runs (ADR-0021): read what they register from `PluginHost.Current` or the live registries, never keep copies of it or of the options it was handed over in, or an unloaded plugin can't leave memory (`PluginRuntimeTests` checks it).
- **Tests:** `tests/App/Naqel.Manager.Tests` (fake engines, real files, the plugin host and catalog), `tests/App/Naqel.Application.Tests` (`NaqelContractTests`: the app through `INaqel` on a real database). `NaqelContractTests` also runs through `NaqelClient` against a server in `tests/Server`, so a behaviour test written there covers both implementations. `tests/App/Naqel.TestPlugin` is loaded from a folder, never referenced.
