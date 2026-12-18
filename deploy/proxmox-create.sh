#!/usr/bin/env bash
# Makes a new Proxmox container running Reunion Literary Editor, then prints the address and the first-run setup token.
# Run on the Proxmox host as root, usually straight from a release:
#   bash -c "$(curl -fsSL https://github.com/Ryan-Timmerman/Reunion-Literary-Editor/releases/latest/download/proxmox-create.sh)"
# Choose other settings by putting them before it, e.g.  CTID=150 MEMORY=4096 bash -c "$(curl ...)"
#   CTID        container ID              (default: the next free one)
#   CT_HOSTNAME container name            (default: reunion)
#   STORAGE     disk storage              (default: the first that holds containers, e.g. local-lvm)
#   TEMPLATE_STORAGE  template storage    (default: local)
#   BRIDGE      network bridge            (default: vmbr0)
#   IP          ip=dhcp or e.g. 192.168.1.50/24,gw=192.168.1.1   (default: dhcp)
#   CORES / MEMORY (MB) / DISK (GB)       (default: 2 / 2048 / 8)
#   REUNION_VERSION  release to install, e.g. 0.11.0  (default: the release this script came from, else the latest)
# The container and the install download from the internet (Debian and GitHub): that is the installer's choice. After that the server
# makes no outbound calls.
set -euo pipefail

# Filled in by the release workflow, so the script installs the release it was published with.
PINNED_VERSION=""
PINNED_REPO=""

REPO="${REUNION_REPO:-${PINNED_REPO:-Ryan-Timmerman/Reunion-Literary-Editor}}"
CT_HOSTNAME="${CT_HOSTNAME:-reunion}"
TEMPLATE_STORAGE="${TEMPLATE_STORAGE:-local}"
BRIDGE="${BRIDGE:-vmbr0}"
IP="${IP:-dhcp}"
CORES="${CORES:-2}"
MEMORY="${MEMORY:-2048}"
DISK="${DISK:-8}"

say() { printf '\n== %s\n' "$*"; }
fail() { printf '\nError: %s\n' "$*" >&2; exit 1; }

[[ $EUID -eq 0 ]] || fail "Run this as root on the Proxmox host."
if ! command -v pct >/dev/null || ! command -v pveam >/dev/null; then fail "This is not a Proxmox host (no pct or pveam)."; fi

# The release: pinned, asked for, or the latest.
VERSION="${REUNION_VERSION:-$PINNED_VERSION}"
if [[ -z "$VERSION" ]]; then
  latest="$(curl -fsSLI -o /dev/null -w '%{url_effective}' "https://github.com/$REPO/releases/latest")" || fail "Can't reach GitHub."
  VERSION="${latest##*/v}"
  [[ "$VERSION" != "$latest" && -n "$VERSION" ]] || fail "No release found at github.com/$REPO."
fi
VERSION="${VERSION#v}"
BASE="https://github.com/$REPO/releases/download/v$VERSION"

CTID="${CTID:-$(pvesh get /cluster/nextid)}"
pct status "$CTID" >/dev/null 2>&1 && fail "Container $CTID already exists. Choose another with CTID=..."
if [[ -z "${STORAGE:-}" ]]; then
  STORAGE="$(pvesm status -content rootdir 2>/dev/null | awk 'NR > 1 && $3 == "active" && !found { print $1; found = 1 }')"
  [[ -n "$STORAGE" ]] || fail "No storage holds containers. Name one with STORAGE=..."
fi

if [[ "$IP" == "dhcp" ]]; then NET="name=eth0,bridge=$BRIDGE,ip=dhcp"; else NET="name=eth0,bridge=$BRIDGE,ip=$IP"; fi

cat <<EOF

Reunion Literary Editor $VERSION in a new container
  ID $CTID, name $CT_HOSTNAME, $CORES cores, $MEMORY MB memory, $DISK GB on $STORAGE
  network: $BRIDGE, ${IP}
EOF

