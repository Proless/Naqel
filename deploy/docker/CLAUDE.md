# deploy/docker

- The build context is the repository's root: `docker build -f deploy/docker/Dockerfile .`. BuildKit reads `Dockerfile.dockerignore` next to it, not a `.dockerignore` at the root.
- **Stages:** `web` (Node, the web UI), `build` (the SDK on the build machine's platform, publishing for the target's runtime identifier from `TARGETARCH`), and the runtime image, in which nothing runs, so arm64 builds without emulation. Keep it that way: no `RUN` in the final stage.
- **Restoring is cached** by copying the project files and `Directory.*.props` first; a new project the server needs must be added to that list, or the restore fails.
- The image runs as `$APP_UID` (1654), on port 8080, with `/data` and `/downloads` owned by it; `NAQEL_DATA` points at the data, and `NAQEL_DEFAULTLOCATION` makes `/downloads` the first location. Publishing puts the plugins that come with Naqel in `/app/plugins` (`src/Plugins/Bundled.targets`), which restoring needs copied in with the project files.
- **Checking a change** is CI's, which runs `smoke-test.sh` and `e2e-web.sh` on a fresh build. Both clean up their containers, volumes and networks.
- Publishing to `ghcr.io/proless/naqel` is in `.github/workflows/ci.yml`: releases by the `image` job, on `v*` tags only, and what's on `main` as `:main` by the `main-image` job, on every push, without waiting for the tests.
