#!/usr/bin/env bash
# Runs dotnet in a container on this repository, for a machine without the .NET SDK, such as a Linux server with
# Docker. The image is tools/docker/sdk.Dockerfile; NuGet's packages and the SDK's home are kept between runs in
# ~/.cache/naqel-sdk. Runs as the calling user, so bin and obj belong to them.
#
#   tools/dotnet.sh build Naqel.slnx
#   tools/dotnet.sh test --project tests/Naqel.Application.Tests
#   NAQEL_DOCKER_ARGS="-p 5080:5080" tools/dotnet.sh run --project src/Naqel.Server
#   tools/dotnet.sh --shell              # a shell in the container, with pwsh for tools/Sync-PublicApi.ps1
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
image=naqel-sdk:10.0
home="${XDG_CACHE_HOME:-$HOME/.cache}/naqel-sdk"
mkdir -p "$home"

# Cached after the first time, so this takes a moment only when the Dockerfile changed
docker build --quiet --tag "$image" --file "$repo/tools/docker/sdk.Dockerfile" "$repo/tools/docker" >/dev/null

# The current folder when it's in the repository, which is the only folder the container sees
workdir="$PWD"
case "$workdir/" in "$repo"/*) ;; *) workdir="$repo" ;; esac

tty=()
if [ -t 0 ] && [ -t 1 ]; then tty=(--tty); fi

command=(dotnet "$@")
if [ "${1:-}" = "--shell" ]; then command=(bash "${@:2}"); fi

# shellcheck disable=SC2086 # NAQEL_DOCKER_ARGS holds several arguments
exec docker run --rm --interactive "${tty[@]}" \
    --user "$(id -u):$(id -g)" \
    --env HOME=/home/naqel --env DOTNET_CLI_TELEMETRY_OPTOUT=1 --env DOTNET_NOLOGO=1 \
    --volume "$home:/home/naqel" \
    --volume "$repo:$repo" --workdir "$workdir" \
    ${NAQEL_DOCKER_ARGS:-} \
    "$image" "${command[@]}"
