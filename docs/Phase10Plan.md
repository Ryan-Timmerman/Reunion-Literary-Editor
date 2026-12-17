# Phase 10 plan: packaging and deployment

Prepared 2026-12-15 without writing code; **built 2026-12-17, see Phase 10 progress in `WebFeatureList.md`** for what is done and left. Source of truth stays `WebFeatureList.md`; when a decision below is
made, record it there (Phase 10 progress) and delete it from "Open decisions" here.

Scope, from the roadmap: Linux release artifacts and the self-hosting requirements (install script, systemd
service, migrations on start, health endpoint, update path), MAUI app packages, universe download (W-08, W-13.1,
A.10), keyboard shortcuts and help overlay (F-102), responsive polish (W-12).

## What already exists (verified in the code)

- **Migrations on start:** `DatabaseInitializer.InitializeAsync` and `MigrateAccountsAsync`, run from the
  `StartupStep` in `Host.Web/Program.cs`; `PostgresRowSecurity.VerifyEnforcedAsync` runs after them. Done.
- **First-run setup token** in the log (`HostLog.SetupToken`). Done.
- **Config:** `ConnectionStrings:Reunion`, `Reunion__Database`, `TrustForwardedHeaders`, `DataProtectionKeysPath`,
  `MaxImportBytes`, `InstanceLabel`/`InstanceColor`. Environment variables work (ASP.NET default).
- **Shortcuts:** `QuickActions.razor` (Ctrl+K quick open, Ctrl+Shift+K quick add) and Ctrl+S in `DocumentPage`, through
  `Toolbelt.Blazor.HotKeys2`, each with a `Description`. The package can list registered keys, which is what the help
  overlay needs.
- **CI:** Windows and Linux build and test (`.github/workflows/ci.yml`); no release job.
- **MAUI:** `ApplicationId net.reunionliterary.editor`, version 0.4 / 4, `WindowsPackageType=None` (unpackaged).
- **Not present:** health endpoint, `/api` download, systemd unit, install script, release workflow, config file
  location, help overlay, universe-download service and button. (`UniverseService` has no export.)

## Work items, in build order

### 10.1 Health endpoint and server config (small, do first)
- `GET /healthz` (anonymous, no data): 200 when the app is up; `/healthz/ready` also checks the database connects and
  migrations have run (use `AddHealthChecks` + a check on `AppStartup`). Must be allowed through the fallback
  authorization policy and the SQLite loopback middleware.
- Fixed config location: load `/etc/reunion/appsettings.json` (and `/etc/reunion/reunion.env` for the unit) when it
  exists, then environment variables. Write the order down in the docs. Defaults for data-protection keys under
  `/var/lib/reunion/keys` on Linux (currently `LocalApplicationData`, wrong for a service user).
- Listen address from `ASPNETCORE_URLS` (documented default `http://0.0.0.0:5000`).
- Logging to the journal only (`AddSystemd`/console); no telemetry. Check no outbound calls (existing rule).
- Tests: health endpoint (anonymous, 200/503), config precedence.

### 10.2 Release artifacts
- Release workflow `.github/workflows/release.yml`, triggered by a `v*` tag: `dotnet publish` Host.Web for
  `linux-x64` (self-contained, decided), tar.gz with a SHA-256 file, attached to a
  GitHub release. Version comes from the tag (set `Version`/`InformationalVersion`; also feed `InstanceInfo.ForThisBuild`
  and show it on the About/admin page and in `/healthz`).
- Also publish `reunion` CLI (linux-x64, win-x64) as a second asset.
- Local app artifacts, built in the same workflow or a Windows job: Windows (zip of the unpackaged app, or MSIX if
  signing is solved), Android `.apk` (and `.aab` only if a store is wanted), Linux GTK4 host (tar.gz now, `.deb` or
  Flatpak later). Sign nothing the user hasn't a key for; say so in the release notes.
- Dry run the workflow from a branch with `workflow_dispatch` before the first real tag.

### 10.3 systemd service and install script
- `deploy/reunion.service`: `User=reunion`, `EnvironmentFile=/etc/reunion/reunion.env`, `WorkingDirectory=/opt/reunion`,
  `Restart=on-failure`, hardening (`NoNewPrivileges`, `ProtectSystem=strict`, `ReadWritePaths=/var/lib/reunion`,
  `PrivateTmp`), `Type=notify` only if `AddSystemd` is used.
