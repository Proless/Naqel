# src/Plugins

- `Directory.Build.props` here sets net10.0, no public API list (a plugin's API is the contract it implements), and packing only with `-p:PackPlugins=true`. A project adds only its title, description, tags (`naqel-plugin naqel-contract-1`) and the `AddPluginFiles` target that puts its assemblies, without `Naqel.Core` and `Naqel.Plugins`, in `plugin/`.
- Reference `Naqel.Plugins` with `Private="false"`: the host brings it.
- A plugin is built only on public contracts: the libraries' and `Naqel.Plugins`. Protocol logic belongs in a library package (`src/Libraries`), the plugin only registers it.
- **Coming with Naqel:** `Bundled.targets`, imported by the desktop app and the server, builds each plugin in its `BundledPlugin` items before the host and packs it into the host's `plugins` folder after the build (and its publish folder), with `NoBuild`, into folders of the host's own so hosts built at once don't share files.
- Tests: `tests/App/Naqel.Manager.Tests/HttpPluginTests.cs` loads the HTTP plugin's build output from a folder, as the host does; the Docker smoke test checks the image's is loaded from the first start.
