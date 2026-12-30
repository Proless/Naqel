# Deploy

What installs Naqel. [Releasing](../docs/contributing/releasing.md) says how it's built and published; [installing](../docs/install.md) is the guide for users.

| Folder | What |
|---|---|
| `docker` | The server's image for linux/amd64 and linux/arm64 (`Dockerfile`), an example for Docker Compose, a test that runs an image as a user would (`smoke-test.sh`), and the web UI's browser tests against one (`e2e-web.sh`) |
| `linux` | The server as a systemd service (`naqel-server.service`, its settings `naqel-server.conf`, and `install-server.sh`, which installs, updates and removes it), and the desktop app's menu entry |
| `windows` | The desktop app's installer, for Inno Setup, and its icon |

```bash
docker build -f deploy/docker/Dockerfile -t naqel:dev .
dotnet pack plugins/Plugins.slnx --output artifacts/plugins   # which both tests install
deploy/docker/smoke-test.sh naqel:dev
deploy/docker/e2e-web.sh naqel:dev                      # all browser tests
deploy/docker/e2e-web.sh naqel:dev files.spec.ts:20     # what follows the image is Playwright's
```
