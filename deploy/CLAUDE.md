# deploy

- **The image's build context is the repository's root;** BuildKit reads `Dockerfile.dockerignore` beside the Dockerfile, not a `.dockerignore` at the root. A file at the root the build needs must be in the Dockerfile's `COPY`.
- **Each platform has a NuGet cache of its own** in the Dockerfile: they are built at once, and break a cache they share.
- **No `RUN` in the Dockerfile's last stage,** so the arm64 image builds without emulation.
- The image runs as `$APP_UID` (1654) on port 8080, with `/data` and `/files` its own.
- **The image's target `full`** adds the plugins' packages from the build context `plugins`; the last stage, without them, is what's built unless a target is named.
- `build/package.py` puts the packages together from here, and runs on Windows too, which has no file rights: it gives them by what a file is.
- The installer's `AppId` never changes, or an update installs beside the old version. Uninstalling removes only what points to that copy of Naqel (autostart, `magnet:`, `.torrent`), written by `src/Desktop/Naqel.Desktop/Integration`: keep the two together.
- `naqel.ico` is `src/Server/Naqel.Web/src/assets/logo.svg` at six sizes, as is `AppIcon.cs`; change them together.
- `*.env` files are ignored by Git, so none is part of a package.
