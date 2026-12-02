#!/usr/bin/env bash
# Runs the web UI's browser tests (src/Server/Naqel.Web/e2e) against the server's Docker image: one server without a
# password, with folders to copy between, one more like it for the tests that change downloads, one with a password,
# one a test gives a password, and one with the HTTP plugin installed and loaded, and Playwright's own image to drive
# Chromium, all on a network of their own. Screenshots and failures go to src/Server/Naqel.Web/test-results. Needs only docker.
#
#   docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/e2e-web.sh naqel:dev
set -euo pipefail

image="${1:-naqel:dev}"
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
web="$repo/src/Server/Naqel.Web"
playwright="mcr.microsoft.com/playwright:v$(node -p "require('$web/package-lock.json').packages['node_modules/@playwright/test'].version" 2>/dev/null \
    || python3 -c "import json;print(json.load(open('$web/package-lock.json'))['packages']['node_modules/@playwright/test']['version'])")-noble"
run="naqel-e2e-$$"
files="$(mktemp -d)"
results="$web/test-results"

cleanup() {
    docker rm -f "$run-open" "$run-actions" "$run-protected" "$run-fresh" "$run-plugins" >/dev/null 2>&1 || true
    docker network rm "$run" >/dev/null 2>&1 || true
    rm -rf "$files"
}
trap cleanup EXIT

# A file to copy, and a folder to copy it to, both for the server's own user
mkdir -p "$files/in" "$files/out"
head -c 2097152 /dev/urandom > "$files/in/hello.bin"
chmod -R 777 "$files"
rm -rf "$results" && mkdir -p "$results"

docker network create "$run" >/dev/null
docker run -d --name "$run-open" --network "$run" -v "$files:/e2e" "$image" >/dev/null
docker run -d --name "$run-actions" --network "$run" -v "$files:/e2e" "$image" >/dev/null
docker run -d --name "$run-protected" --network "$run" -e NAQEL_PASSWORD=e2e-password "$image" >/dev/null
docker run -d --name "$run-fresh" --network "$run" "$image" >/dev/null
docker run -d --name "$run-plugins" --network "$run" "$image" >/dev/null

# The plugins server installs the HTTP plugin from the image's feed, and loads it on starting again
docker run --rm --network "$run" "$playwright" node -e "
    const base = 'http://$run-plugins:8080'
    ;(async () => {
        for (let tries = 0; !(await fetch(base + '/api/info').then((r) => r.ok, () => false)); tries++) {
            if (tries > 120) throw new Error('The plugins server did not answer')
            await new Promise((resolve) => setTimeout(resolve, 500))
        }
        const installed = await fetch(base + '/api/v1/plugins/Naqel.Http.Plugin/install', { method: 'POST' })
        if (!installed.ok) throw new Error('Installing the HTTP plugin failed: ' + installed.status + ' ' + (await installed.text()))
    })()"
docker restart "$run-plugins" >/dev/null

# The tests run on a copy of the web project, with its packages installed in the container, not the one here
status=0
docker run --rm --network "$run" --ipc=host \
    -e NAQEL_OPEN="http://$run-open:8080" -e NAQEL_ACTIONS="http://$run-actions:8080" -e NAQEL_PROTECTED="http://$run-protected:8080" -e NAQEL_FRESH="http://$run-fresh:8080" -e NAQEL_PLUGINS="http://$run-plugins:8080" -e NAQEL_PASSWORD=e2e-password \
    -e NAQEL_RESULTS=/results -v "$web:/web:ro" -v "$results:/results" "$playwright" \
    bash -c "mkdir /e2e && cd /web && tar --exclude=node_modules --exclude=test-results -cf - . | tar -xf - -C /e2e && cd /e2e \
        && npm ci --no-audit --no-fund --loglevel=error && npx playwright test" || status=$?
if [ "$status" -ne 0 ]; then
    echo "--- the open server's log" && docker logs "$run-open" 2>&1 | tail -20
    echo "--- the protected server's log" && docker logs "$run-protected" 2>&1 | tail -20
fi
exit "$status"
