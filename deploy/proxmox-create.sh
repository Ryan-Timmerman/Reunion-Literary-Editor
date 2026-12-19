#!/usr/bin/env bash
# Reunion Literary Editor: a new Proxmox LXC container with the server, PostgreSQL and a systemd service, then the setup token.
# Where a Reunion container already exists, the same line also offers to update it to the latest release.
# Run on the Proxmox host as root:
#   bash -c "$(curl -fsSL https://github.com/Ryan-Timmerman/Reunion-Literary-Editor/releases/latest/download/proxmox-create.sh)"
#
# It asks "Default settings" or "Advanced settings" (ID, name, CPU, memory, disk, storage, template storage, bridge, VLAN, static IP,
# gateway, MTU, DNS, IPv6, version). Without a terminal, or with var_mode=default, it uses the defaults and any var_* below without asking:
#   var_ctid var_hostname var_cpu var_ram var_disk var_storage var_template_storage var_bridge var_vlan var_ip (dhcp or CIDR)
#   var_gateway var_mtu var_dns var_searchdomain var_mac var_ipv6 (none, auto, dhcp) var_version var_verbose (yes/no)
#   var_mode (default, or advanced, which needs a terminal, or update)
# Updating reads var_mode=update, var_ctid (needed if there are several Reunion containers), var_version and var_snapshot (yes/no).
#   e.g.  var_vlan=40 var_mode=default bash -c "$(curl -fsSL .../proxmox-create.sh)"
# The container downloads from Debian and GitHub while it installs (the installer's choice); the server itself makes no outbound calls.
set -Eeuo pipefail

# Release 0.11.0 read other names. Ignoring them would quietly install with the defaults, so refuse. This runs before the script sets
# any of these names itself, and printenv sees only what came from the environment.
renamed=""
for pair in CTID:var_ctid CT_HOSTNAME:var_hostname CORES:var_cpu MEMORY:var_ram DISK:var_disk STORAGE:var_storage \
            TEMPLATE_STORAGE:var_template_storage BRIDGE:var_bridge IP:var_ip REUNION_VERSION:var_version REUNION_REPO:var_repo; do
  if printenv "${pair%%:*}" >/dev/null; then renamed+="   ${pair%%:*}  ->  ${pair#*:}"$'\n'; fi
done
if [[ -n "$renamed" ]]; then
  printf 'These settings were renamed; set the new names instead (and unset the old ones):\n%s' "$renamed" >&2
  exit 1
fi
unset renamed pair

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
TEMPLATE_STORAGE="${var_template_storage:-}"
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
CREATED=""   # yes once the container exists; maybe if Ctrl-C stopped "Creating container" part way
CREATING=""
STEP_PID=""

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

# Runs a step in the background: a spinner while it works (its output goes to the log), or its output on screen with
# var_verbose=yes. In the background so Ctrl-C reaches the script at once (see interrupted).
step() {
  local text="$1" rc=0 i=0
  local -a frames=(⠋ ⠙ ⠹ ⠸ ⠼ ⠴ ⠦ ⠧ ⠇ ⠏)
  shift
  echo "---- $text" >>"$LOG"
  # The step runs without the ERR trap: its failure is reported here, once.
  if [[ "$VERBOSE" == "yes" ]]; then
    printf '   %s...\n' "$text"
    ( trap - ERR; "$@" ) > >(tee -a "$LOG") 2>&1 &
    STEP_PID=$!
    wait "$STEP_PID" || rc=$?
  else
    ( trap - ERR; "$@" ) >>"$LOG" 2>&1 &
    STEP_PID=$!
    while kill -0 "$STEP_PID" 2>/dev/null; do
      if [[ -t 1 ]]; then printf '\r %s %s ' "${YW}${frames[i++ % ${#frames[@]}]}${CL}" "$text"; fi
      sleep 0.15
    done
    wait "$STEP_PID" || rc=$?
  fi
  STEP_PID=""
  if [[ $rc -eq 0 ]]; then
    msg_ok "$text"
  else
    msg_error "$text"
    failed
  fi
}

