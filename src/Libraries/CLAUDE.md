# src/Libraries

`Naqel.Core` (namespace `Naqel`: the transfer engine, contracts, resolvers, storages in `Naqel.Storage`, `Naqel.Files`, `Naqel.Streams`) and `Naqel.Http` (HTTP sources and targets, `BearerTokenHandler`, `ChunkedUploadTarget`, HTTP resolvers). `Compat` holds polyfills compiled into each library on netstandard. `README.md` here is the packages' readme on NuGet, for library users; keep it about using the packages.

- **Targets:** netstandard2.0, netstandard2.1 and net8.0, with the same API (`Directory.Build.props` here). Consumers need C# 9 or later. A newer .NET API needs a fallback in `Compat` or a `#if`.
- **Dependencies:** none on net8.0 beyond the BCL; netstandard gets only the packages in `Directory.Build.props`. Don't add `ILogger`, Polly or DI to the core; diagnostics are `ActivitySource` and `Meter` (`NaqelDiagnostics`).
- **Design:** [docs/architecture/libraries.md](../../docs/architecture/libraries.md) explains the engine, the contracts and the guarantees section 8 lists; a change to them updates it and keeps a test per guarantee.
- **Tests:** `tests/Libraries/Naqel.Core.Tests` for both libraries, on .NET 10 and .NET Framework 4.8 (Windows); run the netstandard2.1 build with `-f net10.0 -p:NaqelTarget=netstandard2.1`. Prefer in-memory sources and targets and fake `HttpMessageHandler`s; add property-based cases (CsCheck) for engine behaviour. When HTTP behaviour changes, also run the samples or `tests/Libraries/Naqel.Soak` against real servers.
- **Changelog:** every user-visible change goes into `CHANGELOG.md`, which is about these packages.
