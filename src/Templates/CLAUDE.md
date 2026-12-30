# src/Templates

- `naqel-plugin/` is what `dotnet new naqel-plugin` makes, and the example of [Writing a plugin](../../docs/plugins/writing.md), which quotes it: change both together. It's not in the solution and takes none of its properties; only `build/test-plugin-template.sh` builds it, from the packages, as an author would.
- `ABSTRACTIONS_VERSION`, `NAQEL_VERSION` and `XUNIT_VERSION` in its projects are filled in as `Naqel.Templates` is packed. The namespace is a symbol of its own (`PLUGIN_NAMESPACE`), as a name such as `my-plugin` isn't one.
- Keep it small: only `Naqel.Abstractions`, one setting, one message, one language.