# A process and everything it started (a step's subshell runs pct, which runs more).
kill_tree() {
  local child
  for child in $(pgrep -P "$1" 2>/dev/null || true); do kill_tree "$child"; done
  kill -TERM "$1" 2>/dev/null || true
}

# A failure: the end of the log, and the half-made container offered for removal (on a terminal; otherwise how to remove it).
failed() {
  local code="${1:-1}"
  trap - ERR INT TERM
  echo
  if [[ "$VERBOSE" != "yes" && -s "$LOG" ]]; then
    echo "${YW}Last lines of the log ($LOG):${CL}"
    tail -n 15 "$LOG" | sed 's/^/   /'
  fi
  # Stopped while creating: there's a container only if pct got that far.
  if [[ "$CREATED" == "maybe" ]] && ! pct config "$CTID" >/dev/null 2>&1; then CREATED=""; fi
  if [[ -n "$CREATED" ]]; then
    if [[ -t 0 && -t 1 ]] && whiptail --backtitle "$BACKTITLE" --title "Install failed" --defaultno \
         --yesno "The install stopped.\n\nRemove container $CTID? (No keeps it to look into: pct enter $CTID)" 11 64; then
      [[ "$CREATED" == "maybe" ]] && { pct unlock "$CTID" >>"$LOG" 2>&1 || true; }
      pct stop "$CTID" >>"$LOG" 2>&1 || true
      if pct destroy "$CTID" >>"$LOG" 2>&1; then
        msg_ok "Removed container $CTID"
      else
        msg_error "Couldn't remove container $CTID (see the end of $LOG). Try: pct unlock $CTID; pct stop $CTID; pct destroy $CTID"
      fi
    else
      msg_info "Container $CTID is kept. To remove it: pct stop $CTID; pct destroy $CTID"
    fi
  fi
  exit "$code"
}

die() { msg_error "$1"; failed; }

# Ctrl-C or kill: stop the running step (a background step doesn't get the terminal's Ctrl-C), then the same as a failure.
interrupted() {
  trap - INT TERM
  if [[ -n "$STEP_PID" ]]; then
    kill_tree "$STEP_PID"
    wait "$STEP_PID" 2>/dev/null || true
  fi
  [[ -z "$CREATING" ]] || CREATED=maybe
  msg_error "Interrupted"
  failed 130
}

trap 'die "Unexpected error on line $LINENO (log: $LOG)"' ERR
trap interrupted INT TERM

# ---------------------------------------------------------------- checks
# Helpers whose output is used in $(...) end with "|| true" and print nothing on failure: under set -E a failing command inside
# $(...) would run the ERR trap there, and its "Unexpected error" would hide the real message. The caller checks for empty output.

