# Docker

The Naqel Server image: the server with its web UI built in, for linux/amd64 and linux/arm64.

| File | What |
|---|---|
| `Dockerfile` | Builds the image from the repository's root: the web UI with Node, the server with the plugins that come with it with the SDK, onto ASP.NET Core's runtime image |
| `Dockerfile.dockerignore` | What the build leaves out of its context: build output, packages, history |
| `compose.yaml` | An example for running it with Docker Compose |
| `smoke-test.sh` | Runs an image as a user would, and checks it works down to a download over HTTP into a mounted folder |
| `e2e-web.sh` | Runs the web UI's browser tests against an image, with Playwright's image, several at once: for each worker two open servers with folders to copy between, and one server with a password, one a test gives a password, one whose plugins the tests change, and an SSH and a Samba server for locations. What follows the image are Playwright's arguments, such as the specs to run; `NAQEL_WORKERS` sets how many run at once |

```bash
docker build -f deploy/docker/Dockerfile -t naqel:dev .
deploy/docker/smoke-test.sh naqel:dev
deploy/docker/e2e-web.sh naqel:dev
docker run -d -p 8080:8080 -v naqel-data:/data -v /srv/downloads:/downloads -e NAQEL_PASSWORD='a long password' naqel:dev
```

Releases are published as `ghcr.io/proless/naqel`, tagged with their version; `compose.yaml` names the latest release's. `ghcr.io/proless/naqel:main` is what's on `main`, for linux/amd64, replaced with every push before its tests have run: only for trying it out. Running it for real, with a reverse proxy, permissions and backups, is in [deployment](../../docs/guides/deployment.md).
