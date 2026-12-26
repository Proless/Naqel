#!/usr/bin/env bash
# Runs the web UI's browser tests (src/Server/Naqel.Web/e2e) against the server's Docker image: one server without a
# password, with folders to copy between, one more like it for the tests that change downloads, one with a password,
# one a test gives a password, and one for the tests that change its plugins, an OpenSSH server for SFTP locations,
# a Samba server for SMB locations, and Playwright's own image to drive Chromium, all on a network of their own. Screenshots and failures go to src/Server/Naqel.Web/test-results. Needs only docker.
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
    docker rm -f "$run-open" "$run-actions" "$run-protected" "$run-fresh" "$run-plugins" "$run-sftp" "$run-smb" >/dev/null 2>&1 || true
    docker network rm "$run" >/dev/null 2>&1 || true
    # The folders the servers made in it are their user's, so a container deletes them
    docker run --rm -v "$files:/files" "$playwright" find /files -mindepth 1 -delete >/dev/null 2>&1 || true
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

# The tests run on a copy of the web project, with its packages installed in the container, not the one here
status=0
docker run --rm --network "$run" --ipc=host \
    -e NAQEL_OPEN="http://$run-open:8080" -e NAQEL_ACTIONS="http://$run-actions:8080" -e NAQEL_PROTECTED="http://$run-protected:8080" -e NAQEL_FRESH="http://$run-fresh:8080" -e NAQEL_PLUGINS="http://$run-plugins:8080" -e NAQEL_PASSWORD=e2e-password \
    -e NAQEL_SFTP="$run-sftp" -e NAQEL_SFTP_KEY="$sftp_key" -e NAQEL_SFTP_HOST_KEY="$sftp_host_key" -e NAQEL_SMB="$run-smb" \
    -e NAQEL_RESULTS=/results -v "$web:/web:ro" -v "$results:/results" "$playwright" \
    bash -c "mkdir /e2e && cd /web && tar --exclude=node_modules --exclude=test-results -cf - . | tar -xf - -C /e2e && cd /e2e \
        && npm ci --no-audit --no-fund --loglevel=error && npx playwright test" || status=$?
if [ "$status" -ne 0 ]; then
    echo "--- the open server's log" && docker logs "$run-open" 2>&1 | tail -20
    echo "--- the protected server's log" && docker logs "$run-protected" 2>&1 | tail -20
    echo "--- the SMB server's log" && docker logs "$run-smb" 2>&1 | tail -20
fi
exit "$status"
