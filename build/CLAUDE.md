# build

- On the Linux server this repository is worked on, there's no .NET SDK on the machine, on purpose: run every `dotnet` command through `build/dotnet.sh`, and don't install the SDK. Node.js is on the machine (nvm) for the web UI.
- `dotnet.sh` mounts the repository at the same path, so `obj` files and the OpenAPI description it writes are valid for both. Run long test runs in the background and read the output from a file; piping into `grep` buffers until the end.
- Its container can't see paths outside the repository and `~/.cache/naqel-sdk` (mounted as `/home/naqel`), so give the server a data folder under `/home/naqel` when running it.
- Keep the scripts LF (`.gitattributes`); a CRLF shell script doesn't run.
- `Sync-PublicApi.ps1` builds and parses RS0016/RS0017; run it until it reports no changes, then review the diff.
