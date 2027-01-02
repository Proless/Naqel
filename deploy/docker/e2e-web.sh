#!/usr/bin/env bash
# Runs the web UI's browser tests (src/Server/Naqel.Web/e2e) against the server's Docker image, several at once, with
# Playwright's own image to drive Chromium. Each worker has two servers of its own without a password: one, and one for
# the tests that change downloads, with folders to copy between. The others are one spec's each: a server with a password,
# one a test gives a password, one whose plugins the tests change, one as it's first started, without any, an OpenSSH server for SFTP locations, a Samba server
# for SMB locations and Apache for WebDAV. Screenshots and failures go to src/Server/Naqel.Web/test-results. Needs only docker,
# and the plugins' packages, in artifacts/plugins unless NAQEL_PLUGIN_PACKAGES names another folder, the only source of plugins
# the servers have.
#
#   dotnet pack plugins/Plugins.slnx --output artifacts/plugins
#   docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/e2e-web.sh naqel:dev
#
# What follows the image is Playwright's, such as the specs to run: deploy/docker/e2e-web.sh naqel:dev rules files.spec.ts:20
set -euo pipefail

image="${1:-naqel:dev}"
shift || true
# One core is left for the servers; more than four workers gain nothing
cores="$(nproc)"
workers="${NAQEL_WORKERS:-$((cores > 4 ? 4 : cores > 1 ? cores - 1 : 1))}"
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
web="$repo/src/Server/Naqel.Web"
playwright="mcr.microsoft.com/playwright:v$(node -p "require('$web/package-lock.json').packages['node_modules/@playwright/test'].version" 2>/dev/null \
    || python3 -c "import json;print(json.load(open('$web/package-lock.json'))['packages']['node_modules/@playwright/test']['version'])")-noble"
run="naqel-e2e-$$"
files="$(mktemp -d)"
results="$web/test-results"

cleanup() {
    docker ps -aq --filter "name=^$run-" | xargs -r docker rm -f >/dev/null 2>&1 || true
    docker network rm "$run" >/dev/null 2>&1 || true
    # The folders the servers made in it are their user's, so a container deletes them
    docker run --rm -v "$files:/files" "$playwright" find /files -mindepth 1 -delete >/dev/null 2>&1 || true
    rm -rf "$files"
}
trap cleanup EXIT