- `deploy/install.sh` (Debian 12/13 LXC, run as root, idempotent): install PostgreSQL only (the build is self-contained, no .NET runtime), create role `reunion_owner` (LOGIN, `CREATEROLE`, not superuser) and
  database owned by it, random password into `/etc/reunion/reunion.env` (mode 600), create the `reunion` user, unpack
  the release into `/opt/reunion/<version>` with a `current` symlink, install and start the unit, wait for
  `/healthz/ready`, print the URL and where to find the setup token (`journalctl -u reunion`). `reunion_app` is created
  by the first migration (A.11), so the script must not create it.
- `deploy/update.sh` (or `install.sh --update`): download, verify SHA-256, stop, unpack next to the old version, flip
  the symlink, start, check `/healthz/ready`, **roll back the symlink if it fails**; keep the last two versions.
  Back up first (below). Migrations run on start; they are forward-only, so rollback of a migrated database means
  restoring the backup. Say that plainly in the docs.
- Backup helper: `pg_dump` of the database plus the keys folder (the setup docs already say to back them up
  together). Consider a systemd timer; keep it opt-in.
- Reverse proxy doc (`docs/SelfHosting.md`): Caddy, nginx Proxy Manager and Traefik snippets, WebSocket pass-through
  (Blazor Server needs it), `Reunion__TrustForwardedHeaders=true`, why HTTPS matters (W-01.5: passkeys, clipboard).
- Test in the Proxmox test LXC or the Linux VM (DevEnvironmentSetup item 9). Add a CI smoke test if cheap: a Debian
  container runs `install.sh` against a local release tarball and polls `/healthz/ready`.

