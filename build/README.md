# Build tooling

| File | What |
|---|---|
| `dotnet.sh` | Runs any `dotnet` command in a container on the repository, for a machine with Docker but without the .NET SDK |
| `sdk.Dockerfile` | `dotnet.sh`'s image: the .NET 10 SDK with fontconfig, for the headless window tests |
| `Sync-PublicApi.ps1` | Brings each project's `PublicAPI.Unshipped.txt` in line with its code |
| `test-storage-servers.sh` | Runs what every storage guarantees against real servers in containers, OpenSSH, Samba, Apache and rclone, and whole torrents on them while they're killed and come back; their images are in `storage-servers/` (the browser tests use them too); CI runs it |
| `update-ytdlp-sites.py` | Renews what the yt-dlp plugin knows of yt-dlp, the sites and the options, from the newest yt-dlp, which it downloads and checks; before a release of the plugin |
| `check-links.py` | Checks that every relative link in the Markdown files resolves, anchors included; CI runs it |

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
NAQEL_DOCKER_ARGS="-p 127.0.0.1:5080:5080" build/dotnet.sh run --project src/Server/Naqel.Server -- --urls http://0.0.0.0:5080
build/dotnet.sh --shell                     # a shell in the container
pwsh build/Sync-PublicApi.ps1               # or: build/dotnet.sh --shell -c "pwsh build/Sync-PublicApi.ps1"
```

`dotnet.sh` runs as your user, mounts the repository at its own path, and keeps NuGet's packages and the SDK's home in `~/.cache/naqel-sdk`; `NAQEL_DOCKER_ARGS` adds options to `docker run`. See [development](../docs/guides/development.md).

What MSBuild and the SDK look for stays at the repository's root: `Naqel.slnx`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` (every package version) and `dotnet-tools.json` (`dotnet-ef`).
