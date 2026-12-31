#!/usr/bin/env bash
# Runs the server's Docker image as a user would, and checks it works: it answers, its password keeps others out, an
# API key lets an app in, the plugins it's told to install are loaded and /files is the default location from the
# first start, a folder mounted as the work folder is used from then on too, the web UI's files are sent compressed, a magnet link goes to BitTorrent, yt-dlp takes any link chosen for it, and a transfer downloads over HTTP into
# the folder mounted there. The download is the server's own OpenAPI description, so nothing outside is needed. Needs
# docker, curl and python3, and the plugins' packages, in artifacts/plugins unless NAQEL_PLUGIN_PACKAGES names another folder.
#
#   dotnet pack plugins/Plugins.slnx --output artifacts/plugins
#   docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/smoke-test.sh naqel:dev
#   deploy/docker/smoke-test.sh naqel:full full     # one with all plugins in it, which isn't told to install any
set -euo pipefail

image="${1:-naqel:dev}"
kind="${2:-}"
name="naqel-smoke-$$"
password="smoke-password"
files="$(mktemp -d)"
work="$(mktemp -d)"
cookies="$(mktemp)"
packages="$(mktemp -d)"
cp "${NAQEL_PLUGIN_PACKAGES:-$(dirname "${BASH_SOURCE[0]}")/../../artifacts/plugins}"/*.nupkg "$packages"
chmod 777 "$files" "$work"
chmod -R a+rX "$packages"
all="Naqel.Plugin.BitTorrent,Naqel.Plugin.WebDav,Naqel.Plugin.Sftp,Naqel.Plugin.Smb,Naqel.Plugin.Ntfy,Naqel.Plugin.Gotify,Naqel.Plugin.Webhook,Naqel.Plugin.YtDlp,Naqel.Plugin.RealDebrid"

cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
    docker volume rm "$name" >/dev/null 2>&1 || true
    # What Naqel made in the work folder is its own user's, whom only root can delete it for
    docker run --rm --user 0 --entrypoint rm -v "$work:/work" "$image" -rf /work/.naqel-work >/dev/null 2>&1 || true
    rm -rf "$files" "$work" "$cookies" "$packages"
}
trap cleanup EXIT

fail() {
    echo "FAILED: $*" >&2
    docker logs "$name" 2>&1 | tail -30 >&2
    exit 1
}

json() { python3 -c "import json,sys; v=json.load(sys.stdin); print($1)"; }

[ "$kind" = full ] && plugins=() || plugins=(-v "$packages:/plugins:ro" -e NAQEL_PLUGINSOURCES__0=/plugins -e NAQEL_PLUGINS="$all")
docker run -d --name "$name" -p 127.0.0.1::8080 -v "$name:/data" -v "$files:/files" -v "$work:/work" \
    "${plugins[@]}" -e NAQEL_PASSWORD="$password" -e NAQEL_WORKFOLDER=/work -e NAQEL_WORKFOLDERLIMIT=500GB "$image" >/dev/null
wait_until_up() {
    # The port on this side is picked anew at every start
    base="http://$(docker port "$name" 8080/tcp | head -1)"
    for _ in $(seq 1 60); do
        curl -sf "$base/api/info" >/dev/null && return 0
        sleep 1
    done
    fail "the server didn't answer at $base"
}

wait_until_up
echo "answers: $(curl -s "$base/api/info")"

# What the web UI's page loads, as a browser gets it and as it is
for asset in $(curl -s "$base/" | grep -oE '/assets/[^"]+\.(js|css)' | sort -u); do
    headers="$(curl -s -D - -o /dev/null -H 'accept-encoding: gzip, deflate, br' "$base$asset" | tr -d '\r')"
    grep -qix 'content-encoding: br' <<<"$headers" || fail "$asset isn't sent compressed: $headers"
    compressed=$((${compressed:-0} + $(curl -s -H 'accept-encoding: br' "$base$asset" | wc -c)))
    whole=$((${whole:-0} + $(curl -s "$base$asset" | wc -c)))
done
[ "${whole:-0}" -gt $((${compressed:-0} * 3)) ] || fail "the web UI's files aren't a third of their size compressed: ${compressed:-0} of ${whole:-0} bytes"
echo "sends the web UI's files compressed: $compressed of $whole bytes"

[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/api/v1/transfers")" = 401 ] || fail "transfers without a password or key weren't refused"
curl -sf -c "$cookies" -X POST "$base/api/v1/auth/sign-in" -H 'content-type: application/json' -d "{\"password\":\"$password\"}" \
    || fail "signing in with the password failed"
key="$(curl -sf -b "$cookies" -X POST "$base/api/v1/auth/keys" -H 'content-type: application/json' -d '{"name":"smoke"}' | json 'v["key"]')"
api=(-sf -H "authorization: Bearer $key" -H 'content-type: application/json')
echo "keeps others out, and made an API key"

# The plugins it was told to install, as their ids and states
plugins() { curl "${api[@]}" "$base/api/v1/plugins" | json 'sorted((p["id"], p["status"]) for p in v if not p["builtIn"])'; }
loaded="[('Naqel.Plugin.BitTorrent', 'Loaded'), ('Naqel.Plugin.Gotify', 'Loaded'), ('Naqel.Plugin.Ntfy', 'Loaded'), ('Naqel.Plugin.RealDebrid', 'Loaded'), ('Naqel.Plugin.Sftp', 'Loaded'), ('Naqel.Plugin.Smb', 'Loaded'), ('Naqel.Plugin.WebDav', 'Loaded'), ('Naqel.Plugin.Webhook', 'Loaded'), ('Naqel.Plugin.YtDlp', 'Loaded')]"
status="$(plugins)"
[ "$status" = "$loaded" ] || fail "the plugins it was told to install aren't loaded on the first start: $status"
location="$(curl "${api[@]}" "$base/api/v1/locations" | json '[(l["name"], l["settings"]["path"]) for l in v]')"
[ "$location" = "[('files', '/files')]" ] || fail "the first start didn't make /files the files location: $location"
default="$(curl "${api[@]}" "$base/api/v1/settings" | json 'v["defaultDestination"]')"
[ "$default" = "location://files/" ] || fail "files isn't the default location: $default"
worked="$(curl "${api[@]}" "$base/api/v1/settings/work-folder" | json '(v["path"], v["source"], v["limit"], v["problem"], v["available"] > 0)')"
[ "$worked" = "('/work', 'Configuration', 500000000000, None, True)" ] || fail "the folder mounted at /work isn't the work folder from the first start: $worked"
curl "${api[@]}" -X POST "$base/api/v1/settings/work-folder/test" -d '{"path":"/work"}' >/dev/null || fail "the work folder can't be used"
echo "works in the folder mounted at /work"
docker restart "$name" >/dev/null
wait_until_up
status="$(plugins)"
[ "$status" = "$loaded" ] || fail "the plugins it was told to install aren't loaded after a restart: $status"
kinds="$(curl "${api[@]}" "$base/api/v1/storage-kinds" | json 'sorted(k["kind"] for k in v)')"
[ "$kinds" = "['folder', 'sftp', 'smb', 'webdav']" ] || fail "the kinds of storage aren't a folder, SFTP, SMB and WebDAV: $kinds"
services="$(curl "${api[@]}" "$base/api/v1/accounts/services" | json 'sorted(s["service"] for s in v)')"
[ "$services" = "['real-debrid', 'websites']" ] || fail "Real-Debrid and websites aren't the services to sign in to: $services"
echo "BitTorrent, WebDAV, SFTP, SMB, ntfy, Gotify, Webhook, yt-dlp and Real-Debrid were loaded and /files the default location from the first start, and after a restart"

# A magnet link goes to BitTorrent, into the default location; it's removed before it finds any peers
magnet='magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=smoke'
torrent="$(curl "${api[@]}" -X POST "$base/api/v1/transfers" -d "{\"source\":\"$magnet\"}" | json 'v["engine"]+" "+v["id"]')"
[ "${torrent%% *}" = bittorrent ] || fail "the magnet link didn't go to BitTorrent: $torrent"
curl "${api[@]}" -X DELETE "$base/api/v1/transfers/${torrent#* }" >/dev/null || fail "the magnet link's transfer couldn't be removed"
echo "a magnet link went to BitTorrent"

# yt-dlp is an engine for any link, before Naqel's own; nothing is added to it, as it would fetch yt-dlp first
video="$(curl "${api[@]}" "$base/api/v1/engines" | json '" ".join(e["name"] + ("*" if e["capabilities"].get("acceptsAnyLink") else "") for e in v)')"
case "$video" in *"ytdlp* "*naqel) ;; *) fail "yt-dlp isn't an engine for any link, before Naqel's own: $video" ;; esac
echo "yt-dlp is an engine for any link: $video"

# No destination: the default location
transfer="$(curl "${api[@]}" -X POST "$base/api/v1/transfers" -d '{"source":"http://localhost:8080/api/openapi/v1.json"}' | json 'v["id"]')"
for _ in $(seq 1 60); do
    state="$(curl "${api[@]}" "$base/api/v1/transfers/$transfer" | json 'v["state"]')"
    [ "$state" = Completed ] && break
    [ "$state" = Failed ] && fail "the transfer failed: $(curl "${api[@]}" "$base/api/v1/transfers/$transfer")"
    sleep 1
done
[ "$state" = Completed ] || fail "the transfer didn't complete: $state"
grep -q '"openapi"' "$files"/*.json || fail "the downloaded file isn't in the mounted folder: $(ls -la "$files")"
echo "downloaded over HTTP into the mounted folder: $(ls "$files")"
echo "The image works."
