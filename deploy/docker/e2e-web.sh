#!/usr/bin/env bash
# Runs the web UI's browser tests (src/Server/Naqel.Web/e2e) against the server's Docker image, several at once, with
# Playwright's own image to drive Chromium. Each worker has two servers of its own without a password: one, and one for
# the tests that change downloads, with folders to copy between. The others are one spec's each: a server with a password,
# one a test gives a password, one whose plugins the tests change, an OpenSSH server for SFTP locations and a Samba server
# for SMB locations. Screenshots and failures go to src/Server/Naqel.Web/test-results. Needs only docker.
#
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
docker network create "$run" >/dev/null

serve() {
    local name="$1"
    shift
    docker run -d --name "$run-$name" --network "$run" "$@" "$image" >/dev/null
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

# An SSH server with SFTP, whose user me signs in with the password secret or the key it made, which the tests get
docker build --quiet --tag naqel-e2e-sftp - >/dev/null <<'DOCKERFILE'
FROM alpine:3.21
RUN apk add --no-cache openssh-server openssh-sftp-server openssh-keygen \
    && ssh-keygen -A \
    && adduser -D me && echo 'me:secret' | chpasswd \
    && mkdir -p /home/me/.ssh /home/me/upload && ssh-keygen -q -t ed25519 -N '' -C e2e -f /key \
    && cp /key.pub /home/me/.ssh/authorized_keys && chown -R me:me /home/me && chmod 700 /home/me/.ssh
CMD ["/usr/sbin/sshd", "-D", "-e"]
DOCKERFILE
docker run -d --name "$run-sftp" --network "$run" naqel-e2e-sftp >/dev/null
sftp_key="$(docker exec "$run-sftp" cat /key)"
sftp_host_key="$(docker exec "$run-sftp" ssh-keygen -l -E sha256 -f /etc/ssh/ssh_host_ed25519_key.pub | cut -d' ' -f2)"

# A Samba server, whose user me signs in with the password secret to the share media, and to sealed, the same encrypted.
# Its log is only looked at when a test fails
docker build --quiet --tag naqel-e2e-smb - >/dev/null <<'DOCKERFILE'
FROM alpine:3.21
RUN apk add --no-cache samba-server samba-common-tools \
    && adduser -D me && mkdir /media/share && chown me /media/share \
    && printf '%s\n' '[global]' 'server role = standalone server' 'server min protocol = SMB2_02' 'map to guest = never' \
        '[media]' 'path = /media/share' 'read only = no' 'valid users = me' \
        '[sealed]' 'path = /media/share' 'read only = no' 'valid users = me' 'smb encrypt = required' > /etc/samba/smb.conf \
    && printf 'secret\nsecret\n' | smbpasswd -a -s me
CMD ["smbd", "--foreground", "--no-process-group", "--debug-stdout"]
DOCKERFILE
docker run -d --name "$run-smb" --network "$run" naqel-e2e-smb >/dev/null

# The tests run on a copy of what they need of the web project, with only the packages they use, in the versions it has
packages="$(docker run --rm -v "$web/package-lock.json:/lock.json:ro" "$playwright" node -p \
    "['@playwright/test', 'axe-core'].map((name) => name + '@' + require('/lock.json').packages['node_modules/' + name].version).join(' ')")"
status=0
docker run --rm --network "$run" --ipc=host \
    -e NAQEL_WORKERS="$workers" -e NAQEL_OPEN="http://$run-open-{worker}:8080" -e NAQEL_ACTIONS="http://$run-actions-{worker}:8080" \
    -e NAQEL_PROTECTED="http://$run-protected:8080" -e NAQEL_FRESH="http://$run-fresh:8080" -e NAQEL_PLUGINS="http://$run-plugins:8080" -e NAQEL_PASSWORD=e2e-password \
    -e NAQEL_SFTP="$run-sftp" -e NAQEL_SFTP_KEY="$sftp_key" -e NAQEL_SFTP_HOST_KEY="$sftp_host_key" -e NAQEL_SMB="$run-smb" \
    -e NAQEL_RESULTS=/results -v "$web:/web:ro" -v "$results:/results" "$playwright" \
    bash -c 'mkdir -p /e2e/src/lib && cd /e2e && cp -r /web/e2e /web/playwright.config.ts . && cp /web/src/lib/about.ts src/lib/ \
        && npm install --no-audit --no-fund --no-update-notifier --loglevel=error '"$packages"' && npx playwright test "$@"' bash "$@" || status=$?
if [ "$status" -ne 0 ]; then
    for name in $(docker ps -a --filter "name=^$run-" --format '{{.Names}}'); do
        echo "--- ${name#"$run-"}'s log" && docker logs "$name" 2>&1 | tail -20
    done
fi
exit "$status"
