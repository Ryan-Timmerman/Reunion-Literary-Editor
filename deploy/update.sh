#!/usr/bin/env bash
# Updates a Reunion install to a new release, with a backup first and a rollback if the new version doesn't become ready.
# Usage (as root):  update.sh <path-to-reunion-server-VERSION-linux-x64.tar.gz>
# Migrations are forward-only: if a failed update had already migrated the database, rolling the program back is not enough;
# restore the backup this script printed with restore.sh (see docs/SelfHosting.md).
set -euo pipefail

TARBALL="${1:?Usage: update.sh <reunion-server-VERSION-linux-x64.tar.gz>}"
[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
[[ -f "$TARBALL" ]] || { echo "No such file: $TARBALL" >&2; exit 1; }
[[ -L /opt/reunion/current ]] || { echo "No install found; use install.sh." >&2; exit 1; }

VERSION="$(basename "$TARBALL" | sed -E 's/^reunion-server-(.*)-linux-x64\.tar\.gz$/\1/')"
APP=/opt/reunion
OLD="$(readlink -f "$APP/current")"
[[ "$APP/$VERSION" != "$OLD" ]] || { echo "Version $VERSION is already installed." >&2; exit 1; }

if [[ -f "$(dirname "$TARBALL")/SHA256SUMS" ]]; then
  (cd "$(dirname "$TARBALL")" && grep "[ *]$(basename "$TARBALL")\$" SHA256SUMS | sha256sum -c -)
fi

"$(dirname "$0")/backup.sh"

mkdir -p "$APP/$VERSION"
# The files belong to root and are readable by the service user, whoever built the archive.
tar -xzf "$TARBALL" -C "$APP/$VERSION" --no-same-owner
chmod -R u=rwX,go=rX "$APP/$VERSION"
chmod 755 "$APP/$VERSION/ReunionLiterary.Host.Web"

systemctl stop reunion
ln -sfn "$APP/$VERSION" "$APP/current"
systemctl start reunion || true # the health check below decides

for _ in $(seq 1 60); do
  if curl -fsS http://localhost:5000/healthz/ready >/dev/null 2>&1; then
    echo "Updated to $VERSION."
    # Keep this version and the one before it.
    for dir in "$APP"/*/; do
      dir="${dir%/}"
      [[ "$dir" == "$APP/current" || "$dir" == "$APP/$VERSION" || "$dir" == "$OLD" ]] || rm -rf "$dir"
    done
    exit 0
  fi
  sleep 2
done

echo "Version $VERSION did not become ready: going back to $OLD." >&2
systemctl stop reunion
ln -sfn "$OLD" "$APP/current"
systemctl start reunion
rm -rf "${APP:?}/${VERSION:?}"
echo "If the new version had already migrated the database, restore the backup (docs/SelfHosting.md)." >&2
exit 1
