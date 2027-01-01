#!/usr/bin/env bash
# Installs the Linux packages build/package.py made as a user would, each in a container of its own, and checks they
# work: the server's archive as a systemd service, updated and removed again, and the desktop app's .deb and .tar.gz on
# a virtual display. Needs only Docker.
#
#   build/test-packages.sh [folder]     # artifacts unless given
#   build/test-packages.sh [folder] server|desktop
set -euo pipefail

folder="$(cd "${1:-artifacts}" && pwd)"
only="${2:-}"
run="naqel-packages-$$"
plugins="$(ls -d "$(dirname "${BASH_SOURCE[0]}")"/../plugins/*/src/*/ | wc -l)"
trap 'docker rm -f "$run" >/dev/null 2>&1 || true; docker rmi "$run" >/dev/null 2>&1 || true' EXIT

if [ "$only" != desktop ]; then
    echo "The server, on Debian with systemd"
    docker build --quiet --tag "$run" - >/dev/null <<'DOCKERFILE'
FROM debian:13
RUN apt-get update -qq && apt-get install -y -qq systemd systemd-sysv curl ca-certificates libicu76 >/dev/null
CMD ["/sbin/init"]
DOCKERFILE
    docker run -d --name "$run" --privileged --cgroupns=private --tmpfs /run --tmpfs /tmp "$run" >/dev/null
    docker cp "$folder/naqel-server-linux-x64.tar.gz" "$run:/root/server.tar.gz" >/dev/null
    docker cp "$folder/naqel-server-linux-x64-full.tar.gz" "$run:/root/full.tar.gz" >/dev/null
    docker exec -i -e plugins="$plugins" "$run" bash -s <<'TEST'
set -euo pipefail
fail() { echo "FAILED: $*" >&2; journalctl -u naqel-server --no-pager | tail -30 >&2; exit 1; }
up() {
    for _ in $(seq 1 60); do curl -sf localhost:8080/api/info && echo && return 0; sleep 1; done
    fail "the server didn't answer"
}
# Until the container's systemd takes orders
for _ in $(seq 1 30); do systemctl list-units >/dev/null 2>&1 && break; sleep 1; done
cd /root && tar -xf server.tar.gz
./naqel-server-linux-x64/install-server.sh >/dev/null 2>&1 || fail "installing it failed"
up
[ "$(stat -c %U "/proc/$(systemctl show -P MainPID naqel-server)")" = naqel ] || fail "it doesn't run as naqel"
[ "$(stat -c %a:%U /var/lib/naqel)" = 700:naqel ] || fail "its data is open to others: $(stat -c %a:%U /var/lib/naqel)"
echo 'NAQEL_PASSWORD=kept' > /etc/naqel-server.conf
./naqel-server-linux-x64/install-server.sh >/dev/null 2>&1 || fail "updating it failed"
up
grep -q kept /etc/naqel-server.conf || fail "updating it replaced its settings"
[ "$(curl -s -o /dev/null -w '%{http_code}' localhost:8080/api/v1/transfers)" = 401 ] || fail "it doesn't use its settings"
# The one with all plugins in place of the other, with its data
tar -xf full.tar.gz
./naqel-server-linux-x64-full/install-server.sh >/dev/null 2>&1 || fail "installing the one with all plugins failed"
up
[ "$(ls /var/lib/naqel/plugins | wc -l)" = "$plugins" ] || fail "not all $plugins plugins are installed: $(ls /var/lib/naqel/plugins)"
./naqel-server-linux-x64-full/install-server.sh --uninstall >/dev/null 2>&1 || fail "removing it failed"
[ ! -e /opt/naqel-server ] && [ -e /var/lib/naqel/naqel.db ] || fail "removing it left the app, or took the data"
echo "The server installs, updates and is removed."
TEST
    docker rm -f "$run" >/dev/null
fi

if [ "$only" != server ]; then
    for system in ubuntu:24.04 debian:13; do
        echo "The desktop app, on $system"
        docker run --rm -i -e plugins="$plugins" --name "$run" --shm-size 512m -v "$folder:/packages:ro" "$system" bash -s <<'TEST'
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq --no-install-recommends /packages/naqel-desktop-linux-x64.deb >/tmp/install.log 2>&1 || { tail -20 /tmp/install.log; exit 1; }
apt-get install -y -qq --no-install-recommends xvfb xauth dbus desktop-file-utils >/tmp/install.log 2>&1 || { tail -20 /tmp/install.log; exit 1; }
desktop-file-validate /usr/share/applications/naqel.desktop
useradd --create-home someone
mkdir /tmp/unpacked && tar -xf /packages/naqel-desktop-linux-x64.tar.gz -C /tmp/unpacked
# The first start asks how Naqel is used, which is answered here beforehand
starts() {
    su someone -c "mkdir /home/someone/$2 && echo '{\"onlyServers\":false}' > /home/someone/$2/desktop.json"
    su someone -c "timeout 60 xvfb-run -a dbus-run-session -- $1 --data /home/someone/$2" >/tmp/run.log 2>&1 &
    for _ in $(seq 1 45); do
        # The window's page has asked for its first data once the web view runs
        if [ -e "/home/someone/$2/naqel.db" ] && pgrep -f WebKitWebProcess >/dev/null; then
            echo "$1 starts, with its window"
            pkill -u someone -f Naqel || true
            wait || true
            return 0
        fi
        sleep 1
    done
    echo "FAILED: $1 didn't show its window" >&2; tail -30 /tmp/run.log >&2; ps aux >&2
    exit 1
}
starts_with_only_servers() {
    su someone -c "mkdir /home/someone/servers && echo '{\"onlyServers\":true}' > /home/someone/servers/desktop.json"
    su someone -c "timeout 60 xvfb-run -a dbus-run-session -- /usr/bin/naqel --data /home/someone/servers" >/tmp/run.log 2>&1 &
    for _ in $(seq 1 45); do
        [ ! -e /home/someone/servers/naqel-icon.png ] || break
        sleep 1
    done
    sleep 5
    if [ -e /home/someone/servers/naqel-icon.png ] && pgrep -u someone -f 'naqel.*servers' >/dev/null && [ ! -e /home/someone/servers/naqel.db ] && [ ! -e /home/someone/servers/plugins ]; then
        echo "/usr/bin/naqel starts with only servers"
        pkill -u someone -f Naqel || true
        wait || true
        return 0
    fi
    echo "FAILED: it didn't start with only servers, or started this computer's Naqel: $(ls /home/someone/servers)" >&2; tail -30 /tmp/run.log >&2; ps aux >&2
    exit 1
}
starts /usr/bin/naqel deb
starts_with_only_servers
starts /tmp/unpacked/naqel-desktop-linux-x64/Naqel tar
apt-get install -y -qq --no-install-recommends --reinstall --allow-downgrades /packages/naqel-desktop-linux-x64-full.deb >/tmp/install.log 2>&1 || { tail -20 /tmp/install.log; exit 1; }
starts /usr/bin/naqel full
[ "$(ls /home/someone/full/plugins | wc -l)" = "$plugins" ] || { echo "FAILED: not all $plugins plugins are installed: $(ls /home/someone/full/plugins)" >&2; exit 1; }
apt-get remove -y -qq naqel >/dev/null 2>&1
[ ! -e /usr/lib/naqel ] || { echo "FAILED: removing the package left $(ls /usr/lib/naqel)" >&2; exit 1; }
TEST
    done
    echo "The desktop app installs, starts and is removed."
fi
