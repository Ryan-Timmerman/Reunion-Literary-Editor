# Reunion Literary Editor

A literary writing tool for the disorganized at heart.

Reunion is for writers who keep a universe in their head: series, books, characters, places, factions, timelines,
planning notes and the story text itself. It keeps all of it in one place, linked together, with the full history of every
change. It is a Blazor rewrite of TRWEdit3, a WPF novel-planning app.

It runs two ways from one shared UI:
- **A self-hosted web server** for you and the people you share with, on PostgreSQL. No data leaves your network: no CDNs,
  telemetry or outbound calls by default.
- **Local apps** on Windows, Android and Linux, using a SQLite file on the device.

## What it does

**Organize a universe**
- Universes are built from **templates** (built-in ones include TRWEdit3 Classic and History and Politics). An administrator can
  change the structure: views, node types, what may go under what, reference types, tag colors. Nothing is hard-coded.
- A tree of nodes (series, books, chapters, scenes, people, places...) with drag-and-drop or button moves, soft delete and
  undelete, and fractional ordering so reordering rarely conflicts.
- **Relationships** between any nodes, one-way or both ways, optionally for a period. Dates are ISO 8601 and may be partial
  ("1955", "1955-06"). Nodes can carry start and end dates, and a view can order by them (timelines, family trees).
- Scratchpad topics, composite colored tags, and colored themes.

**Write**
- A rich-text editor for each document, with word count, pages and reading time as you type; explicit save with an
  unsaved-changes check, drafts, and restore.
- Planning documents on any node, plus the story text of scenes.
- **Cross-references** between documents and nodes, with backlinks and suggestions from the text.
- Quick Open and Quick Add by keyboard (Ctrl+K, Ctrl+Shift+K).

**Find and recover**
- Full-text search across documents and nodes.
- **Every change is kept.** Revision history with diffs, restore, a delete log, autosaves, and a historical library.
- **View the whole universe as it was at any date and time.**

**Count and export**
- Statistics for the universe or one element: story words against planning words, pages, reading time, by type.
- Daily word counts, charted and exported as CSV.
- **Manuscript export** to `.docx` (standard manuscript format: Courier 12 pt, double-spaced, chapters, scene breaks, curly
  quotes) or copied for a word processor; text and formatted copies of any document.

**Import**
- `reunion import` and the web page read **TRWEdit3 `.trw3` files**, including encrypted ones, with their original history and
  timestamps.

**Share (server)**
- Accounts with passkeys, sign-in by invite, optional external sign-in, groups, and per-universe access levels enforced in
  the database with row-level security.
- Presence and concurrent-edit protection, and a first-run setup token for the first administrator.

## Status

Phases 0-9 are built (data layer, import, shared UI, documents, sharing, search, history, structure editor, exports and
statistics). **Phase 10 (packaging and deployment) is nearly done**: server install, update and backup scripts, universe
download (a file the local apps open), a shortcut help (Ctrl+/) and release builds. No release has been published yet.
Features are tracked in
[docs/WebFeatureList.md](docs/WebFeatureList.md); the Phase 10 plan is [docs/Phase10Plan.md](docs/Phase10Plan.md).

Not yet built: re-uploading an offline universe, comments, extra view kinds, encrypted universes.

## Technology

.NET 11, Blazor (one Razor class library, hosted by Blazor Server and MAUI Blazor Hybrid, with a GTK4 host on Linux),
EF Core with PostgreSQL and SQLite, Radzen components. Almost no JavaScript: the code is meant to be read and debugged in C#.

## Build and test

```
dotnet test --solution ReunionLiterary.slnx
```
`scripts/Test-All.ps1` builds and tests on Windows and in WSL. PostgreSQL tests need Docker. The MAUI project needs the
`maui-android` and `maui-windows` workloads. See [docs/DevEnvironmentSetup.md](docs/DevEnvironmentSetup.md).

## Run a server

See [docs/SelfHosting.md](docs/SelfHosting.md) (Debian container, systemd, reverse proxy, backup and update).

## License

[GNU Affero General Public License v3.0](LICENSE) (AGPL-3.0). Anyone may use, change and share this software. If you run a
modified version for other people over a network, you must offer them your modified source code (AGPL section 13).
Copyright (C) 2026 Ryan Timmerman.