rm -rf "$results" && mkdir -p "$results"
mkdir "$files/packages"
cp "${NAQEL_PLUGIN_PACKAGES:-$repo/artifacts/plugins}"/*.nupkg "$files/packages"
chmod -R a+rX "$files/packages"
docker network create "$run" >/dev/null

# Every plugin, for all the servers but the one as it's first started
all="Naqel.Plugin.BitTorrent,Naqel.Plugin.WebDav,Naqel.Plugin.Sftp,Naqel.Plugin.Smb,Naqel.Plugin.Ntfy,Naqel.Plugin.Gotify,Naqel.Plugin.Webhook,Naqel.Plugin.YtDlp,Naqel.Plugin.RealDebrid"
serve() {
    local name="$1"
    shift
    docker run -d --name "$run-$name" --network "$run" -v "$files/packages:/plugins:ro" -e NAQEL_PLUGINSOURCES__0=/plugins -e NAQEL_PLUGINS="$all" "$@" "$image" >/dev/null
}

for ((worker = 0; worker < workers; worker++)); do
    # A file to copy, and a folder to copy it to, both for the server's own user
    mkdir -p "$files/$worker/in" "$files/$worker/out"
    head -c 2097152 /dev/urandom > "$files/$worker/in/hello.bin"
    chmod -R 777 "$files/$worker"
    serve "open-$worker" -v "$files/$worker:/e2e"
    serve "actions-$worker" -v "$files/$worker:/e2e"
done
serve protected -e NAQEL_PASSWORD=e2e-password
serve fresh
serve plugins
serve new -e NAQEL_PLUGINS=

# A plugin to install as the user's own: one that server has installed by the time it answers
for _ in $(seq 60); do
    docker cp "$run-plugins:/data/plugins/Naqel.Plugin.Ntfy" "$files/own-plugin" >/dev/null 2>&1 && break
    sleep 1
done
[ -e "$files/own-plugin/plugin.json" ] || { echo "the server installed no plugins" >&2; docker logs "$run-plugins" 2>&1 | tail -20 >&2; exit 1; }

# An SSH server with SFTP, whose key the tests get too
servers="$(dirname "${BASH_SOURCE[0]}")/../../build/storage-servers"
docker build --quiet --tag naqel-e2e-sftp - < "$servers/sftp.Dockerfile" >/dev/null
docker run -d --name "$run-sftp" --network "$run" naqel-e2e-sftp >/dev/null
sftp_key="$(docker exec "$run-sftp" cat /key)"
sftp_host_key="$(docker exec "$run-sftp" ssh-keygen -l -E sha256 -f /etc/ssh/ssh_host_ed25519_key.pub | cut -d' ' -f2)"

# A Samba server; its log is only looked at when a test fails
docker build --quiet --tag naqel-e2e-smb - < "$servers/smb.Dockerfile" >/dev/null
docker run -d --name "$run-smb" --network "$run" naqel-e2e-smb >/dev/null

# A WebDAV server
docker build --quiet --tag naqel-e2e-webdav - < "$servers/webdav.Dockerfile" >/dev/null
docker run -d --name "$run-webdav" --network "$run" naqel-e2e-webdav >/dev/null

# The tests run on a copy of what they need of the web project, with only the packages they use, in the versions it has.
# Their results are copied out at the end: Chromium can't save a download in a folder Docker Desktop shares from Windows
packages="$(docker run --rm -v "$web/package-lock.json:/lock.json:ro" "$playwright" node -p \
    "['@playwright/test', 'axe-core'].map((name) => name + '@' + require('/lock.json').packages['node_modules/' + name].version).join(' ')")"
status=0
docker run --rm --network "$run" --ipc=host \
    -e NAQEL_WORKERS="$workers" -e NAQEL_OPEN="http://$run-open-{worker}:8080" -e NAQEL_ACTIONS="http://$run-actions-{worker}:8080" \
    -e NAQEL_PROTECTED="http://$run-protected:8080" -e NAQEL_FRESH="http://$run-fresh:8080" -e NAQEL_PLUGINS="http://$run-plugins:8080" -e NAQEL_NEW="http://$run-new:8080" -e NAQEL_PASSWORD=e2e-password \
    -e NAQEL_SFTP="$run-sftp" -e NAQEL_SFTP_KEY="$sftp_key" -e NAQEL_SFTP_HOST_KEY="$sftp_host_key" -e NAQEL_SMB="$run-smb" -e NAQEL_WEBDAV="http://$run-webdav" \
    -e NAQEL_APP_PAGE=/AppPage.cs -v "$repo/src/Desktop/Naqel.Desktop/Host/AppPage.cs:/AppPage.cs:ro" \
    -e NAQEL_OWN_PLUGIN=/own-plugin -v "$files/own-plugin:/own-plugin:ro" -e NAQEL_RESULTS=/tmp/results -v "$web:/web:ro" -v "$results:/results" "$playwright" \
    bash -c 'mkdir -p /e2e/src/lib /tmp/results && cd /e2e && cp -r /web/e2e /web/playwright.config.ts . && cp /web/src/lib/about.ts src/lib/ \
        && npm install --no-audit --no-fund --no-update-notifier --loglevel=error '"$packages"' && { npx playwright test "$@"; status=$?; cp -r /tmp/results/. /results; exit "$status"; }' bash "$@" || status=$?
if [ "$status" -ne 0 ]; then
    for name in $(docker ps -a --filter "name=^$run-" --format '{{.Names}}'); do
        echo "--- ${name#"$run-"}'s log" && docker logs "$name" 2>&1 | tail -20
    done
fi
exit "$status"
