#!/usr/bin/env bash
# Puts back a backup made by backup.sh: replaces the whole database and the cookie-signing keys.
# Usage (as root):  restore.sh <reunion-STAMP.dump> <reunion-keys-STAMP.tar.gz>
# On a new machine run install.sh first: the database roles must exist.
set -euo pipefail

DUMP="${1:?Usage: restore.sh <reunion-STAMP.dump> <reunion-keys-STAMP.tar.gz>}"
KEYS="${2:?Usage: restore.sh <reunion-STAMP.dump> <reunion-keys-STAMP.tar.gz>}"
[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
[[ -f "$DUMP" && -f "$KEYS" ]] || { echo "No such file." >&2; exit 1; }

# Read both before anything is dropped.
tar -tzf "$KEYS" >/dev/null
pg_restore --list "$DUMP" >/dev/null

systemctl stop reunion
# --create also restores who may connect. The file is passed on stdin: the postgres user can't read root's backups.
runuser -u postgres -- dropdb --if-exists --force reunion
runuser -u postgres -- pg_restore --create --exit-on-error -d postgres < "$DUMP"
rm -rf /var/lib/reunion/keys
tar -xzf "$KEYS" -C /var/lib/reunion
chown -R reunion:reunion /var/lib/reunion/keys
systemctl start reunion
echo "Restored $DUMP."
