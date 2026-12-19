#!/usr/bin/env bash
# Reunion Literary Editor: a new Proxmox LXC container with the server, PostgreSQL and a systemd service, then the setup token.
# Run on the Proxmox host as root:
#   bash -c "$(curl -fsSL https://github.com/Ryan-Timmerman/Reunion-Literary-Editor/releases/latest/download/proxmox-create.sh)"
#
# It asks "Default settings" or "Advanced settings" (ID, name, CPU, memory, disk, storage, bridge, VLAN, static IP, gateway, MTU, DNS,
# IPv6, version). Without a terminal, or with var_mode=default, it uses the defaults and any var_* below without asking:
#   var_ctid var_hostname var_cpu var_ram var_disk var_storage var_template_storage var_bridge var_vlan var_ip (dhcp or CIDR)
#   var_gateway var_mtu var_dns var_searchdomain var_mac var_ipv6 (none, auto, dhcp) var_version var_verbose (yes/no)
#   e.g.  var_vlan=40 var_mode=default bash -c "$(curl -fsSL .../proxmox-create.sh)"
# The container downloads from Debian and GitHub while it installs (the installer's choice); the server itself makes no outbound calls.
set -Eeuo pipefail

# Filled in by the release workflow, so the script installs the release it was published with.
PINNED_VERSION=""
PINNED_REPO=""

APP="Reunion Literary Editor"
REPO="${var_repo:-${PINNED_REPO:-Ryan-Timmerman/Reunion-Literary-Editor}}"
BACKTITLE="Proxmox VE: $APP"

CTID="${var_ctid:-}"
HN="${var_hostname:-reunion}"
CORES="${var_cpu:-2}"
RAM="${var_ram:-2048}"
DISK="${var_disk:-8}"
STORAGE="${var_storage:-}"
TEMPLATE_STORAGE="${var_template_storage:-local}"
BRIDGE="${var_bridge:-vmbr0}"
VLAN="${var_vlan:-}"
NET="${var_ip:-dhcp}"
GATE="${var_gateway:-}"
MTU="${var_mtu:-}"
NS="${var_dns:-}"
SD="${var_searchdomain:-}"
MAC="${var_mac:-}"
IPV6="${var_ipv6:-none}"
VERSION="${var_version:-$PINNED_VERSION}"
VERBOSE="${var_verbose:-no}"
MODE="${var_mode:-}"

LOG="/tmp/reunion-create-$$.log"
CREATED=""

# ---------------------------------------------------------------- output

if [[ -t 1 ]]; then
  YW=$'\033[33m' GN=$'\033[1;92m' RD=$'\033[01;31m' BL=$'\033[36m' BOLD=$'\033[1m' CL=$'\033[m'
else
  YW="" GN="" RD="" BL="" BOLD="" CL=""
fi
CM="${GN}✔${CL}" CROSS="${RD}✖${CL}" INFO="${YW}ℹ${CL}"

header_info() {
  [[ -t 1 ]] && clear
  cat <<EOF
${BL}
    ____                  _
   / __ \\___  __  ______  (_)___  ____
  / /_/ / _ \\/ / / / __ \\/ / __ \\/ __ \\
 / _, _/  __/ /_/ / / / / / /_/ / / / /
/_/ |_|\\___/\\__,_/_/ /_/_/\\____/_/ /_/
${CL}${BOLD}            Literary Editor: Proxmox LXC${CL}

EOF
}

msg_ok() { printf '\r\033[K %s %s\n' "$CM" "$1"; }
msg_error() { printf '\r\033[K %s %s\n' "$CROSS" "$1" >&2; }
msg_info() { printf ' %s %s\n' "$INFO" "$1"; }

# Runs a step: a spinner while it works (its output goes to the log), or its output on screen with var_verbose=yes.
step() {
  local text="$1" pid rc=0 i=0
  local -a frames=(⠋ ⠙ ⠹ ⠸ ⠼ ⠴ ⠦ ⠧ ⠇ ⠏)
  shift
  echo "---- $text" >>"$LOG"
  if [[ "$VERBOSE" == "yes" ]]; then
    printf '   %s...\n' "$text"
    if ( trap - ERR; "$@" ) > >(tee -a "$LOG") 2>&1; then rc=0; else rc=$?; fi
  else
    # The step runs without the ERR trap: its failure is reported here, once.
    ( trap - ERR; "$@" ) >>"$LOG" 2>&1 &
    pid=$!
    while kill -0 "$pid" 2>/dev/null; do
      if [[ -t 1 ]]; then printf '\r %s %s ' "${YW}${frames[i++ % ${#frames[@]}]}${CL}" "$text"; fi
      sleep 0.15
    done
    wait "$pid" || rc=$?
  fi
  if [[ $rc -eq 0 ]]; then
    msg_ok "$text"
  else
    msg_error "$text"
    failed
  fi
}

