# src/Templates

- `naqel-plugin/` is what `dotnet new naqel-plugin` makes, and the example of [Writing a plugin](../../docs/plugins/writing.md), which quotes it: change both together. It's not in the solution and takes none of its properties; only `build/test-plugin-template.sh` builds it, from the packages, as an author would.
- `CONTRACTS_VERSION`, `NAQEL_VERSION` and `XUNIT_VERSION` in its projects are filled in as `Naqel.Templates` is packed. The namespace is a symbol of its own (`PLUGIN_NAMESPACE`), as a name such as `my-plugin` isn't one.
- Its workflow, `.github/workflows/plugin.yml`, publishes on a tag. The script runs the build job's steps of a line each as they're written there, so keep them so.
- Keep it small: only `Naqel.Plugins`, one setting, one message, one language.
