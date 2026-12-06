#!/usr/bin/env bash
# Runs the server's Docker image as a user would, and checks it works: it answers, its password keeps others out, an
# API key lets an app in, the HTTP plugin that comes with it is loaded and /downloads is the default location from the
# first start, and a job downloads over HTTP into the folder mounted there. The download is the server's own OpenAPI
# description, so nothing outside is needed. Needs docker, curl and python3.
#
#   docker build -f deploy/docker/Dockerfile -t naqel:dev . && deploy/docker/smoke-test.sh naqel:dev
set -euo pipefail

image="${1:-naqel:dev}"
name="naqel-smoke-$$"
password="smoke-password"
downloads="$(mktemp -d)"
cookies="$(mktemp)"
chmod 777 "$downloads"

cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
    docker volume rm "$name" >/dev/null 2>&1 || true
    rm -rf "$downloads" "$cookies"
}
trap cleanup EXIT

fail() {
    echo "FAILED: $*" >&2
    docker logs "$name" 2>&1 | tail -30 >&2
    exit 1
}

json() { python3 -c "import json,sys; v=json.load(sys.stdin); print($1)"; }

docker run -d --name "$name" -p 127.0.0.1::8080 -v "$name:/data" -v "$downloads:/downloads" -e NAQEL_PASSWORD="$password" "$image" >/dev/null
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

[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/api/v1/jobs")" = 401 ] || fail "jobs without a password or key weren't refused"
curl -sf -c "$cookies" -X POST "$base/api/v1/auth/sign-in" -H 'content-type: application/json' -d "{\"password\":\"$password\"}" \
    || fail "signing in with the password failed"
key="$(curl -sf -b "$cookies" -X POST "$base/api/v1/auth/keys" -H 'content-type: application/json' -d '{"name":"smoke"}' | json 'v["key"]')"
api=(-sf -H "authorization: Bearer $key" -H 'content-type: application/json')
echo "keeps others out, and made an API key"

plugin() { curl "${api[@]}" "$base/api/v1/plugins" | json '[p["status"] for p in v if p["id"]=="Naqel.Http.Plugin"]'; }
status="$(plugin)"
[ "$status" = "['Loaded']" ] || fail "the HTTP plugin that comes with the image isn't loaded on the first start: $status"
location="$(curl "${api[@]}" "$base/api/v1/locations" | json '[(l["name"], l["settings"]["path"]) for l in v]')"
[ "$location" = "[('downloads', '/downloads')]" ] || fail "the first start didn't make /downloads the downloads location: $location"
default="$(curl "${api[@]}" "$base/api/v1/settings" | json 'v["defaultDestination"]')"
[ "$default" = "location://downloads/" ] || fail "downloads isn't the default location: $default"
docker restart "$name" >/dev/null
wait_until_up
status="$(plugin)"
[ "$status" = "['Loaded']" ] || fail "the HTTP plugin isn't loaded after a restart: $status"
echo "the HTTP plugin was loaded and /downloads the default location from the first start, and after a restart"

# No destination: the default location
job="$(curl "${api[@]}" -X POST "$base/api/v1/jobs" -d '{"reference":"http://localhost:8080/api/openapi/v1.json"}' | json 'v["id"]')"
for _ in $(seq 1 60); do
    state="$(curl "${api[@]}" "$base/api/v1/jobs/$job" | json 'v["state"]')"
    [ "$state" = Completed ] && break
    [ "$state" = Failed ] && fail "the job failed: $(curl "${api[@]}" "$base/api/v1/jobs/$job")"
    sleep 1
done
[ "$state" = Completed ] || fail "the job didn't complete: $state"
grep -q '"openapi"' "$downloads"/*.json || fail "the downloaded file isn't in the mounted folder: $(ls -la "$downloads")"
echo "downloaded over HTTP into the mounted folder: $(ls "$downloads")"
echo "The image works."
