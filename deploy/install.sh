#!/usr/bin/env bash
# Installs Reunion Literary Editor in a Debian container: PostgreSQL, the app, a systemd service.
# Usage (as root):  install.sh <path-to-reunion-server-VERSION-linux-x64.tar.gz>
# Safe to run again: an existing database, password and settings are kept. Not yet run on a real container (Phase 10.3).
set -euo pipefail

TARBALL="${1:?Usage: install.sh <reunion-server-VERSION-linux-x64.tar.gz>}"
[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
[[ -f "$TARBALL" ]] || { echo "No such file: $TARBALL" >&2; exit 1; }

VERSION="$(basename "$TARBALL" | sed -E 's/^reunion-server-(.*)-linux-x64\.tar\.gz$/\1/')"
APP=/opt/reunion
ETC=/etc/reunion
DATA=/var/lib/reunion
DB=reunion
OWNER=reunion_owner

# Verify against SHA256SUMS next to the tarball when it is there.
if [[ -f "$(dirname "$TARBALL")/SHA256SUMS" ]]; then
  (cd "$(dirname "$TARBALL")" && grep "[ *]$(basename "$TARBALL")\$" SHA256SUMS | sha256sum -c -)
fi

apt-get update -qq
DEBIAN_FRONTEND=noninteractive apt-get install -y -qq postgresql libicu-dev ca-certificates curl
systemctl enable --now postgresql
for _ in $(seq 1 30); do runuser -u postgres -- pg_isready -q && break; sleep 1; done

id reunion >/dev/null 2>&1 || useradd --system --home "$DATA" --shell /usr/sbin/nologin reunion
install -d -o reunion -g reunion "$DATA" "$DATA/keys"
install -d -m 755 "$APP" "$ETC"

# Database. reunion_app is made by the first migration (A.11): do not create it here.
if [[ ! -f "$ETC/reunion.env" ]]; then
  PASSWORD="$(head -c 24 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 32)"
  runuser -u postgres -- psql -v ON_ERROR_STOP=1 -c "CREATE ROLE $OWNER LOGIN CREATEROLE PASSWORD '$PASSWORD'"
  runuser -u postgres -- psql -v ON_ERROR_STOP=1 -c "CREATE DATABASE $DB OWNER $OWNER"
  # The app refuses requests under any other name (400 Bad Request). Add a DNS name or a proxy's domain to AllowedHosts.
  HOSTS="localhost;127.0.0.1;[::1];$(hostname);$(hostname).local;$(hostname -I | xargs | tr ' ' ';')"
  umask 077
  cat > "$ETC/reunion.env" <<EOF
Reunion__Database=Postgres
ConnectionStrings__Reunion=Host=localhost;Database=$DB;Username=$OWNER;Password=$PASSWORD
ASPNETCORE_URLS=http://0.0.0.0:5000
# Semicolon-separated names and addresses people type to reach this server (IPv6 in [brackets]).
AllowedHosts=$HOSTS
# Set to true only behind a reverse proxy that sets X-Forwarded-* (see docs/SelfHosting.md).
Reunion__TrustForwardedHeaders=false
EOF
  chown root:reunion "$ETC/reunion.env"; chmod 640 "$ETC/reunion.env"
fi

# Unpack next to the old version, then switch the symlink (update.sh does the same with a rollback).
mkdir -p "$APP/$VERSION"
# The files belong to root and are readable by the service user, whoever built the archive.
tar -xzf "$TARBALL" -C "$APP/$VERSION" --no-same-owner
chmod -R u=rwX,go=rX "$APP/$VERSION"
chmod 755 "$APP/$VERSION/ReunionLiterary.Host.Web"
ln -sfn "$APP/$VERSION" "$APP/current"

install -m 644 "$(dirname "$0")/reunion.service" /etc/systemd/system/reunion.service
systemctl daemon-reload
systemctl enable --now reunion
systemctl restart reunion

echo "Waiting for the server..."
for _ in $(seq 1 60); do
  if curl -fsS http://localhost:5000/healthz/ready >/dev/null 2>&1; then
    echo "Reunion $VERSION is running on port 5000."
    echo "First run: find the setup token with   journalctl -u reunion | grep 'FIRST-RUN SETUP'"
    exit 0
  fi
  sleep 2
done
echo "The server did not become ready. See: journalctl -u reunion -n 100" >&2
exit 1
