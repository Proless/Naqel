#!/usr/bin/env bash
# Runs what every storage guarantees (StorageTests, WholeFileTests and WholeFilePropertyTests) against real servers in
# containers of its own: OpenSSH, Samba, and Apache and then rclone for WebDAV. Needs only Docker.
#
#   build/test-storage-servers.sh
#   build/test-storage-servers.sh --filter-class "*.StorageTests"
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
run="naqel-storage-$$"
files="$(mktemp -d)"
cleanup() {
    docker ps -aq --filter "name=^$run-" | xargs -r docker rm -f >/dev/null 2>&1 || true
    docker network rm "$run" >/dev/null 2>&1 || true
    # What the servers' own users made
    docker run --rm -v "$files:/files" alpine:3.21 find /files -mindepth 1 -delete >/dev/null 2>&1 || true
    rm -rf "$files"
}
trap cleanup EXIT

docker network create "$run" >/dev/null
for server in sftp smb webdav; do
    docker build --quiet --tag "naqel-e2e-$server" - < "$here/storage-servers/$server.Dockerfile" >/dev/null
done
mkdir "$files"/{sftp,smb,apache,rclone}
chmod 777 "$files" "$files"/*
start() { docker run -d --name "$run-$1" --network "$run" --network-alias "$1" "${@:2}" >/dev/null; }
start sftp -v "$files/sftp:/data" naqel-e2e-sftp
start smb -v "$files/smb:/media/share" naqel-e2e-smb
start apache -v "$files/apache:/dav" naqel-e2e-webdav
start rclone -v "$files/rclone:/dav" --entrypoint sh rclone/rclone:1.76 \
    -c "umask 000 && exec rclone serve webdav /dav --addr :80 --dir-cache-time 0"

if [ $# -eq 0 ]; then set -- --filter-class "*.StorageTests" --filter-class "*.WholeFile*"; fi
status=0
test_with() {
    NAQEL_DOCKER_ARGS="--network $run -v $files:/servers -e NAQEL_STORAGE_SERVERS=$1" \
        "$here/dotnet.sh" test --project "$here/../tests/Libraries/Naqel.Core.Tests" "${@:2}" || status=$?
}
echo "OpenSSH, Samba and Apache"
test_with "sftp://me:secret@sftp/data|/servers/sftp;smb://me:secret@smb/media|/servers/smb;http://apache/|/servers/apache" "$@"
echo "rclone"
test_with "http://rclone/|/servers/rclone" "$@"
exit "$status"
