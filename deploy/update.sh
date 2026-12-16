#!/usr/bin/env bash
# Updates a Reunion install to a new release, with a backup first and a rollback if the new version doesn't become ready.
# Usage (as root):  update.sh <path-to-reunion-server-VERSION-linux-x64.tar.gz>
# Migrations are forward-only: if a failed update had already migrated the database, rolling the program back is not enough;
# restore the backup this script printed (see docs/SelfHosting.md). Not yet run on a real container (Phase 10.3).
set -euo pipefail

TARBALL="${1:?Usage: update.sh <reunion-server-VERSION-linux-x64.tar.gz>}"
[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
[[ -f "$TARBALL" ]] || { echo "No such file: $TARBALL" >&2; exit 1; }
[[ -L /opt/reunion/current ]] || { echo "No install found; use install.sh." >&2; exit 1; }

VERSION="$(basename "$TARBALL" | sed -E 's/^reunion-server-(.*)-linux-x64\.tar\.gz$/\1/')"
APP=/opt/reunion
OLD="$(readlink -f "$APP/current")"

if [[ -f "$(dirname "$TARBALL")/SHA256SUMS" ]]; then
  (cd "$(dirname "$TARBALL")" && grep " $(basename "$TARBALL")\$" SHA256SUMS | sha256sum -c -)
fi

"$(dirname "$0")/backup.sh"

mkdir -p "$APP/$VERSION"
tar -xzf "$TARBALL" -C "$APP/$VERSION"
chmod +x "$APP/$VERSION/ReunionLiterary.Host.Web"

systemctl stop reunion
ln -sfn "$APP/$VERSION" "$APP/current"
systemctl start reunion

for _ in $(seq 1 60); do
  if curl -fsS http://localhost:5000/healthz/ready >/dev/null 2>&1; then
    echo "Updated to $VERSION."
    # Keep this version and the previous one.
    ls -dt "$APP"/*/ | grep -v '/current/$' | tail -n +3 | xargs -r rm -rf
    exit 0
  fi
  sleep 2
done

echo "Version $VERSION did not become ready: going back to $OLD." >&2
systemctl stop reunion
ln -sfn "$OLD" "$APP/current"
systemctl start reunion
echo "If the new version had already migrated the database, restore the backup (docs/SelfHosting.md)." >&2
exit 1
