#!/bin/sh
# Installs Naqel Server from the unpacked archive this is in, or updates it, as a service that starts with the system:
# its files go to /opt/naqel-server, its data to /var/lib/naqel and its settings to /etc/naqel-server.conf. Needs systemd.
#
#   sudo ./install-server.sh
#   sudo ./install-server.sh --uninstall     # leaves the data, the settings and the user
set -eu

here="$(cd "$(dirname "$0")" && pwd)"
target=/opt/naqel-server
unit=/etc/systemd/system/naqel-server.service
settings=/etc/naqel-server.conf

[ "$(id -u)" = 0 ] || { echo "Run it as root, such as with sudo." >&2; exit 1; }
command -v systemctl >/dev/null || { echo "This system has no systemd. Run ./Naqel.Server yourself instead." >&2; exit 1; }

if [ "${1:-}" = "--uninstall" ]; then
    systemctl disable --now naqel-server 2>/dev/null || true
    rm -rf "$unit" "$target"
    systemctl daemon-reload
    echo "Naqel Server is removed. Its data is still in /var/lib/naqel, and its settings in $settings."
    exit 0
fi

[ -x "$here/Naqel.Server" ] || { echo "Naqel.Server isn't beside this script." >&2; exit 1; }
[ "$here" != "$target" ] || { echo "Unpack the archive somewhere else than $target." >&2; exit 1; }

id naqel >/dev/null 2>&1 || useradd --system --user-group --home-dir /var/lib/naqel --shell /usr/sbin/nologin naqel

# Copied beside the old one first, so a full disk leaves that running
rm -rf "$target.new"
mkdir -p "$target.new"
cp -R "$here/." "$target.new/"
chown -R root:root "$target.new"
systemctl stop naqel-server 2>/dev/null || true
rm -rf "$target"
mv "$target.new" "$target"

install -m 644 "$here/naqel-server.service" "$unit"
# It may hold the password
[ -e "$settings" ] || install -m 600 "$here/naqel-server.conf" "$settings"
systemctl daemon-reload
systemctl enable naqel-server
systemctl restart naqel-server
echo "Naqel Server runs on port 8080. Its settings are in $settings; journalctl -u naqel-server shows its log."
