#!/usr/bin/env bash
# Backs up the database and the cookie-signing keys together (anyone with the keys can forge a sign-in: keep the files private).
# Usage (as root):  backup.sh [folder]     default folder: /var/backups/reunion
# Restore with restore.sh.
set -euo pipefail

[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
DEST="${1:-/var/backups/reunion}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
umask 077
mkdir -p "$DEST"

runuser -u postgres -- pg_dump --format=custom reunion > "$DEST/reunion-$STAMP.dump"
tar -C /var/lib/reunion -czf "$DEST/reunion-keys-$STAMP.tar.gz" keys

echo "Backup written: $DEST/reunion-$STAMP.dump and $DEST/reunion-keys-$STAMP.tar.gz"
