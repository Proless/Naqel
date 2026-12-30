# Build tooling

| File | What |
|---|---|
| `dotnet.sh` | Runs any `dotnet` command in a container on the repository, for a machine with Docker but without the .NET SDK |
| `sdk.Dockerfile` | `dotnet.sh`'s image: the .NET 10 SDK with fontconfig, for the headless window tests |
| `Sync-PublicApi.ps1` | Brings each project's `PublicAPI.Unshipped.txt` in line with its code |
| `test-storage-servers.sh` | Runs what every storage guarantees against real servers in containers, OpenSSH, Samba, Apache and rclone, and whole torrents on them while they're killed and come back; their images are in `storage-servers/`; CI runs it where `slow-checks.sh` says so |
| `test-plugin-template.sh` | Makes a plugin from the template with the packages in a folder, builds, tests and packs it, and has a server load it; CI runs it on Linux |
| `check-released-plugins.py` | Gets the last version of each plugin from nuget.org and has the plugin host load those for this major version of the contracts; CI runs it on Linux |
| `update-ytdlp-sites.py` | Renews what the yt-dlp plugin knows of yt-dlp, the sites and the options, from the newest yt-dlp, which it downloads and checks; before a release of the plugin |
| `release.py` | Naqel's version, and whether it's high enough for what changed; and what a plugin's release needs, from its tag. The workflows run it |
| `package.py` | Makes the packages people install, into `artifacts` ([which](../docs/contributing/releasing.md#the-packages)) |
| `test-packages.sh`, `Test-Packages.ps1` | Install those for Linux, in containers, and for Windows, and check they work; CI runs them where `slow-checks.sh` says so |
| `slow-checks.sh` | Says which of CI's two slow checks, the storages on real servers and installing the packages, are needed for what changed since a commit |
| `check-links.py` | Checks that every relative link in the Markdown files resolves, anchors included; CI runs it |

```bash
build/dotnet.sh build Naqel.slnx
build/dotnet.sh test --solution Naqel.slnx
NAQEL_DOCKER_ARGS="-p 127.0.0.1:5080:5080" build/dotnet.sh run --project src/Server/Naqel.Server -- --urls http://0.0.0.0:5080
build/dotnet.sh --shell                     # a shell in the container
pwsh build/Sync-PublicApi.ps1               # or: build/dotnet.sh --shell -c "pwsh build/Sync-PublicApi.ps1"
```

`dotnet.sh` runs as your user, mounts the repository at its own path, and keeps NuGet's packages and the SDK's home in `~/.cache/naqel-sdk`; `NAQEL_DOCKER_ARGS` adds options to `docker run`.

What MSBuild and the SDK look for stays at the repository's root: `Naqel.slnx`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` (every package version) and `dotnet-tools.json` (`dotnet-ef`).
