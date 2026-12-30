#!/usr/bin/env bash
# Does what the plugin guide (docs/plugins/writing.md) says with the packages in a folder: installs the template, makes a
# plugin from it, builds, tests and packs it, and installs the package in a server built from this repository, which has
# to load it and take its links. Needs the .NET SDK, curl and, for packages it doesn't have, nuget.org.
#
#   dotnet build Naqel.slnx
#   dotnet pack Naqel.slnx --no-build --configuration Debug --output artifacts/nuget
#   build/test-plugin-template.sh artifacts/nuget Debug
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

# .NET on Windows doesn't know Git Bash's paths
native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else echo "$1"; fi; }
packages="$(native "$(cd "$1" && pwd)")"
server="$(native "$PWD/src/Server/Naqel.Server/bin/${2:-Release}/net10.0/Naqel.Server.dll")"
work="$(native "$(mktemp -d)")"
running=
cleanup() {
    [ -z "$running" ] || { kill "$running" 2>/dev/null; wait "$running" 2>/dev/null; } || true
    rm -rf "$work" || true
}
trap cleanup EXIT
fail() { echo "FAILED: $*" >&2; [ ! -e "$work/server.log" ] || tail -30 "$work/server.log" >&2; exit 1; }

# A package cache of its own, as this version may be in the computer's from an earlier build
export NUGET_PACKAGES="$work/cache"
cat > "$work/nuget.config" <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="built" value="$packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="built"><package pattern="Naqel.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML

template=("$packages"/Naqel.Templates.*.nupkg)
[ -e "${template[0]}" ] || fail "there's no package of the template in $packages"
cd "$work"
dotnet new install "${template[0]}" --debug:custom-hive "$work/hive"
dotnet new naqel-plugin --name Acme.my-plugin --title "Files & more" --authors "Acme" --debug:custom-hive "$work/hive"
cd Acme.my-plugin
# What its workflow does on GitHub, up to publishing: the steps of a line each, as a tag of its version
sed -n 's/^ *-\{0,1\} *run: \(dotnet [bt].*\|dotnet pack.*\|test .*\)/\1/p' .github/workflows/plugin.yml > "$work/steps.sh"
[ "$(wc -l < "$work/steps.sh")" = 4 ] || fail "its workflow has other steps than expected: $(cat "$work/steps.sh")"
GITHUB_REF_NAME=v1.0.0 bash -euo pipefail "$work/steps.sh"
! GITHUB_REF_NAME=v1.0.1 bash -c "$(tail -1 "$work/steps.sh")" || fail "a tag of another version is released"
echo "made, built, tested and packed a plugin"

# The system picks a port, which the server says
dotnet "$server" --urls http://127.0.0.1:0 --data "$work/data" > "$work/server.log" 2>&1 &
running=$!
for _ in $(seq 1 60); do
    base="$(sed -n 's/.*Now listening on: \(http[^ ]*\).*/\1/p' "$work/server.log" | tr -d '\r')"
    [ -z "$base" ] && kill -0 "$running" 2>/dev/null || break
    sleep 1
done
[ -n "$base" ] || fail "the server didn't start"
curl -sf -X POST "$base/api/v1/plugins/install" -H 'content-type: application/octet-stream' --data-binary @artifacts/Acme.my-plugin.1.0.0.nupkg > "$work/installed.json" || fail "the plugin couldn't be installed"
curl -sf "$base/api/v1/plugins/Acme.my-plugin/settings" | grep -q '"repositories"' || fail "the plugin isn't loaded with its setting: $(cat "$work/installed.json")"
curl -sf "$base/api/v1/plugins" | grep -q '"Files & more"\|"Files \\u0026 more"' || fail "the plugin isn't listed by its name"
echo "a server installed and loaded it"