### 10.4 Universe download (W-08, W-13.1, A.10)
- `UniverseExportService` (Data): writes **one universe into a new SQLite file** with the same schema (A.10): config,
  nodes, all revisions, references, settings, palette, version tags, and the users named by `EditedBy`/`CreatedBy`
  (Id + DisplayName only). Excluded: autosaves, preferences, templates, all access tables and Identity. Keep
  `Universes.OwnerUserId`.
  - Create the file with the Sqlite context and its migrations, copy rows in batches by `IdChunks`, working through
    `IContentProtector` rules (A.13): content is copied as stored, unprotected-to-unprotected only; **refuse an
    encrypted universe** (not `IsProtected`, which only marks real work) (W-13.6, W-03.9). Copy the search index too or rebuild it on open (decide below).
  - Require `Manager` or higher (W-03.9), `IUniverseAccess` check, one read transaction so the file is a consistent
    snapshot; log it in the audit trail if one exists for downloads.
  - Works on both providers (SQLite source for local apps' "backup" and PostgreSQL for the server).
- UI: universe settings page, "Download this universe" (and in the local apps, "Save a copy"). Delivery through
  `IFileSaver` like Phase 9 (web: `export.js` download; local: Downloads folder). A large file means a streamed
  download, so check the 2 MB SignalR limit does not matter (the file is not sent over the circuit; use the existing
  stream-to-browser function, or a short-lived authenticated GET endpoint if size makes that fail; decide below).
- Opening the file: the local apps already open a SQLite file (F-111.7); verify a downloaded file opens there and the
  structure/history match (round-trip test: export, open, compare `UniverseModel` output and counts).
- Tests (both providers): file contains exactly the universe's rows; other universes' and access rows absent; refused
  without Manager; refused without the Download capability; imported-history universe round-trips; migrations table matches so the local
  app accepts it.
- Re-upload (W-13.3) stays out of scope (merge rules W-13.4 undecided).

### 10.5 Keyboard shortcuts and help overlay (F-102)
- Review the full list: Ctrl+K, Ctrl+Shift+K, Ctrl+S; add the rest the spec implies (new-node, find, tree navigation)
  only where a button exists already. Keep shortcuts in one registry class in C# (name, keys, where active), so the
  overlay and the registrations can't drift apart.
- Overlay: a `?` (and Ctrl+/) shortcut and a Tools menu item open a dialog listing the registry grouped by page;
  must not fire while typing in an input (`Exclude`). Document-editor shortcuts only while on that page.
- bUnit tests: the overlay lists every registered shortcut; the registry has no duplicate keys per page. Manual check
  that none collide with browser, WebView2, WebKitGTK or Android keyboards (Android: mostly irrelevant).
- Decision already made: F1/F2 stay unmapped because the browser owns them (QuickActions note).

### 10.6 Responsive polish (W-12)
- Walk the three layouts (<600, 600-1023, >=1024) on every page added since Phase 4 (statistics, exports menu, structure
  editor, templates, removed types, relationship lists, admin pages). Known from earlier notes: the add row for a
  dated link is cramped on a narrow window; the year box accepts more than four digits (fix: `maxlength`/validation in
  `DateEntry`).
- Check at 375x812, 768x1024 and 1280x800 in the built-in browser, then once on a real Android phone and tablet.
  Tables (by-type statistics, daily counts) need a horizontal scroll container, not page overflow.
- Theme pass: every new component uses `--rl-*` variables (CLAUDE.md); check the chart axis colors in dark themes
  (Phase 9 left this).
- Touch alternatives for anything drag-only (already move buttons for the tree; check the structure editor).

### 10.7 Phase 9 carry-over: hand tests that were never done
Phase 9 says exports and clipboard are untried in the local apps. Before packaging, try on each target: manuscript
`.docx` save to Downloads (Windows, Android media store, Linux), clipboard copy in WebView2, WebKitGTK and Android
WebView. If the clipboard fails in an engine, record it in `WebFeatureList.md` and keep the "menu says so" fallback.

### 10.8 Docs and close-out
- `docs/SelfHosting.md` (install, config table, reverse proxy, backup/restore, update, rollback, troubleshooting, the
  setup token), update `README` if present, `CLAUDE.md` layout section (deploy folder, release workflow, health endpoint).
- Add "Phase 10 progress" to `WebFeatureList.md` with decisions; mark F-102 ✅, W-08 and W-13.1 ✅.
- Acceptance test (write the script first, then run it): fresh Debian LXC, run install script, open the URL, create the
  admin with the token, import a `.trw3`, share a universe, download it, open the file in the Windows app, then run
  the update script to a second version and confirm data survives and `/healthz/ready` is green; also force a bad
  update and confirm rollback.

## Open decisions (need the developer; I'd suggest the first option)
1. ~~Self-contained vs framework-dependent linux-x64~~ **Decided 2026-12-15: self-contained** (bigger, ~70-90 MB, but
   no .NET runtime or Microsoft package feed to install on Debian). Consequences: `dotnet publish -r linux-x64
   --self-contained` in 10.2 (don't trim; EF Core and Razor rely on reflection); the install script (10.3) installs
   only PostgreSQL, no .NET; the unit's `ExecStart` runs the app's own executable; security updates of .NET arrive
   only with a new release, so say so in the docs and keep releases easy to apply.
2. ~~Windows packaging~~ **Decided 2026-12-15: unpackaged zip** (matches `WindowsPackageType=None`; no certificate).
   Consequences: Windows may show a SmartScreen warning for an unsigned download (say so in the release notes); no
   automatic updates, the user replaces the folder (their data lives outside it); MSIX can be revisited if a
   certificate is ever bought.
3. **Decided 2026-12-15 (suggestions accepted for 3, 4, 5 and 7).** **Linux desktop packaging:** tar.gz now; `.deb`/Flatpak later (Flatpak and WebKitGTK 6 runtime need testing).
4. **Decided: `IFileSaver` first, measure with a large imported universe.** **Download delivery for big universes:** stream through the existing `IFileSaver` vs an authenticated GET endpoint.
   Suggest the saver first and measure with a large imported universe.
5. **Decided: rebuild on first open.** **Search index in the downloaded file:** copy the FTS tables vs rebuild on first open. Suggest rebuild (smaller file,
   independent of provider differences; check A.8 for a rebuild routine).
6. **License and repository visibility** for community-scripts (the spec says later); needed only before a public
   release, not for 10.1-10.8.
7. **Decided:** **Version scheme:** `0.x` tags by phase until a 1.0 decision; MAUI `ApplicationVersion` code must increase each
   Android build.

## Risks
- Install script cannot be unit tested; the Debian-container smoke test is the cheapest safety net.
- `reunion_owner` needs `CREATEROLE`; some managed or hardened PostgreSQL setups forbid it. The script targets local
  PostgreSQL in the container only.
- Migrations are forward-only: an update that migrates then fails leaves the old binary running against a newer schema;
  hence backup before update and an explicit "restore" path.
- MAUI Android release signing: a keystore must be generated and kept (never committed); lose it and users can't update.
- WebKitGTK/WebView2 clipboard and download behavior is unverified (10.7).

## Suggested order for the first working session
10.1 (health, config) -> 10.3 service unit and install script drafted against a local publish -> 10.2 release workflow
-> 10.4 export service with tests -> 10.5 -> 10.6 -> 10.7 on devices -> 10.8 acceptance run. Items 10.4, 10.5 and
10.6 don't depend on the deployment items, so they can go to separate sessions or branches
(`phase10/deploy`, `phase10/download`, `phase10/shortcuts-responsive`).