valid_int() { [[ "$1" =~ ^(0|[1-9][0-9]{0,9})$ ]] && (( $1 >= $2 && $1 <= $3 )); }
valid_ipv4() {
  local IFS=. part
  local -a parts
  [[ "$1" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]] || return 1
  read -ra parts <<<"$1"
  for part in "${parts[@]}"; do (( 10#$part < 256 )) || return 1; done
}
valid_cidr() { [[ "$1" == */* ]] && valid_ipv4 "${1%/*}" && valid_int "${1##*/}" 1 32; }
valid_mac() { [[ "$1" =~ ^([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$ ]]; }
valid_version() { [[ "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; }
# A name or a fully qualified name, as Proxmox takes it: dot-separated labels, at most 253 characters.
valid_hostname() {
  local IFS=. label
  local -a labels
  (( ${#1} >= 1 && ${#1} <= 253 )) || return 1
  [[ "$1" != .* && "$1" != *. && "$1" != *..* ]] || return 1
  read -ra labels <<<"$1"
  for label in "${labels[@]}"; do [[ "$label" =~ ^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$ ]] || return 1; done
}

# IDs used anywhere in the cluster (pct and qm status only see this node).
cluster_ids() {
  pvesh get /cluster/resources --type vm --output-format json 2>/dev/null | grep -oE '"vmid": *[0-9]+' | grep -oE '[0-9]+$' || true
}
free_ctid() {
  ! pct status "$1" >/dev/null 2>&1 && ! qm status "$1" >/dev/null 2>&1 && ! grep -qx "$1" <<<"$(cluster_ids)"
}

# pvesm exits non-zero when any storage is offline, but still lists the rest.
pvesm_list() { pvesm status -content "$1" 2>/dev/null || true; }
storages() { pvesm_list "$1" | awk 'NR > 1 && $3 == "active" { printf "%s %s/%dGB-free\n", $1, $2, $6 / 1048576 }' || true; }
has_storage() { awk -v s="$2" '$1 == s { found = 1 } END { exit !found }' <<<"$(storages "$1")"; }
bridges() { ip -o link show type bridge 2>/dev/null | awk -F': ' '{ sub(/@.*/, "", $2); print $2 }' || true; }

# The release's files exist, checked before anything is made (a typo would otherwise fail halfway through the install).
release_problem() {
  local rc=0
  if [[ "$VERSION" == 0.0.0-dev* ]]; then
    echo "Version $VERSION is a development build, not a release: set var_version to a release, e.g. 0.11.0."
    return
  fi
  curl -fsSLI --connect-timeout 10 --max-time 30 -o /dev/null "https://github.com/$REPO/releases/download/v$VERSION/SHA256SUMS" 2>/dev/null || rc=$?
  case $rc in
    0) ;;
    22) echo "There is no release v$VERSION at github.com/$REPO/releases. Check the version." ;;
    *) echo "This host can't reach github.com to check release v$VERSION (curl error $rc). The install downloads from there." ;;
  esac
}

# Every setting, whichever way it was given. Returns the first problem, or nothing.
problems() {
  valid_int "$CTID" 100 999999999 || { echo "Container ID must be a number from 100 (no leading zeros)."; return; }
  free_ctid "$CTID" || { echo "ID $CTID is already used by a container or VM in this cluster."; return; }
  valid_hostname "$HN" \
    || { echo "Hostname \"$HN\": a name or FQDN of dot-separated labels (lowercase letters, digits, hyphens; not starting or ending with a hyphen), at most 253 characters."; return; }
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
  [[ "$VERBOSE" =~ ^(yes|no)$ ]] || { echo "var_verbose must be yes or no."; return; }
  ip link show "$BRIDGE" >/dev/null 2>&1 || { echo "There is no bridge $BRIDGE on this host."; return; }
  has_storage rootdir "$STORAGE" || { echo "Storage \"$STORAGE\" isn't an active storage that holds containers (pvesm status -content rootdir)."; return; }
  has_storage vztmpl "$TEMPLATE_STORAGE" \
    || { echo "Template storage \"$TEMPLATE_STORAGE\" isn't an active storage that holds templates (pvesm status -content vztmpl)."; return; }
  valid_version "$VERSION" || { echo "Version \"$VERSION\" must look like 0.11.0 (see github.com/$REPO/releases)."; return; }
  release_problem
}

# ---------------------------------------------------------------- dialogs

# whiptail on a terminal; Cancel or Esc leaves.
ask() { # title, text, default
  local value
  value="$(whiptail --backtitle "$BACKTITLE" --title "$1" --inputbox "$2" 10 70 "$3" 3>&1 1>&2 2>&3)" || return 1
  printf '%s' "$value"
}
cancelled() { trap - ERR INT TERM; [[ -t 1 ]] && clear; echo "Cancelled: nothing was made."; exit 0; }

# A radiolist of the active storages with this content, when there is more than one to choose from.
pick_storage() { # content, title, text, current; prints the choice
  local -a items=()
  local name info
  while read -r name info; do items+=("$name" "$info" "$([[ "$name" == "$4" ]] && echo ON || echo OFF)"); done < <(storages "$1")
  if (( ${#items[@]} > 3 )); then
    whiptail --backtitle "$BACKTITLE" --title "$2" --radiolist "$3" 16 64 6 "${items[@]}" 3>&1 1>&2 2>&3 || return 1
  else
    printf '%s' "$4"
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
    HN="$(ask "Hostname" "Hostname, or a full name like reunion.home.lan (lowercase letters, digits, hyphens):" "$HN")" || cancelled; HN="${HN,,}"
    CORES="$(ask "CPU" "CPU cores:" "$CORES")" || cancelled
    RAM="$(ask "Memory" "Memory in MB:" "$RAM")" || cancelled
    DISK="$(ask "Disk" "Disk size in GB:" "$DISK")" || cancelled
    STORAGE="$(pick_storage rootdir "Storage" "Where the container's disk goes:" "$STORAGE")" || cancelled
    TEMPLATE_STORAGE="$(pick_storage vztmpl "Template storage" "Where the Debian 13 template is kept:" "$TEMPLATE_STORAGE")" || cancelled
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
    problem="$(problems)" || true
    if [[ -z "$problem" ]]; then
      return
    fi
    whiptail --backtitle "$BACKTITLE" --title "Check the settings" --msgbox "$problem" 10 70
  done
}

summary() {
  cat <<EOF
  ${BOLD}Container${CL}   $CTID, $HN, Debian 13 (template on $TEMPLATE_STORAGE), unprivileged
  ${BOLD}Resources${CL}   $CORES cores, $RAM MB memory, $DISK GB on $STORAGE
  ${BOLD}Network${CL}     $BRIDGE${VLAN:+, VLAN $VLAN}, IPv4 $NET${GATE:+ via $GATE}${MTU:+, MTU $MTU}, IPv6 $IPV6
  ${BOLD}DNS${CL}         ${NS:-copied from the host}${SD:+, search $SD}
  ${BOLD}Install${CL}     $APP $VERSION
EOF
}

# ---------------------------------------------------------------- the work, as steps

# The newest release's version, or nothing.
latest_version() {
  local url
  url="$(curl -fsSLI --connect-timeout 10 --max-time 30 -o /dev/null -w '%{url_effective}' "https://github.com/$REPO/releases/latest")" || return 0
  [[ "$url" != */tag/v* ]] || printf '%s' "${url##*/v}"
}

# Steps run in a subshell, so anything a later step needs (the template, the address) is found here or passed through a file.
newest_template() {
  pveam available --section system 2>/dev/null | awk '$2 ~ /^debian-13-standard_.*_amd64\.tar\.zst$/ { print $2 }' | sort -V | tail -n 1 || true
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

# When names don't resolve, a gateway the container can't reach is the likelier cause: says so (and succeeds) if that's it.
gateway_hint() {
  local gw rc=0
  gw="$(pct exec "$CTID" -- ip -4 route show default 2>/dev/null | awk '{ print $3; exit }' || true)"
  if [[ -z "$gw" ]]; then
    echo "The container has no default route: check the gateway${GATE:+ ($GATE)} or the DHCP server."
    return 0
  fi
  timeout 15 pct exec "$CTID" -- ping -c 2 -W 3 "$gw" || rc=$?
  # 1: no answer (124: timed out). Anything else (no ping in the container) proves nothing.
  if (( rc == 1 || rc == 124 )); then
    echo "The container can't reach its gateway $gw: check the gateway address, the VLAN tag${VLAN:+ ($VLAN)} and the bridge ($BRIDGE)."
    echo "(If $gw is right but doesn't answer ping, set a DNS server in Advanced settings instead.)"
    return 0
  fi
  return 1
}

# Names resolve, with a time limit on each try: a DNS server the container can't reach makes every lookup hang.
wait_for_dns() {
  for _ in $(seq 1 10); do
    if timeout 6 pct exec "$CTID" -- getent hosts github.com; then return 0; fi
    sleep 2
  done
  echo "The container can't look up github.com."
  if gateway_hint; then return 1; fi
  echo "Its /etc/resolv.conf:"
  pct exec "$CTID" -- cat /etc/resolv.conf || true
  echo "Choose Advanced settings and set a DNS server the container's network${VLAN:+ (VLAN $VLAN)} can reach."
  return 1
}

# The install needs GitHub (HTTPS) and Debian's mirror (HTTP). Checked with bash alone (the template may not have curl), each with a
# time limit, so a firewall that drops the traffic fails here in seconds instead of hanging the install.
check_internet() {
  local target failed_any=""
  for target in github.com/443 deb.debian.org/80; do
    if timeout 15 pct exec "$CTID" -- timeout 10 bash -c "exec 3<>/dev/tcp/$target"; then
      echo "Connected to ${target%/*} port ${target#*/}."
    else
      echo "Can't connect to ${target%/*} port ${target#*/} within 10 s."
      failed_any=yes
    fi
  done
  [[ -n "$failed_any" ]] || return 0
  echo "Names resolve but the container can't connect out. A firewall (Proxmox's, the VLAN's or the router's) may block it:"
  echo "the install needs github.com (HTTPS) and deb.debian.org (HTTP) for a few minutes."
  return 1
}

install_reunion() {
  local base="https://github.com/$REPO/releases/download/v$VERSION"
  # Inside the container. apt gets time limits (its own are minutes per mirror), kept for install.sh's apt calls too; curl gives up on
  # a connection that doesn't open in 10 s or stalls for a minute. SHA256SUMS checks both downloads before anything is unpacked.
  pct exec "$CTID" -- env LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive bash -euo pipefail -c "
    echo 'Acquire::http::Timeout \"30\"; Acquire::https::Timeout \"30\"; Acquire::Retries \"3\";' >/etc/apt/apt.conf.d/80reunion-timeouts
    apt-get update
    apt-get install -y curl ca-certificates
    mkdir -p /root/reunion-install && cd /root/reunion-install
    for f in reunion-server-$VERSION-linux-x64.tar.gz reunion-deploy-$VERSION.tar.gz SHA256SUMS; do
      curl -fsSL --connect-timeout 10 --speed-limit 1024 --speed-time 60 --retry 3 --retry-delay 2 -o \"\$f\" '$base/'\"\$f\"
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
  return 0
}

# ---------------------------------------------------------------- update

# Containers this script made (tagged reunion) on this node.
reunion_containers() {
  local id
  for id in $(pct list 2>/dev/null | awk 'NR > 1 { print $1 }'); do
    if pct config "$id" 2>/dev/null | grep -qE '^tags:(.*[ ;,])?reunion([ ;,]|$)'; then echo "$id"; fi
  done
}

installed_version() {
  local path
  path="$(pct exec "$CTID" -- readlink /opt/reunion/current 2>/dev/null || true)"
  printf '%s' "${path##*/}"
}

# $1 is older than $2. "~" sorts a pre-release (1.0.0-rc1) before its release.
older_than() {
  local tilde='~'
  [[ "$1" != "$2" && "$(printf '%s\n%s\n' "${1//-/$tilde}" "${2//-/$tilde}" | sort -V | head -n 1)" == "${1//-/$tilde}" ]]
}

pick_container() { # the containers found
  local -a items=()
  local id
  if [[ $# -eq 1 ]]; then CTID="$1"; return; fi
  [[ $# -gt 1 ]] || die "No container tagged reunion on this node: set var_ctid to the one to update."
  [[ -t 0 && -t 1 ]] || die "Several Reunion containers ($*): set var_ctid to the one to update."
  for id in "$@"; do items+=("$id" "$(pct config "$id" | awk '$1 == "hostname:" { print $2 }')"); done
  CTID="$(whiptail --backtitle "$BACKTITLE" --title "Update" --menu "The container to update:" 16 64 6 "${items[@]}" 3>&1 1>&2 2>&3)" || cancelled
}

# The new release's own deploy/update.sh does the work: backup, switch, health check, and back to the old program if that fails.
upgrade_reunion() {
  local base="https://github.com/$REPO/releases/download/v$VERSION"
  pct exec "$CTID" -- env LC_ALL=C.UTF-8 DEBIAN_FRONTEND=noninteractive bash -euo pipefail -c "
    work=\$(mktemp -d /root/reunion-update.XXXXXX) && cd \"\$work\"
    trap 'rm -rf \"\$work\"' EXIT
    for f in reunion-server-$VERSION-linux-x64.tar.gz reunion-deploy-$VERSION.tar.gz SHA256SUMS; do
      curl -fsSL --connect-timeout 10 --speed-limit 1024 --speed-time 60 --retry 3 --retry-delay 2 -o \"\$f\" '$base/'\"\$f\"
    done
    grep -F -e ' reunion-server-$VERSION-linux-x64.tar.gz' -e ' reunion-deploy-$VERSION.tar.gz' SHA256SUMS | sha256sum -c -
    tar -xzf reunion-deploy-$VERSION.tar.gz
    bash deploy/update.sh \"\$work/reunion-server-$VERSION-linux-x64.tar.gz\"
  "
}

update_container() {
  local current snapshot="${var_snapshot:-}" name problem
  [[ -z "$snapshot" || "$snapshot" =~ ^(yes|no)$ ]] || die "var_snapshot must be yes or no."
  if [[ -z "$CTID" ]]; then
    # shellcheck disable=SC2046  # one argument per container ID
    pick_container $(reunion_containers)
  fi
  valid_int "$CTID" 100 999999999 || die "Container ID must be a number from 100."
  grep -q running <<<"$(pct status "$CTID" 2>/dev/null || true)" \
    || die "Container $CTID isn't running on this node (pct start $CTID, then run this again)."
  current="$(installed_version)"
  [[ -n "$current" ]] || die "Container $CTID has no Reunion install (/opt/reunion/current)."
  if [[ "$current" == "$VERSION" ]]; then
    msg_ok "Container $CTID already runs $APP $VERSION."
    return
  fi
  ! older_than "$VERSION" "$current" \
    || die "Container $CTID runs $current, newer than $VERSION. Going back isn't supported: database migrations only go forward."
  valid_version "$VERSION" || die "Version \"$VERSION\" must look like 0.11.0."
  problem="$(release_problem)" || true
  [[ -z "$problem" ]] || die "$problem"

  if [[ -t 0 && -t 1 ]]; then
    whiptail --backtitle "$BACKTITLE" --title "Update container $CTID?" \
      --yesno "Update $APP from $current to $VERSION?\n\nThe database is backed up first. The server is down for a moment." 11 70 || cancelled
    if [[ -z "$snapshot" ]]; then
      snapshot=no
      if whiptail --backtitle "$BACKTITLE" --title "Snapshot" --defaultno \
           --yesno "Also take a container snapshot first? (Needs storage that supports snapshots.)" 9 70; then snapshot=yes; fi
    fi
  fi
  if [[ "$snapshot" == "yes" ]]; then
    name="reunion_pre_$(date -u +%Y%m%d_%H%M%S)"
    step "Taking snapshot $name" pct snapshot "$CTID" "$name"
  fi
  step "Updating $current to $VERSION" upgrade_reunion
  msg_ok "Container $CTID now runs $APP $VERSION."
  grep 'Backup written:' "$LOG" | tail -n 1 | sed 's/^/   /' || true
  [[ "$snapshot" != "yes" ]] || msg_info "Snapshot kept: $name. Remove it when you're happy: pct delsnapshot $CTID $name"
}

# ---------------------------------------------------------------- main

header_info
[[ $EUID -eq 0 ]] || { msg_error "Run this as root on the Proxmox host."; exit 1; }
if ! command -v pct >/dev/null || ! command -v pveam >/dev/null; then msg_error "This is not a Proxmox host (no pct or pveam)."; exit 1; fi
[[ "$(dpkg --print-architecture 2>/dev/null || echo amd64)" == "amd64" ]] || { msg_error "The server is built for amd64 hosts only."; exit 1; }
: >"$LOG"

case "$MODE" in
  "" | default | advanced | update) ;;
  *) msg_error "var_mode must be default, advanced or update, not \"$MODE\"."; exit 1 ;;
esac
if [[ "$MODE" == "advanced" ]] && ! [[ -t 0 && -t 1 ]]; then
  msg_error "Advanced settings need a terminal for their menus. Without one, use var_mode=default with var_* settings."
  exit 1
fi

if [[ -z "$VERSION" ]]; then
  VERSION="$(latest_version)"
  [[ -n "$VERSION" ]] || { msg_error "Can't find the latest release at github.com/$REPO (set var_version, or check this host's internet)."; exit 1; }
fi
VERSION="${VERSION#v}"

if [[ -z "$MODE" && -t 0 && -t 1 ]]; then
  FOUND="$(reunion_containers | xargs)"
  if [[ -n "$FOUND" ]]; then
    CHOICE="$(whiptail --backtitle "$BACKTITLE" --title "$APP $VERSION" --menu "Found Reunion in container: $FOUND" 12 64 2 \
      update "Update it to $VERSION" create "Create a new container" 3>&1 1>&2 2>&3)" || cancelled
    [[ "$CHOICE" != "update" ]] || MODE=update
  fi
fi
if [[ "$MODE" == "update" ]]; then
  update_container
  trap - ERR INT TERM
  exit 0
fi

if [[ -z "$CTID" ]]; then
  CTID="$(pvesh get /cluster/nextid 2>/dev/null || true)"
  [[ -n "$CTID" ]] || { msg_error "pvesh can't give the next free container ID: set var_ctid."; exit 1; }
fi
[[ -n "$STORAGE" ]] || STORAGE="$(storages rootdir | awk 'NR == 1 { print $1 }')"
[[ -n "$STORAGE" ]] || { msg_error "No active storage holds containers."; exit 1; }
if [[ -z "$TEMPLATE_STORAGE" ]]; then
  if has_storage vztmpl local; then TEMPLATE_STORAGE=local; else TEMPLATE_STORAGE="$(storages vztmpl | awk 'NR == 1 { print $1 }')"; fi
fi
[[ -n "$TEMPLATE_STORAGE" ]] || { msg_error "No active storage holds container templates (vztmpl)."; exit 1; }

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

problem="$(problems)" || true
[[ -z "$problem" ]] || { msg_error "$problem"; exit 1; }

echo "${BOLD}Settings${CL}"
summary
echo
if [[ -t 0 && -t 1 && "$MODE" == "advanced" ]]; then
  whiptail --backtitle "$BACKTITLE" --title "Create the container?" --yesno "$(summary | sed -E 's/\x1b\[[0-9;]*m//g')" 13 76 || cancelled
fi

step "Updating the template list" pveam update
TEMPLATE="$(newest_template)"
[[ -n "$TEMPLATE" ]] || die "No Debian 13 template is available from pveam."
if grep -qF "$TEMPLATE" <<<"$(pveam list "$TEMPLATE_STORAGE" 2>/dev/null || true)"; then
  msg_ok "Template $TEMPLATE"
else
  step "Downloading $TEMPLATE" pveam download "$TEMPLATE_STORAGE" "$TEMPLATE"
fi
CREATING=yes
step "Creating container $CTID" create_container
CREATING=""
CREATED=yes
step "Starting container $CTID" pct start "$CTID"
step "Waiting for an IPv4 address${VLAN:+ on VLAN $VLAN}" wait_for_address
IP="$(cat "$STATE")"; rm -f "$STATE"
step "Checking DNS inside the container" wait_for_dns
step "Checking the internet from the container" check_internet
step "Installing $APP $VERSION (PostgreSQL, the server, its service)" install_reunion
TOKEN="$(read_token)"
trap - ERR INT TERM

cat <<EOF

 ${CM} ${GN}$APP $VERSION is running in container $CTID.${CL}

   Open:   ${BL}http://$IP:5000/setup${CL}
   Token:  ${BOLD}${TOKEN:-not found yet (read it with the command below)}${CL}

   Enter the token to make the first administrator. It works once, and changes if the server restarts first. To read the current one:
     pct exec $CTID -- journalctl -u reunion | grep 'FIRST-RUN SETUP' | tail -n 1
   Then put the server behind HTTPS: see docs/SelfHosting.md. Log: $LOG
EOF
