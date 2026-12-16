# build

- On the Linux server this repository is worked on, there's no .NET SDK on the machine, on purpose: run every `dotnet` command through `build/dotnet.sh`, and don't install the SDK. Node.js is on the machine (nvm) for the web UI.
- `dotnet.sh` mounts the repository at the same path, so `obj` files and the OpenAPI description it writes are valid for both. Run long test runs in the background and read the output from a file; piping into `grep` buffers until the end.
- Its container can't see paths outside the repository and `~/.cache/naqel-sdk` (mounted as `/home/naqel`), so give the server a data folder under `/home/naqel` when running it.
- Keep the scripts LF (`.gitattributes`); a CRLF shell script doesn't run.
- `release.py` knows Naqel's parts (the app, the libraries, `Naqel.Abstractions`, each plugin), where each keeps its version, its tag (`v`, `libraries/v`, `abstractions/v`, `plugins/<name>/v`) and the packages it publishes; CI runs `check` on every push and `packages <tag>` on a tag. A new plugin under `src/Plugins` is a part by itself, with the folders of the projects it carries and of source it compiles in from elsewhere (`<Compile Include="..\…">`, such as `src/Plugins/Notifications`); another new part goes into `parts()`.
- `Sync-PublicApi.ps1` builds and parses RS0016/RS0017; run it until it reports no changes, then review the diff.