say "Debian 13 template"
pveam update >/dev/null || fail "Couldn't update the template list (pveam update)."
TEMPLATE="$(pveam available --section system | awk '$2 ~ /^debian-13-standard_.*_amd64\.tar\.zst$/ { print $2 }' | sort -V | tail -n 1)"
[[ -n "$TEMPLATE" ]] || fail "No Debian 13 template is available from pveam."
if ! grep -qF "$TEMPLATE" <<<"$(pveam list "$TEMPLATE_STORAGE")"; then
  pveam download "$TEMPLATE_STORAGE" "$TEMPLATE" || fail "Couldn't download $TEMPLATE to $TEMPLATE_STORAGE."
fi

say "Creating container $CTID"
# Unprivileged; nesting lets systemd run its services in Debian 13.
pct create "$CTID" "$TEMPLATE_STORAGE:vztmpl/$TEMPLATE" \
  --hostname "$CT_HOSTNAME" --cores "$CORES" --memory "$MEMORY" --swap 512 \
  --rootfs "$STORAGE:$DISK" --net0 "$NET" \
  --unprivileged 1 --features nesting=1 --onboot 1 \
  --description "Reunion Literary Editor $VERSION" >/dev/null
pct start "$CTID"

on_failure() {
  printf '\nThe install stopped. Container %s is left as it is, to look into (pct enter %s), or to remove:  pct stop %s; pct destroy %s\n' \
    "$CTID" "$CTID" "$CTID" "$CTID" >&2
}
trap on_failure ERR

say "Waiting for the network"
CT_IP=""
for _ in $(seq 1 60); do
  CT_IP="$(pct exec "$CTID" -- hostname -I 2>/dev/null | awk '{ print $1 }')" || true
  if [[ -n "$CT_IP" ]] && pct exec "$CTID" -- getent hosts github.com >/dev/null 2>&1; then break; fi
  sleep 2
done
[[ -n "$CT_IP" ]] || { on_failure; fail "The container got no address on $BRIDGE."; }

say "Installing (PostgreSQL, the server, its service)"
# Runs inside the container. SHA256SUMS checks both downloads before anything is unpacked.
pct exec "$CTID" -- env LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive bash -euo pipefail -c "
  apt-get update -qq
  apt-get install -y -qq curl ca-certificates >/dev/null
  mkdir -p /root/reunion-install && cd /root/reunion-install
  for f in reunion-server-$VERSION-linux-x64.tar.gz reunion-deploy-$VERSION.tar.gz SHA256SUMS; do
    curl -fsSL --retry 3 -o \"\$f\" '$BASE/'\"\$f\"
  done
  grep -E ' [*]?reunion-(server-$VERSION-linux-x64|deploy-$VERSION)\.tar\.gz\$' SHA256SUMS | sha256sum -c -
  tar -xzf reunion-deploy-$VERSION.tar.gz
  bash deploy/install.sh /root/reunion-install/reunion-server-$VERSION-linux-x64.tar.gz
"

say "Reading the setup token"
TOKEN=""
for _ in $(seq 1 30); do
  # The newest one: a token stops working when the server restarts, and install.sh restarts it once.
  TOKEN="$(pct exec "$CTID" -- journalctl -u reunion -b --no-pager -o cat 2>/dev/null \
    | grep 'FIRST-RUN SETUP' | tail -n 1 | sed -E 's/.*setup token ([^ ]+) to make.*/\1/')" || true
  [[ -n "$TOKEN" ]] && break
  sleep 2
done
trap - ERR

cat <<EOF

Reunion Literary Editor $VERSION is running in container $CTID.

  Open:   http://$CT_IP:5000/setup
  Token:  ${TOKEN:-(not found yet: run  pct exec $CTID -- journalctl -u reunion | grep 'FIRST-RUN SETUP')}

Enter the token to make the first administrator. It works once, and stops working if the server restarts before then
(read the new one with the command above). Then put the server behind HTTPS: see docs/SelfHosting.md.
EOF
