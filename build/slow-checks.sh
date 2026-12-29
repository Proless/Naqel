#!/usr/bin/env bash
# Says which of CI's slow checks a commit needs, as storages=true|false and packages=true|false: those whose code changed
# since the commit given, which passed them, or all of them without one, or with one that isn't there.
#
#   build/slow-checks.sh edge      # what changed since the last edge build
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

since="${1:-}"
[ -z "$since" ] || git rev-parse --quiet --verify "$since^{commit}" >/dev/null || since=
needed() {
    local name="$1"
    shift
    if [ -z "$since" ] || ! git diff --quiet "$since" HEAD -- "$@"; then echo "$name=true"; else echo "$name=false"; fi
}

# build/test-storage-servers.sh: the storages, and what saves torrents to them
needed storages \
    src/Libraries src/Plugins/Naqel.Plugin.{BitTorrent,Sftp,Smb,WebDav} src/App/Naqel.Manager \
    tests/Libraries tests/Plugins/Naqel.Plugin.BitTorrent.Tests \
    build/dotnet.sh build/sdk.Dockerfile build/storage-servers build/test-storage-servers.sh \
    Directory.Packages.props global.json .github/workflows/ci.yml

# build/test-packages.sh and Test-Packages.ps1: what makes and installs the packages, and what decides what's in them
needed packages \
    build/package.py build/test-packages.sh build/Test-Packages.ps1 deploy/linux deploy/windows \
    'src/**.csproj' '*.props' '*.targets' global.json .github/workflows/ci.yml