# A failure: the end of the log, and the half-made container offered for removal.
failed() {
  trap - ERR
  echo
  [[ "$VERBOSE" == "yes" ]] || { echo "${YW}Last lines of the log ($LOG):${CL}"; tail -n 15 "$LOG" | sed 's/^/   /'; }
  if [[ -n "$CREATED" ]]; then
    if [[ -t 0 ]] && whiptail --backtitle "$BACKTITLE" --title "Install failed" --defaultno \
         --yesno "The install stopped.\n\nRemove container $CTID? (No keeps it to look into: pct enter $CTID)" 11 64; then
      pct stop "$CTID" >/dev/null 2>&1 || true
      pct destroy "$CTID" >/dev/null 2>&1 && msg_ok "Removed container $CTID"
    else
      msg_info "Container $CTID is kept. To remove it: pct stop $CTID; pct destroy $CTID"
    fi
  fi
  exit 1
}

die() { msg_error "$1"; failed; }
trap 'die "Unexpected error on line $LINENO (log: $LOG)"' ERR

# ---------------------------------------------------------------- checks

valid_hostname() { [[ "$1" =~ ^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$ ]]; }
valid_int() { [[ "$1" =~ ^[0-9]{1,10}$ ]] && (( 10#$1 >= $2 && 10#$1 <= $3 )); }
valid_ipv4() {
  local IFS=. part
  local -a parts
  [[ "$1" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]] || return 1
  read -ra parts <<<"$1"
  for part in "${parts[@]}"; do (( 10#$part < 256 )) || return 1; done
}
valid_cidr() { [[ "$1" == */* ]] && valid_ipv4 "${1%/*}" && valid_int "${1##*/}" 1 32; }
valid_mac() { [[ "$1" =~ ^([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$ ]]; }
free_ctid() { ! pct status "$1" >/dev/null 2>&1 && ! qm status "$1" >/dev/null 2>&1; }

# Every setting, whichever way it was given. Returns the first problem, or nothing.
problems() {
  valid_int "$CTID" 100 999999999 || { echo "Container ID must be a number from 100."; return; }
  free_ctid "$CTID" || { echo "ID $CTID is already used by a container or VM."; return; }
  valid_hostname "$HN" || { echo "Hostname \"$HN\": lowercase letters, digits and hyphens, not starting or ending with a hyphen."; return; }
  valid_int "$CORES" 1 128 || { echo "Cores must be 1-128."; return; }
  valid_int "$RAM" 512 1048576 || { echo "Memory must be at least 512 MB."; return; }
  valid_int "$DISK" 4 65536 || { echo "Disk must be at least 4 GB."; return; }
  [[ -z "$VLAN" ]] || valid_int "$VLAN" 1 4094 || { echo "VLAN tag must be 1-4094, or empty for none."; return; }
  [[ "$NET" == "dhcp" ]] || valid_cidr "$NET" || { echo "IPv4 must be dhcp or an address with its prefix, e.g. 192.168.40.50/24."; return; }
  [[ -z "$GATE" ]] || valid_ipv4 "$GATE" || { echo "Gateway must be an IPv4 address."; return; }
  [[ "$NET" == "dhcp" || -n "$GATE" ]] || { echo "A static address needs a gateway."; return; }
  [[ -z "$MTU" ]] || valid_int "$MTU" 576 9000 || { echo "MTU must be 576-9000, or empty for the bridge's."; return; }
  [[ -z "$NS" ]] || valid_ipv4 "$NS" || { echo "DNS server must be an IPv4 address, or empty for the host's."; return; }
  [[ -z "$MAC" ]] || valid_mac "$MAC" || { echo "MAC address must look like 02:00:00:00:00:01."; return; }
  [[ "$IPV6" =~ ^(none|auto|dhcp)$ ]] || { echo "IPv6 must be none, auto or dhcp."; return; }
  ip link show "$BRIDGE" >/dev/null 2>&1 || { echo "There is no bridge $BRIDGE on this host."; return; }
  pvesm status -content rootdir 2>/dev/null | awk -v s="$STORAGE" 'NR > 1 && $1 == s { found = 1 } END { exit !found }' \
    || { echo "Storage $STORAGE can't hold containers."; return; }
}

# ---------------------------------------------------------------- dialogs

# whiptail on a terminal; Cancel or Esc leaves.
ask() { # title, text, default
  local value
  value="$(whiptail --backtitle "$BACKTITLE" --title "$1" --inputbox "$2" 10 70 "$3" 3>&1 1>&2 2>&3)" || return 1
  printf '%s' "$value"
}
cancelled() { trap - ERR; [[ -t 1 ]] && clear; echo "Cancelled: nothing was made."; exit 0; }

storages() { pvesm status -content rootdir 2>/dev/null | awk 'NR > 1 && $3 == "active" { printf "%s %s/%dGB-free\n", $1, $2, $6 / 1048576 }'; }
bridges() { ip -o link show type bridge 2>/dev/null | awk -F': ' '{ sub(/@.*/, "", $2); print $2 }'; }

pick_storage() {
  local -a items=()
  local name info
  while read -r name info; do items+=("$name" "$info" "$([[ "$name" == "$STORAGE" ]] && echo ON || echo OFF)"); done < <(storages)
  if (( ${#items[@]} > 3 )); then
    STORAGE="$(whiptail --backtitle "$BACKTITLE" --title "Storage" --radiolist "Where the container's disk goes:" 16 64 6 "${items[@]}" 3>&1 1>&2 2>&3)" || cancelled
  fi
}

pick_bridge() {
  local -a items=()
  local name
  while read -r name; do items+=("$name" "" "$([[ "$name" == "$BRIDGE" ]] && echo ON || echo OFF)"); done < <(bridges)
  if (( ${#items[@]} > 3 )); then
    BRIDGE="$(whiptail --backtitle "$BACKTITLE" --title "Network bridge" --radiolist "The bridge the container joins:" 16 64 6 "${items[@]}" 3>&1 1>&2 2>&3)" || cancelled
  fi
}

advanced_settings() {
  while :; do
    CTID="$(ask "Container ID" "Container ID:" "$CTID")" || cancelled
    HN="$(ask "Hostname" "Hostname (lowercase letters, digits, hyphens):" "$HN")" || cancelled; HN="${HN,,}"
    CORES="$(ask "CPU" "CPU cores:" "$CORES")" || cancelled
    RAM="$(ask "Memory" "Memory in MB:" "$RAM")" || cancelled
    DISK="$(ask "Disk" "Disk size in GB:" "$DISK")" || cancelled
    pick_storage
    pick_bridge
    VLAN="$(ask "VLAN" "VLAN tag (1-4094); leave empty for none:" "$VLAN")" || cancelled
    NET="$(ask "IPv4" "IPv4: dhcp, or a static address with its prefix (e.g. 192.168.40.50/24):" "$NET")" || cancelled
    if [[ "$NET" != "dhcp" ]]; then
      GATE="$(ask "Gateway" "Gateway IPv4 address:" "$GATE")" || cancelled
    else
      GATE=""
    fi
    MTU="$(ask "MTU" "MTU; leave empty for the bridge's:" "$MTU")" || cancelled
    NS="$(ask "DNS server" "DNS server IPv4; leave empty to copy the host's.\n(Set it if the VLAN can't reach the host's DNS server.)" "$NS")" || cancelled
    SD="$(ask "DNS search domain" "DNS search domain; leave empty to copy the host's:" "$SD")" || cancelled
    MAC="$(ask "MAC address" "MAC address; leave empty for a random one:" "$MAC")" || cancelled
    IPV6="$(whiptail --backtitle "$BACKTITLE" --title "IPv6" --radiolist "IPv6:" 12 60 3 \
      none "No IPv6" "$([[ $IPV6 == none ]] && echo ON || echo OFF)" \
      auto "SLAAC" "$([[ $IPV6 == auto ]] && echo ON || echo OFF)" \
      dhcp "DHCPv6" "$([[ $IPV6 == dhcp ]] && echo ON || echo OFF)" 3>&1 1>&2 2>&3)" || cancelled
    VERSION="$(ask "Version" "Release to install (e.g. 0.11.0):" "$VERSION")" || cancelled; VERSION="${VERSION#v}"
    if whiptail --backtitle "$BACKTITLE" --title "Verbose" --defaultno --yesno "Show every command's output while installing?" 8 60; then VERBOSE=yes; else VERBOSE=no; fi

    local problem
    problem="$(problems)"
    if [[ -z "$problem" ]]; then
      return
    fi
    whiptail --backtitle "$BACKTITLE" --title "Check the settings" --msgbox "$problem" 9 70
  done
}

summary() {
  cat <<EOF
  ${BOLD}Container${CL}   $CTID, $HN, Debian 13, unprivileged
  ${BOLD}Resources${CL}   $CORES cores, $RAM MB memory, $DISK GB on $STORAGE
  ${BOLD}Network${CL}     $BRIDGE${VLAN:+, VLAN $VLAN}, IPv4 $NET${GATE:+ via $GATE}${MTU:+, MTU $MTU}, IPv6 $IPV6
  ${BOLD}DNS${CL}         ${NS:-copied from the host}${SD:+, search $SD}
  ${BOLD}Install${CL}     $APP $VERSION
EOF
}

# ---------------------------------------------------------------- the work, as steps

latest_version() {
  local url
  url="$(curl -fsSLI -o /dev/null -w '%{url_effective}' "https://github.com/$REPO/releases/latest")" || return 1
  [[ "$url" == */tag/v* ]] || return 1
  printf '%s' "${url##*/v}"
}

# Steps run in a subshell, so anything a later step needs (the template, the address) is found here or passed through a file.
newest_template() {
  pveam available --section system | awk '$2 ~ /^debian-13-standard_.*_amd64\.tar\.zst$/ { print $2 }' | sort -V | tail -n 1
}

create_container() {
  local net="name=eth0,bridge=$BRIDGE,ip=$NET"
  [[ -z "$GATE" ]] || net+=",gw=$GATE"
  [[ "$IPV6" == "none" ]] || net+=",ip6=$IPV6"
  [[ -z "$VLAN" ]] || net+=",tag=$VLAN"
  [[ -z "$MTU" ]] || net+=",mtu=$MTU"
  [[ -z "$MAC" ]] || net+=",hwaddr=$MAC"
  local -a dns=()
  [[ -z "$NS" ]] || dns+=(--nameserver "$NS")
  [[ -z "$SD" ]] || dns+=(--searchdomain "$SD")
  # Unprivileged; nesting lets systemd run its services in Debian 13.
  pct create "$CTID" "$TEMPLATE_STORAGE:vztmpl/$TEMPLATE" \
    --hostname "$HN" --cores "$CORES" --memory "$RAM" --swap 512 \
    --rootfs "$STORAGE:$DISK" --net0 "$net" "${dns[@]}" \
    --unprivileged 1 --features nesting=1 --onboot 1 --tags reunion \
    --description "$APP $VERSION"
}

# The container's IPv4 address on eth0, once it has one (60 s), into the state file.
STATE="/tmp/reunion-create-$$.state"
wait_for_address() {
  local address
  for _ in $(seq 1 30); do
    address="$(pct exec "$CTID" -- ip -4 -o addr show dev eth0 scope global 2>/dev/null | awk '{ sub(/\/.*/, "", $4); print $4; exit }' || true)"
    if [[ -n "$address" ]]; then echo "$address" >"$STATE"; echo "Address: $address"; return 0; fi
    sleep 2
  done
  echo "No IPv4 address on eth0 after 60 s: check the bridge${VLAN:+, VLAN $VLAN} and DHCP (or the static address)."
  return 1
}

# Names resolve, with a time limit on each try: a DNS server the container can't reach makes every lookup hang.
wait_for_dns() {
  for _ in $(seq 1 10); do
    if timeout 6 pct exec "$CTID" -- getent hosts github.com; then return 0; fi
    sleep 2
  done
  echo "The container can't look up github.com. Its /etc/resolv.conf:"
  pct exec "$CTID" -- cat /etc/resolv.conf || true
  echo "Choose Advanced settings and set a DNS server the container's network${VLAN:+ (VLAN $VLAN)} can reach."
  return 1
}

install_reunion() {
  local base="https://github.com/$REPO/releases/download/v$VERSION"
  # Inside the container. SHA256SUMS checks both downloads before anything is unpacked.
  pct exec "$CTID" -- env LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive bash -euo pipefail -c "
    apt-get update
    apt-get install -y curl ca-certificates
    mkdir -p /root/reunion-install && cd /root/reunion-install
    for f in reunion-server-$VERSION-linux-x64.tar.gz reunion-deploy-$VERSION.tar.gz SHA256SUMS; do
      curl -fsSL --retry 3 -o \"\$f\" '$base/'\"\$f\"
    done
    grep -F -e ' reunion-server-$VERSION-linux-x64.tar.gz' -e ' reunion-deploy-$VERSION.tar.gz' SHA256SUMS | sha256sum -c -
    tar -xzf reunion-deploy-$VERSION.tar.gz
    bash deploy/install.sh /root/reunion-install/reunion-server-$VERSION-linux-x64.tar.gz
  "
}

# The newest token in this boot's log: a token stops working when the server restarts, and install.sh restarts it once.
read_token() {
  local token=""
  for _ in $(seq 1 30); do
    token="$(pct exec "$CTID" -- journalctl -u reunion -b --no-pager -o cat 2>/dev/null \
      | grep 'FIRST-RUN SETUP' | tail -n 1 | sed -E 's/.*setup token ([^ ]+) to make.*/\1/' || true)"
    [[ -n "$token" ]] && { printf '%s' "$token"; return 0; }
    sleep 2
  done
}

# ---------------------------------------------------------------- main

header_info
[[ $EUID -eq 0 ]] || { msg_error "Run this as root on the Proxmox host."; exit 1; }
if ! command -v pct >/dev/null || ! command -v pveam >/dev/null; then msg_error "This is not a Proxmox host (no pct or pveam)."; exit 1; fi
[[ "$(dpkg --print-architecture 2>/dev/null || echo amd64)" == "amd64" ]] || { msg_error "The server is built for amd64 hosts only."; exit 1; }

if [[ -z "$VERSION" ]]; then
  VERSION="$(latest_version)" || { msg_error "Can't find the latest release at github.com/$REPO."; exit 1; }
fi
VERSION="${VERSION#v}"
[[ -n "$CTID" ]] || CTID="$(pvesh get /cluster/nextid)"
[[ -n "$STORAGE" ]] || STORAGE="$(storages | awk 'NR == 1 { print $1 }')"
[[ -n "$STORAGE" ]] || { msg_error "No active storage holds containers."; exit 1; }

if [[ -z "$MODE" ]]; then
  if [[ -t 0 && -t 1 ]]; then
    MODE="$(whiptail --backtitle "$BACKTITLE" --title "$APP $VERSION" --menu \
      "A new LXC container with $APP.\n\nDefault: $CORES cores, $RAM MB, $DISK GB, DHCP on $BRIDGE, no VLAN." 15 64 2 \
      default "Default settings" advanced "Advanced settings (VLAN, static IP, DNS, ...)" 3>&1 1>&2 2>&3)" || cancelled
  else
    MODE=default
  fi
fi
if [[ "$MODE" == "advanced" ]]; then advanced_settings; fi

problem="$(problems)"
[[ -z "$problem" ]] || { msg_error "$problem"; exit 1; }

echo "${BOLD}Settings${CL}"
summary
echo
if [[ -t 0 && -t 1 && "$MODE" == "advanced" ]]; then
  whiptail --backtitle "$BACKTITLE" --title "Create the container?" --yesno "$(summary | sed -E 's/\x1b\[[0-9;]*m//g')" 13 76 || cancelled
fi

: >"$LOG"
step "Updating the template list" pveam update
TEMPLATE="$(newest_template)"
[[ -n "$TEMPLATE" ]] || die "No Debian 13 template is available from pveam."
if grep -qF "$TEMPLATE" <<<"$(pveam list "$TEMPLATE_STORAGE")"; then
  msg_ok "Template $TEMPLATE"
else
  step "Downloading $TEMPLATE" pveam download "$TEMPLATE_STORAGE" "$TEMPLATE"
fi
step "Creating container $CTID" create_container
CREATED=yes
step "Starting container $CTID" pct start "$CTID"
step "Waiting for an IPv4 address${VLAN:+ on VLAN $VLAN}" wait_for_address
IP="$(cat "$STATE")"; rm -f "$STATE"
step "Checking DNS inside the container" wait_for_dns
step "Installing $APP $VERSION (PostgreSQL, the server, its service)" install_reunion
TOKEN="$(read_token)"
trap - ERR

cat <<EOF

 ${CM} ${GN}$APP $VERSION is running in container $CTID.${CL}

   Open:   ${BL}http://$IP:5000/setup${CL}
   Token:  ${BOLD}${TOKEN:-not found yet. Read it with:  pct exec $CTID -- journalctl -u reunion | grep 'FIRST-RUN SETUP'}${CL}

   Enter the token to make the first administrator. It works once, and changes if the server restarts first (read the new one
   with the command above). Then put the server behind HTTPS: see docs/SelfHosting.md. Log: $LOG
EOF
