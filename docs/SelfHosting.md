# Self-hosting Reunion Literary Editor

For a Debian 13 container (Proxmox LXC or similar). Tried in a Docker container with systemd, not yet on a real LXC.

## Install on Proxmox in one line
On the Proxmox host, as root:
```
bash -c "$(curl -fsSL https://github.com/Ryan-Timmerman/Reunion-Literary-Editor/releases/latest/download/proxmox-create.sh)"
```
Choose **Default settings** (unprivileged Debian 13, next free ID, 2 cores, 2 GB, 8 GB disk, DHCP on `vmbr0`, no VLAN) or **Advanced settings** (ID, hostname or FQDN, CPU, memory, disk, storage, template storage, bridge, VLAN tag, static IPv4 and gateway, MTU, DNS server and search domain, MAC, IPv6, version, verbose output). It installs that release with the steps below (downloads checked against `SHA256SUMS`) and prints the address and the setup token.

Without menus (scripts, or no terminal): set `var_*` in front, e.g. `var_mode=default var_vlan=40 var_ip=192.168.40.50/24 var_gateway=192.168.40.1 bash -c "$(curl ...)"`. The script's header lists them all. It checks every setting, and that the release exists, before it makes anything; an unknown `var_mode` or `var_mode=advanced` without a terminal is an error. Release 0.11.0's script used other names (`CTID`, `CT_HOSTNAME`, `MEMORY`, `IP`, `REUNION_VERSION`, ...): newer scripts refuse them and name the `var_*` to use instead.

If a step fails, or you press Ctrl-C, it shows the end of the log. On a terminal it offers to remove the half-made container; without one it prints the commands to remove it. "Checking DNS inside the container" failing means the container can't reach the DNS server it copied from the host (common on a VLAN): run again with Advanced settings and set a DNS server on that network; if the container can't reach its gateway, it says so instead. "Checking the internet from the container" failing means names resolve but a firewall blocks github.com (HTTPS) or deb.debian.org (HTTP). The container downloads from Debian and GitHub while it installs; the server itself makes no outbound calls.

## Update on Proxmox
Run the same line again on the Proxmox host. If it finds a container tagged `reunion` it offers **Update**: it downloads the latest release into the container (checked against `SHA256SUMS`), runs that release's `deploy/update.sh` (below), and can take a container snapshot first. It refuses an older version. Without menus: `var_mode=update var_ctid=105 bash -c "$(curl ...)"` (`var_ctid` is needed only with several Reunion containers, or an untagged one; also `var_version`, `var_snapshot=yes`). The container must be running.

## Install
1. Download `reunion-server-<version>-linux-x64.tar.gz` and `SHA256SUMS` from the GitHub release, and `reunion-deploy-<version>.tar.gz` (unpack it: it holds `deploy/`).
2. As root: `deploy/install.sh reunion-server-<version>-linux-x64.tar.gz`
3. Find the setup token: `journalctl -u reunion | grep "FIRST-RUN SETUP"`, open `http://<host>:5000/setup`, enter it, make the first administrator.

The build is self-contained: no .NET to install. .NET security fixes arrive only with a new release, so update when one is published.

## Settings
Order, last wins: the app's `appsettings.json`, `/etc/reunion/appsettings.json`, environment variables (`/etc/reunion/reunion.env`), command line.

| Setting (env name) | Meaning |
|---|---|
| `Reunion__Database` | `Postgres` for a server |
| `ConnectionStrings__Reunion` | PostgreSQL connection string, as `reunion_owner` |
| `AllowedHosts` | Names and addresses people use to reach the server, `;`-separated. `install.sh` fills in the machine's own; add a DNS name or proxy domain, or a new address, or requests get 400 |
| `ASPNETCORE_URLS` | Listen address, default `http://0.0.0.0:5000` |
| `Reunion__TrustForwardedHeaders` | `true` only behind a reverse proxy |
| `Reunion__DataProtectionKeysPath` | Cookie-signing keys, default `/var/lib/reunion/keys` |
| `Reunion__MaxImportBytes` | Largest `.trw3` import |
| `Reunion__InstanceLabel`, `Reunion__InstanceColor` | Banner on every page |

Health: `/healthz` (alive) and `/healthz/ready` (database answers).

## HTTPS and reverse proxy
Use HTTPS: passkeys and clipboard copy need it. Pass WebSockets through (Blazor Server needs them) and set `Reunion__TrustForwardedHeaders=true`, then `systemctl restart reunion`.

Caddy:
```
reunion.example.lan {
    reverse_proxy localhost:5000
}
```
nginx (inside `server`): `location / { proxy_pass http://localhost:5000; proxy_http_version 1.1; proxy_set_header Upgrade $http_upgrade; proxy_set_header Connection "upgrade"; proxy_set_header Host $host; proxy_set_header X-Forwarded-For $remote_addr; proxy_set_header X-Forwarded-Proto $scheme; }`

Nginx Proxy Manager: turn on "Websockets Support". Traefik handles WebSockets by default.

## Update
`deploy/update.sh reunion-server-<new>-linux-x64.tar.gz` backs up, installs any missing system packages, switches the program and `reunion.service` (put local service changes in a drop-in, `systemctl edit reunion`), waits for `/healthz/ready`, and goes back to the old program if the new one doesn't start. Migrations only go forward: if the failed version had migrated the database, restore the backup.

To try a build of your own checkout on the server, from Windows: `powershell -ExecutionPolicy Bypass -File scripts/Update-Server.ps1 -Server root@reunion.lan` (Windows refuses unsigned scripts by default). It builds, copies, runs `update.sh`, and removes its temporary files on both ends.

## Backup and restore
`deploy/backup.sh` writes a database dump and the keys to `/var/backups/reunion`. Keep both together and private.

`deploy/restore.sh <dump> <keys.tar.gz>` replaces the database and keys with a backup. On a new machine, run `install.sh` first.

## Troubleshooting
`journalctl -u reunion -n 100`; `curl localhost:5000/healthz/ready`; check `/etc/reunion/reunion.env` exists and PostgreSQL runs.
