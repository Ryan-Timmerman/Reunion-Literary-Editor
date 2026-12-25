# TRWEdit Web — Candidate Feature List

Source: analysis of the **TRWEdit3** WPF project (UI only). The SmithHtmlEditor is treated as one black-box feature (F-41).
The new data model is specified in this document ([Appendix A](#appendix-a--target-schema-specification)); importing TRWEdit3 files is specified in [Appendix B](#appendix-b--importing-trwedit3-trw3-files).

Target assumptions used for flags: **a brand-new .NET solution** (.NET 11, Blazor, EF Core; see [Tech Stack](#tech-stack-decided)), **a self-hosted, multi-user, collaborative server installed in a homelab LXC container (Linux, Proxmox), plus local single-user apps**.

Decisions so far:
- Data protection is enforced at the **account level**; no per-universe passwords.
- Multiple documents and tools are handled by **browser tabs and OS window management**: every document and tool gets its own URL.
- Documents use **browser-supported rich-text editing** (no WPF editor port).
- WPF-era debugging tools are excluded from the list.
- **Importing existing `.trw3` files is required** (for testing at minimum), see W-07.
- **The entire UI is rebuilt from scratch** in **Blazor** (see [Tech Stack](#tech-stack-decided)); UI layout is decided (see the [UI layout decisions](#phase-details) before Phase 4). Portability flags describe the *behavior* to rebuild, not code to port.
- **Two deployment modes:** a hosted multi-user server and local single-user apps, from one data model (R-14).
- **Schema direction decided:** single `Nodes` table with global IDs, links to node identities, and time-resolved snapshots (see the target temporal model under [Schema Analysis](#schema-analysis--recommendations-r-xx) and the full spec in [Appendix A](#appendix-a--target-schema-specification)).
- **Accounts, groups, and sharing decided (R-03, W-01–W-03):** one install serves one household (single shared database, no tenants). Universes have one owner and are shared with users, groups, or everyone on the server; sign-in is ASP.NET Core Identity (invite-only) with optional OIDC; PostgreSQL row-level security backs up the app's checks. See [W-01–W-03](#w-01w-03-accounts-groups-and-sharing-decided).
- **Self-hosted and private by default:** the server makes no outbound connections unless an admin turns on an external sign-in provider. A long-term goal is a Proxmox community-scripts install.
- **Concurrent editing decided (W-04, Q-08):** one editor at a time per document: optimistic saves, private per-user autosave drafts, presence, and an optional soft lock. **No real-time co-editing.**
- **Encrypted universes are a nice-to-have (F-112, ⏳):** not an early feature, but every phase must follow the [encryption-readiness rules](#a13-encryption-readiness-for-f-112) so it can be added later without a rewrite.

> **Schema note:** the new schema models everything as a tree of **nodes** with user-configurable node types that can reference other nodes. The fixed TRWEdit3 types below (Series/Book/Chapter/Scene, the six concept types, Topics) and many behaviors (allowed children, documents per node, tags, cross-references, concept↔book links) become **node-type configuration** rather than hard-coded features. Items marked *(node-type config)* are expected to be expressed that way.

> **For the implementing session:** this file plus the old TRWEdit repository are the only inputs; the ReunionEditor/Uno solution will no longer exist.
> - **What to build:** the F-xx features with status ✅/🔁/❓ (❌ = don't build), plus the W-xx items marked ✅.
> - **Data model:** [Appendix A](#appendix-a--target-schema-specification) is authoritative. The "Schema Analysis" section explains *why* each choice was made; where its summary tables differ from Appendix A, Appendix A wins.
> - **Importer:** [Appendix B](#appendix-b--importing-trwedit3-trw3-files), with the TRWEdit repo's `TRWEdit.Database` project as reference code.
> - **Tech stack:** [Tech Stack](#tech-stack-decided) is authoritative, including the Phase 0 spike to run first.
> - **Order of work:** follow [Implementation Phases](#implementation-phases).
> - **Still undecided (don't guess; plan first):** offline merge rules (W-13.4), and the open items listed at the end of [Tech Stack](#tech-stack-decided).

Items marked *(test)* are behaviors confirmed by the unit tests in `TRWEdit3.Tests` / `TRWEdit.Database.Tests`.

## How to curate

Refer to items by ID. Examples:
- `keep F-13`, `drop F-106`, `rework F-60: results open the document`
- `drop F-17.3` (sub-item), `merge F-54 into F-50`, `split F-47`
- `add: <description>` → I'll assign the next free ID in the right section
- `defer F-53` → moves to "Later" status
- Schema recommendations work the same way: `keep R-05`, `drop R-15`, `rework R-07: no ManuscriptRole`

Status values: ❓ Undecided · ✅ Keep · 🔁 Rework · ⏳ Later · ❌ Drop
Dropped sub-items are struck through (~~like this~~) rather than deleted so the history stays readable.

## Legend

| Flag | Meaning |
|---|---|
| 🟢 | **Direct** — standard web UI; ports cleanly |
| 🟡 | **Rework** — feasible, but relies on a desktop idiom (windows, hotkeys, clipboard, file dialogs, local files) whose mechanism/UX must change |
| 🔴 | **Hard** — no direct web equivalent: needs a replacement component, new infrastructure, or a Windows-only dependency removed |
| 👥 | **Multi-user impact** — semantics change with several users (conflicts, ownership, permissions, attribution) |
| **Schema** ✔ | The original node schema already stored what this feature needs (assessed before the R-xx decisions; with R-01–R-17 decided, Appendix A covers every feature, including access control) |
| **Schema** ◐ | Partly stored; see the linked R-xx recommendation |
| **Schema** ✘ | Not stored yet; see the linked R-xx recommendation |
| **Schema** UI | Pure UI/server logic; no persistent data needed |

---

## Summary

| ID | Feature | Area | Port | 👥 | Schema | Status |
|---|---|---|---|---|---|---|
| F-01 | Create universe | Universe | 🟡 | 👥 | ✘ R-03 | 🔁 |
| F-02 | Open / switch universe | Universe | 🟡 | 👥 | ✘ R-03 | 🔁 |
| F-03 | Reopen last universe on startup | Universe | 🟢 | | ✘ R-10 | ✅ |
| F-04 | ~~Password-encrypted universes~~ | Universe | — | | — | ❌ |
| F-05 | Protect production universes from test builds | Universe | 🟢 | | ✘ R-10 | 🔁 |
| F-06 | Start screen (no universe open) | Universe | 🟢 | | UI | 🔁 |
| F-110 | Universe templates & views | Universe | 🟢 | | ✘ A.12 | ✅ |
| F-111 | Universe structure administration (admin) | Universe | 🟢 | 👥 | ✘ A.12 | ✅ |
| F-112 | Encrypted universes (opt-in, nice-to-have) | Universe | 🔴 | 👥 | ✘ A.13 | ⏳ |
| F-10 | Text Library plot tree | Text Library | 🟢 | | ✔ | ✅ |
| F-11 | Create / delete plot elements | Text Library | 🟢 | 👥 | ◐ R-01 R-07 | ✅ |
| F-12 | Edit name / description / tag | Text Library | 🟢 | 👥 | ✔ R-04 | ✅ |
| F-13 | Drag-drop reorder & re-parent | Text Library | 🟡 | 👥 | ✔ R-02 | ✅ |
| F-14 | Scene story text (one per scene) | Text Library | 🟢 | | ✔ R-08 | ✅ |
| F-16 | Plot element context actions | Text Library | 🟡 | | UI | 🔁 |
| F-17 | Export book manuscript | Text Library | 🟡 | | ◐ R-07 R-10 | 🔁 |
| F-18 | Per-element statistics | Text Library | 🟡 | | ✔ R-11 | 🔁 |
| F-20 | Six reference concept categories | Reference Topics | 🟢 | | ✔ R-07 | ✅ |
| F-21 | Concept list & editing | Reference Topics | 🟢 | 👥 | ✔ | ✅ |
| F-22 | Concept context actions | Reference Topics | 🟡 | | UI | 🔁 |
| F-23 | Filter concepts by book | Reference Topics | 🟢 | | ◐ R-05 | ✅ |
| F-24 | Concept ↔ Book linking | Reference Topics | 🟢 | | ◐ R-05 | ✅ |
| F-25 | Quick Add Concept (F1) | Reference Topics | 🟡 | 👥 | ✔ | 🔁 |
| F-30 | Scratchpad topics | Scratchpad | 🟢 | 👥 | ✔ | ✅ |
| F-40 | Planning documents on any element | Documents | 🟢 | 👥 | ✔ R-07 | ✅ |
| F-41 | Rich-text document editor (browser-native) | Documents | 🟡 | 👥 | ✔ | 🔁 |
| F-42 | Each document in its own browser tab | Documents | 🟢 | | UI | 🔁 |
| F-43 | Manual save & unsaved-changes prompt | Documents | 🟡 | 👥 | ✔ R-09 | 🔁 |
| F-44 | Autosave & restore on open | Documents | 🟡 | 👥 | ✘ R-10 | 🔁 |
| F-45 | Live word count / pages / read time | Documents | 🟢 | | UI | ✅ |
| F-46 | Document export | Documents | 🟡 | | UI | 🔁 |
| F-47 | Document version history & diff | Documents | 🟢 | 👥 | ◐ R-04 R-10 | ✅ |
| F-48 | Quick Open Document (F2) | Documents | 🟡 | | ✔ | 🔁 |
| F-50 | Document's outgoing references | Cross-references | 🟢 | | ◐ R-01 R-05 | ✅ |
| F-51 | Add reference via type-ahead search | Cross-references | 🟢 | | ◐ R-05 | ✅ |
| F-52 | Backlinks ("what references this") | Cross-references | 🟢 | | ◐ R-05 | ✅ |
| F-53 | Auto-suggest references from text | Cross-references | 🟢 | | ✔ | ✅ |
| F-54 | Find documents referencing an object | Cross-references | 🟢 | | ◐ R-05 | ✅ |
| F-60 | Global search | Search | 🟡 | 👥 | ✘ R-12 | ✅ |
| F-70 | Composite visual tags | Tags & appearance | 🟢 | | ✔ | ✅ |
| F-71 | Tag-colored rows | Tags & appearance | 🟢 | | UI | ✅ |
| F-72 | Color theme manager | Tags & appearance | 🟢 | 👥 | ✘ R-10 | 🔁 |
| F-80 | Universe statistics | Statistics | 🟢 | | ✔ R-11 R-13 | ✅ |
| F-81 | Export daily counts (universe) | Statistics | 🟡 | | ✔ R-11 R-13 | 🔁 |
| F-90 | AutoSave manager | Recovery & audit | 🟢 | 👥 | ✘ R-10 | ✅ |
| F-91 | Delete log viewer | Recovery & audit | 🟢 | 👥 | ✔ R-04 | ✅ |
| F-92 | Historical document library | Recovery & audit | 🟢 | 👥 | ✔ | ✅ |
| F-100 | Two-click confirm delete | UI conventions | 🟢 | | UI | ✅ |
| F-101 | Explicit "Apply" for metadata edits | UI conventions | 🟢 | 👥 | UI R-04 | ✅ |
| F-102 | Global keyboard shortcuts | UI conventions | 🟡 | | UI | 🔁 |
| F-103 | Tools as separate tabs/pages | UI conventions | 🟢 | | UI | 🔁 |
| F-104 | Type-ahead pickers ("first N of M") | UI conventions | 🟢 | | UI | ✅ |
| F-107 | Soft delete everywhere | UI conventions | 🟢 | 👥 | ✔ | ✅ |
| F-108 | Point-in-time ("as of") reads & time-travel utility | UI conventions | 🟢 | | ✔ R-11 | ✅ |

Implied web/multi-user capabilities that TRWEdit3 never needed are listed separately in [W-xx](#implied-web--multi-user-capabilities-not-in-trwedit3).

---

## Universe (file-level)

### F-01 Create universe — 🟡 👥
- F-01.1 File › New… opens a save dialog for a `*.trwedit` file, then asks for an optional password.
- F-01.2 *(test)* A new universe starts empty: no plot elements, concepts, topics, delete-log entries, or edit history.
- **Web:** becomes "New universe"; no file dialog. The creator picks a **template** or copies the structure of an existing universe (F-110), becomes the owner, and picks the initial sharing: private (default), groups, or everyone (see W-03).

### F-02 Open / switch universe — 🟡 👥
- F-02.1 File › Open… picks a `*.trwedit` file; the window title shows the file path.
- F-02.2 Opening reloads every navigator (Text Library, Reference Topics, Scratchpad) and applies the universe's colors. In the new design these navigators are the universe's **views** (F-110).
- **Web:** becomes a universe list/picker showing the universes the user can access (W-03).

### F-03 Reopen last universe on startup — 🟢
- F-03.1 The last path is stored in local user settings and reopened automatically.
- **Web:** store "last universe" as a server-side per-user preference. **Decided (UI layout session):** the app starts on the dashboard, whose **Continue** button returns to the last universe, view and selection.

### F-04 ~~Password-encrypted universes~~ — ❌ Dropped
- ~~F-04.1 Password prompt on every open/create; SQLCipher encryption.~~
- **Decision:** data protection is enforced at the account level (W-01–W-03). Encrypted `.trw3` files still matter for **import** (see W-07). Encryption at rest returns later as F-112, with keys tied to accounts rather than a password per universe.

### F-05 Protect production universes from test builds — 🟢 · 🔁
- F-05.1 Today: if the DB carries a `beCareful` flag, the menu bar turns salmon as a warning. **Original intent:** avoid accidentally editing a production universe while testing a beta build of the app.
- F-05.2 *(test)* The flag is off for new universes.
- **Rework (decided):** protection depends on *which build is running*, not just a flag.
  - F-05.3 **Release channel:** every build knows its channel, **Stable**, **Beta**, or **Dev**, from its version (a SemVer pre-release suffix such as `1.4.0-beta.2` means Beta; local developer builds are Dev).
  - F-05.4 **Protected universes:** the universe setting `IsProtected` (replaces `BeCarefulWithData`; off for new universes) marks a production universe. Owners and Managers can set it.
  - F-05.5 **Non-stable build + protected universe:** the universe opens **read-only** under a prominent banner ("Beta build: this is a protected production universe"). Editing requires an explicit **"Unlock for this session"**. Stable builds behave normally. A read-only universe (this, or a Viewer) still lists planning documents and opens them; it offers no create, rename or delete for them. A document's references panel there only lists, and an item's side panel shows its name, description, tag and dates without a way to change or delete it.
  - F-05.6 **Instance label:** the server can show a label and color on every page (configuration: `InstanceLabel`, `InstanceColor`, e.g. "BETA SERVER"), so a test server is obvious at a glance.
  - F-05.7 Works the same in the local apps: a beta local app opening a downloaded copy of a protected universe gets the read-only default.
  - F-05.8 The importer maps TRWEdit3's `beCareful` row to `IsProtected = true` (B.3).

### F-06 Start screen — 🟢
- F-06.1 Logo plus "↑ Get Started" hint when no universe is loaded.
- **Web:** landing/dashboard page listing universes.

### F-110 Universe templates & views — ✅ (new)
- F-110.1 **A universe's structure** is its views, node types, child rules, reference types, and reference rules, plus its default tag palette and default settings; never content. One C# model, `UniverseStructure`, represents it everywhere (A.12).
- F-110.2 **Creating a universe starts by choosing a template** from a global (server-wide) list. Built-in templates ship with the app:
  - **TRWEdit3 Classic**: the TRWEdit3 layout (A.9); also used by the `.trw3` importer (W-07).
  - **Blank**: the universe root plus planning documents, for building a structure from scratch.
  - **History and Politics**: people, factions and places, with a dated timeline of campaigns and events (A.9).
- F-110.3 **Advanced settings:** before creating, the creator can modify the chosen structure (views, types, rules, colors). The changes apply only to the new universe and are **never saved back to the template**.
- F-110.4 **Copy structure from an existing universe** is the other starting point, for any universe the user can at least view. Only the structure is copied, never content. A saved design or a design file is a further starting point (W-14.12).
- F-110.5 **No live link:** a universe receives a copy, so later template edits don't change existing universes. `Universes.CreatedFromTemplateId` / `CreatedFromUniverseId` record the origin for information only.
- F-110.6 **Views** replace TRWEdit3's fixed tabs. Each view is one tab of the universe UI with its own URL (F-103), and has a **kind** that selects its UI:
  - **Tree**: a hierarchy with drag-drop reorder and re-parent, create-child actions, and a side panel for the selected node (F-10, F-13).
  - **TabbedLists**: one sub-tab per node type, each a Tag / Name / Description grid with a side panel (F-20, F-21).
  - **List**: one Tag / Name / Description grid of every type in the view (a type column appears only when the view has several types) (F-30).
  - More kinds (e.g. board, timeline) can be added later (⏳).
  - A view can optionally **filter by a reference type**, the general form of F-23 (in TRWEdit3 Classic: Reference Topics filtered by `appearsIn` → Book).
- F-110.7 **Where nodes appear:** a node type's `ViewId` names the view where its nodes appear at the top level; a child rule's `ChildDisplay` says how a child appears under its parent: `Nested` (tree child), `DocumentsPanel` (in the parent's documents panel), `EditButton` (a single document opened from the parent, like Story Text), or `Hidden`.
- F-110.8 **TRWEdit3 Classic views:** Text Library (Tree: Series › Book › Chapter › Scene), Reference Topics (TabbedLists: People, Places, Items, Events, Factions, Concepts), Scratchpad (**List**: Topics; flat, as in TRWEdit3).
- F-110.9 Local apps ship the built-in templates; templates created on a server aren't included in universe downloads.

### F-111 Universe structure administration — ✅ (new) 👥
- F-111.1 **After creation, only server admins can view or edit a universe's structure.** Normal users, owners included, see only its effects (views, tree levels, create buttons, tabs).
  - **Decided (Phase 8 planning, 2026-12-15):** an admin can read and edit the structure, tag palette and settings of **every** universe without a self-grant (W-03.6), because "save any universe as a template" (F-111.3) needs it. This never includes content: node names, descriptions and documents still need the audited self-grant. The cost, accepted: type and view names can hint at what a universe is about. Needs RLS read policies for admins on the structure tables, `TagPalette` and `UniverseSettings`, added in a migration with tests under `server.AsAppRole`.
- F-111.2 Structure edits follow Q-02: configuration isn't versioned, types, views and rules are **archived, never deleted**, and child-count limits apply to new writes only. Archiving, version checks and rule removal are decided in A.12 ("Decided in Phase 8 planning").
- F-111.3 Admins can **create a template from any universe's structure**, and create, edit, duplicate, and archive templates.
- F-111.4 **Built-in templates are read-only** (admins can duplicate them), so app updates can refresh them safely.
- F-111.5 Structures are validated on save (A.12); invalid structures can't be saved as templates or applied to universes.
- F-111.6 In the local single-user apps, the local user acts as admin.
- F-111.7 **A local app can open a different SQLite file.** The file is chosen at start-up: `--db <path>`, then the `REUNION_DB` environment variable, then the path remembered in `database-path.txt` beside the default database, then the default. The dashboard's "Change…" (next to the file's path) opens a panel to open an existing Reunion database (checked before it is remembered), create a new one, or go back to the default; the Windows app adds a Browse button (file dialog), Linux takes a typed path. The app then restarts, because every service is built on one connection string. Not offered on Android (an app can't open files outside its own folder). The web host doesn't offer it. Tests: `LocalDatabaseTests`.

### F-112 Encrypted universes — ⏳ Later (nice-to-have) 👥
**Not an early feature.** The app must still be built so that it can be added without a rewrite: see the [readiness rules in A.13](#a13-encryption-readiness-for-f-112), which apply from Phase 2 on.
- F-112.1 **Opt-in per universe:** an owner can encrypt a universe's content so that only people with at least Viewer access can decrypt it. Server admins, database backups, and anyone with `psql` access see ciphertext.
- F-112.2 **Threat model:** with Blazor Interactive Server, the server renders pages and so sees plaintext while a user is working. Encryption protects data **at rest**: stolen backups, disk images or Proxmox snapshots, an admin browsing the database, and the audited self-grant (W-03.6), which can't reveal content without a key. It does **not** protect against an operator who changes the server code. The local MAUI app runs C# on the user's device, so it could provide true end-to-end encryption with the same format.
- F-112.3 **Envelope encryption in the app** (not pgcrypto, not PostgreSQL transparent data encryption). Each universe has a random AES-256-GCM key. A copy of that key is stored for each user with access, wrapped with that user's public key (ECDH P-256 + HKDF). Each user's private key is stored encrypted under a secret only they know, unlocked at sign-in, and held only in memory for their session. All built into .NET except Argon2id (a small NuGet package).
- F-112.4 **The user's secret:** password users derive it from their password (Argon2id). Passkey and OIDC users have no password, so they set a separate **vault passphrase**, entered once per session. A **recovery key** is shown when encryption is turned on; if every key holder loses their secret, the content is unrecoverable, and admins can't recover it.
- F-112.5 **A security-or-convenience choice:** features that encryption would break are **turned off** in encrypted universes, with no workarounds or half-working versions, and stay fully available in unencrypted ones. Encryption is never the default. The owner chooses it knowingly:

  | Feature | Unencrypted universe | Encrypted universe |
  |---|---|---|
  | Share with a **specific user** (W-03.3) | ✅ | ✅ Granted by someone who already has access; that grant wraps the universe key for the new user, who doesn't need to be online |
  | Share with a **group** (automatic access for future members) | ✅ | ❌ The server holds no key, so it can't give a new member access |
  | Share with **everyone** on the server | ✅ | ❌ Same reason |
  | Admin **audited self-grant** to read content (W-03.6) | ✅ | ❌ No key, so content stays unreadable to admins. That's the point. |
  | Admin **ownership transfer** (W-03.6) | ✅ To anyone | ⚠️ Only to a user who already has access |
  | **Full-text search** of documents and history (F-60) | ✅ | ❌ Excluded from search; the search page says so. Name filtering in type-ahead pickers (F-104) still works, because those names are already decrypted for the open universe. |
  | **Universe download**, offline round trip and backup file (W-08, W-13) | ✅ | ❌ Server backups still contain the universe, as ciphertext |
  | **Account recovery** after a lost password or passphrase | ✅ Admin reset link (W-02.5) | ⚠️ The reset restores sign-in but not the user's key. Access returns only when someone with access shares again, or the owner uses the recovery key. |
  | **Opening the universe** | ✅ Immediately | ⚠️ Needs an unlocked key each session (F-112.4) |
  | Editing, history and diff, time travel, references, statistics, exports, templates, copying the structure | ✅ | ✅ Inside the user's unlocked session |
- F-112.6 **What's encrypted:** names, descriptions, document HTML, version labels, and autosave drafts. **Not encrypted:** IDs, node types, parent links, sort keys, timestamps, attribution, and word counts. So the structure, sizes, and statistics stay visible, but no text does. Structure isn't content, so admins can still save an encrypted universe's structure as a template (F-111.3).
- F-112.7 **Choosing and switching:**
  - **Creating:** the visibility step (W-03.5) offers **Encrypted** next to Private. Choosing it shows the trade-off table above and allows sharing with specific users only.
  - **Turning encryption on later** is done by the Owner, who must be unlocked. A confirmation lists exactly what turns off. Existing group and Everyone grants must be removed first: the owner can convert their current members into individual user grants or drop them. Then every row, history included, is re-encrypted in one background operation.
  - **Turning it off** is done by the Owner: content is decrypted, and group sharing, search indexing, and downloads become available again.
  - **Revoking access** deletes the user's wrapped key and **rotates** the universe key (new `KeyVersion`). Old revisions stay under their old key version.
  - **Enforcement:** the turned-off features are hidden or disabled in the UI with the reason ("Not available in encrypted universes"), **and** the services reject them (A.13 rule 9), so neither a stale page nor an API call can bypass it.
- F-112.8 **Disk encryption is separate:** LUKS full-disk encryption on the server is the operator's choice, protects every universe against a stolen disk or backup, and needs nothing from the app.
- F-112.9 **Rejected:**
  - **pgcrypto:** the key travels inside SQL queries and can leak into logs and `pg_stat_statements`. It also has no SQLite equivalent.
  - **Transparent data encryption:** uses a server-held key, so it doesn't stop anyone who can query the database, and it needs a non-standard PostgreSQL build.

---

## Text Library (plot hierarchy)

### F-10 Text Library plot tree — 🟢 · *(node-type config)*
- F-10.1 Fixed hierarchy: **Universe › Series › Book › Chapter › Scene** (the Universe root is not editable).
- F-10.2 Each node shows its tag icon, name, and description in gray italics ("Name - description"), with the background tinted by its tag.
- F-10.3 Nodes with unsaved edits show in orange bold.
- F-10.4 Scenes show an inline "✏ Edit" button that opens their story text.
- F-10.5 Selecting a node opens a right-hand "Planning: <name>" panel with its planning documents (F-40) and Export Manuscript / Stats buttons.
- **Web:** a standard tree component. Load the whole tree eagerly or lazily (the desktop app loads eagerly).
- **New design:** a **Tree** view (F-110.6); the hierarchy comes from the universe's structure (TRWEdit3 Classic template).

### F-11 Create / delete plot elements — 🟢 👥
- F-11.1 "▼ Create <ChildType> below" adds a child of the next level. Creating a Scene auto-creates its story-text document.
- F-11.2 "⌦ Delete <Type>" (two-click confirm, F-100) cascades to all descendants, their documents, cross-references, and (for books) concept-book links.
- F-11.3 *(test)* New elements are named **"New Series" / "New Book" / "New Chapter" / "New Scene"** with an empty description and tag 0, appended at the end of their siblings. Scenes can't have children; the Universe root can't be edited, deleted, or exported. *(node-type config)* *(New design: the universe's name is the root node's name, so "can't be edited" means not from the tree; who may rename it is Q-14, and deleting a universe is Q-13.)*
- **👥:** a cascading delete while another user edits a child scene needs a policy (block, warn, or soft-delete with restore).

### F-12 Edit name / description / tag — 🟢 👥
- F-12.1 A bottom editor with tag popup, Name, and Description; an orange **Apply** button appears when dirty (F-101).
- **👥:** needs optimistic concurrency (row version) to catch two users renaming the same element.

### F-13 Drag-drop reorder & re-parent — 🟡 👥
- F-13.1 Drag onto a sibling of the same type to reorder (insert after); drag onto a different parent of the same type to move there.
- F-13.2 Drag onto an element of the parent type (e.g. Scene → Chapter) to move into it at position 0.
- F-13.3 Live drop indicator: green underline when valid, red background when invalid.
- F-13.4 Moves are transactional; sort keys are permuted, never created.
- F-13.5 *(test, regression)* After a move and a reload, the element must appear **only** in its new location (an earlier bug left it in both).
- **Web:** needs a JS drag-drop library (SortableJS, or a tree with DnD built in), plus keyboard/touch alternatives ("Move up/down/to…"). **👥:** concurrent reorders need server-side validation and a push refresh to other viewers.

### F-14 Scene story text — 🟢 · *(node-type config)*
- F-14.1 Every scene has exactly one "Story Text" document (purpose `StoryText`), separate from its planning documents.
- F-14.3 **Schema (decided, R-08):** Story Text is its own document-bearing node type attached to Scene by a child rule with min 1 / max 1 / auto-create; planning documents are a separate node type.
- F-14.2 Story text is what manuscript export (F-17) and the story word counts (F-80) use.

### F-16 Plot element context actions — 🟡
- F-16.1 Right-click › "Find documents that reference this" (→ F-54).
- F-16.2 Right-click › "View Concept List" (books only → F-24 in the concepts-for-book direction).
- **Web:** right-click menus are possible but non-standard; prefer a "⋯" action menu on each node.

### F-17 Export book manuscript — 🟡
- F-17.1 Books only: builds an HTML manuscript from all chapters and scenes.
- F-17.2 Title page: book title, **author name hard-coded as "Bryan Carpenter"**, and "about N words" (rounded to 100 below 10k words, otherwise to 500).
- F-17.3 Each chapter starts on a new page with "Chapter N"; scenes are separated by a centered "#".
- F-17.4 Manuscript formatting: Courier New, double-spaced, 0.5" first-line indent, straight quotes → curly quotes, double spaces and non-breaking spaces removed.
- F-17.5 Output goes to the **clipboard** as rich HTML with a plain-text fallback ("Paste directly into word processor").
- **Web:** generate a downloadable **.docx** (e.g. OpenXML SDK, which runs on Linux), plus HTML/PDF if wanted, instead of using the clipboard. The author name becomes a per-user or per-universe setting. For large books, run it as a background job.

### F-18 Per-element statistics — 🟡
- F-18.1 A "Stats" button shows a word-count/pages/read-time summary for the element.
- F-18.2 "Export Daily Counts" rebuilds historical snapshots per edit day and copies a CSV (one column per child element, story word count) to the **clipboard**.
- **Web:** offer it as a CSV download, or better, render a chart. Historical reconstruction is expensive, so cache it or run it as a background job.

---

## Reference Topics (worldbuilding concepts)

### F-20 Six reference concept categories — 🟢 · *(node-type config)*
- F-20.1 Left-side tabs: **People, Places, Items, Events, Factions, Concepts**, each with the same list editor.
- **New design:** a **TabbedLists** view (F-110.6) in the TRWEdit3 Classic template.

### F-21 Concept list & editing — 🟢 👥
- F-21.1 Grid with Tag, Name, Description columns; each row tinted by its tag.
- F-21.2 Selecting a row opens a "Planning Documents: <name>" panel (F-40).
- F-21.3 "✦ Create New <Type>" and "⌦ Delete <Type>". Delete cascades to documents, cross-references, and book links.
- F-21.4 Name/Description/Tag editor with Apply (same as F-12).
- F-21.5 *(test)* New concepts are named **"New Person" / "New Place" / "New Item" / "New Event" / "New Faction" / "New Concept"**, with an empty description and tag 0, appended to the end of the list.

### F-22 Concept context actions — 🟡
- F-22.1 Right-click › "Find all documents referencing this" (→ F-54).
- F-22.2 Right-click › "Books this concept references…" (→ F-24).

### F-23 Filter concepts by book — 🟢
- F-23.1 A "Filter" tab lists every book with a checkbox; **Apply** limits all six lists to concepts linked to a checked book.
- F-23.2 The Filter tab header turns goldenrod while a filter is active.
- **Web:** a multi-select filter chip/dropdown above the list; remember it per user.

### F-24 Concept ↔ Book linking — 🟢 · *(node-type config)*
- F-24.1 From a concept: an "Added" and a "Not Added" list of books; "+" adds a link, "⌦" removes it (with an "OK?" confirm).
- F-24.2 From a book: the same UI, tabbed by concept type, listing concepts.
- F-24.3 Feeds the book filter (F-23).

### F-25 Quick Add Concept (F1) — 🟡 👥
- F-25.1 **F1** from the main window or any document editor opens a small non-modal window.
- F-25.2 Fields: Concept Type, Name, Description, and a full tag editor; a live preview shows how the item will look.
- F-25.3 Rejects a duplicate name within the same type (case-insensitive), then refreshes all concept lists.
- **Web:** F1 opens browser help in most browsers, so pick another shortcut (e.g. Ctrl+Shift+K) and use a modal/side drawer. **👥:** do the duplicate check server-side (unique constraint) and push list refreshes to other users.

---

## Scratchpad

### F-30 Scratchpad topics — 🟢 👥 · *(node-type config)*
- F-30.1 A free-form "Topic" list (Tag / Name / Description grid with tag tinting), with create/delete and a Name/Description/Tag editor.
- F-30.2 Selecting a topic opens a "Topic Documents" panel (F-40, purpose `ScratchpadDoc`).
- F-30.3 Deleting a topic cascades to its documents and cross-references.
- F-30.4 *(test)* New topics are named **"New Document"** (probably meant to be "New Topic"; see Observed Bugs).
- **New design:** a **List** view (F-110.6) in the TRWEdit3 Classic template; it stays **flat** (no Topic → Topic rule).

---

## Documents & Editor

### F-40 Planning documents on any element — 🟢 👥 · *(node-type config)*
- F-40.1 Series, Books, Chapters, Scenes, Concepts, and Topics can each own any number of named documents.
- F-40.2 Per document: inline-editable name (saves on lost focus), "✏ Write" (opens the editor), and "⌦ Delete".
- F-40.3 "✦ Create New Planning Document" adds one named "New Document".
- ✅ **Fixed (was backlog, bug): no button opens an item's own document.** A type with its own page (`HasDocument`, such as a designed universe's Journal Entry) shows no open control in its view: the tree row's ✏ and the side panel cover only `EditButton` and `DocumentsPanel` children. Quick open (Ctrl+K) does open it. Done: the tree row's ✏ and the side panel's "Write" now open the item's own document for such items (`UniverseModel.WriteTarget`), tested in `DocumentComponentTests`. Found by reading the code and saved data, not reproduced in the app. Conflicts with nothing.

### F-41 Rich-text document editor (browser-native) — 🟡 👥 · 🔁
- F-41.1 Today: a WYSIWYG HTML editor (SmithHtmlEditor, WPF-only), used for both editing and read-only viewing (history, autosaves, library).
- **Decision:** use browser-supported rich-text editing (`contenteditable`-based) instead of porting the WPF editor.
- F-41.2 Formatting toolbar scope: *to be curated*. The stored HTML only needs paragraphs plus basic inline formatting for manuscript export (F-17) and word counts (F-45).
- F-41.3 **Imported HTML compatibility:** documents imported from `.trw3` (W-07) carry the old editor's markup quirks (`<P>` casing, `&nbsp;`, nested spans). The import or the editor needs a normalization/sanitization pass, and HTML must be sanitized server-side anyway (XSS) because content is shared between users.
  - The cleaner also removes CSS positioning (`position`, `top`, `right`, `bottom`, `left`, `z-index`, `transform`), so a document can't cover the app's controls. Text stored earlier is cleaned at its next save.
- F-41.4 Read-only rendering of documents (history, autosave compare, library) is plain HTML display.
- **👥:** decided by W-04: one editor at a time with optimistic saves, so the editor needs no real-time sync. F-43/F-44/F-47 follow the W-04 rules.

### F-42 Each document in its own browser tab — 🟢 · 🔁
- F-42.1 Today: each document opens in its own page-sized window, and several can be open side by side.
- F-42.2 Today: reopening an already-open document focuses its existing window.
- **Decision:** every document has a stable URL and "Write"/"Edit" open it in a new browser tab; side-by-side viewing uses OS window management.
- F-42.3 *(Optional)* Dedupe: focus an already-open tab for the same document (BroadcastChannel can detect it, but browsers can't reliably focus another tab, so a "this document is already open in another tab" notice is the realistic version).

### F-43 Manual save & unsaved-changes prompt — 🟡 👥
- F-43.1 "Save Document" button; saving clears the autosave.
- F-43.2 On close with changes: "Save before quitting?" **Yes** (save) / **No** (keep as autosave) / **Cancel**.
- F-43.3 "Changed" detection ignores *how much* whitespace there is (a run counts as one; the start and end don't count), which works around editor reformatting. **Decided (Phase 5 review):** it does **not** ignore letter case or whether there is whitespace at all, because "john" → "John", "alot" → "a lot" and "every one" → "everyone" are real edits that Save and the draft must keep. TRWEdit3's rule (ignore case too) would have thrown such an edit away.
- F-43.4 *(test)* Every save creates a **new immutable revision** (the old one is kept for history) and clears that document's autosave.
- **Web:** `beforeunload` only allows a generic browser prompt, not a 3-way dialog. Continuous autosave-to-draft usually replaces this pattern.
- **Rework (decided):** an explicit **Save** creates a revision (with the W-04.1 optimistic check). Continuous draft autosave (F-44) replaces the Yes/No/Cancel prompt, so closing never loses work; a generic `beforeunload` warning appears only if the latest changes haven't reached the draft yet.

### F-44 Autosave & restore on open — 🟡 👥
- F-44.1 Every 1 minute, unsaved content goes to a separate autosave slot (only if it changed); the toolbar shows "Autosaved at HH:MM".
- F-44.2 *(test)* Opening a document that has an autosave asks whether to load the autosave (Yes) or the saved version (No).
- **Web:** a debounced background save to the server works fine. **👥:** decided by W-04.2: autosaves are **private drafts per user**; a draft based on an outdated revision warns on open.
- **Rework (decided):** frequent debounced background saves to the user's draft (replacing the fixed 1-minute timer), "Saved draft at HH:MM" in the toolbar, and an offer to load the draft when opening the document.

### F-45 Live word count / pages / read time — 🟢
- F-45.1 Status bar refreshed every second: word count with delta since opening ("12,345 (+250)").
- F-45.2 Pages at 350 words/page, with delta.
- F-45.3 Time to read at 357 wpm ("< 1 Minute" … "> 1 day. You really should split up this document").
- **Web:** compute client-side. Note that the old editor's word counter is culture-aware (it has Chinese-specific counting); make sure server-side stats (F-80) use the same algorithm.

### F-46 Document export — 🟡
- F-46.1 Plain text to a `.txt` file (save dialog).
- F-46.2 Plain text to the clipboard.
- F-46.3 HTML to the clipboard (rich, with plain-text fallback).
- F-46.4 Manuscript-formatted HTML to the clipboard (same formatting as F-17.4).
- **Web:** file exports become downloads. Copying to the clipboard works through the async Clipboard API (`ClipboardItem` with `text/html`), but only on HTTPS and on a user gesture.

### F-47 Document version history & diff — 🟢 👥
- F-47.1 "View History" lists every saved version with Date, Time, Words, and Pages.
- F-47.2 Editable **Version** label per revision (e.g. "Draft 2", "Sent to editor"), highlighted when set.
- F-47.3 "Changes" bar per revision showing the unchanged / added / removed proportion versus the previous revision.
- F-47.4 Tabs: read-only **Contents** of the selected revision, and **Change from Previous** (diff-match-patch pretty HTML).
- F-47.5 *(Gap: there is no "restore this version" action.)*
- F-47.6 *(test)* Version labels are stored per revision and persist.
- **Web:** diff-match-patch exists for .NET and JS. Today it computes diffs for every revision up front; on the web, compute them lazily per selection. **👥:** show *who* made each revision.
- ✅ **Built in Phase 7 (F-47.5, W-10).** The version history page (F-47) has **Restore this version** (two-click confirm) next to the version label when an earlier revision is selected. **Restore makes a new revision**, never rewrites history: `DocumentService.RestoreRevisionAsync(revisionId, expectedCurrentRevisionId)` is an ordinary save of the chosen revision's text, so the revision it replaces and every other stay in the list, the restored text becomes the newest revision ("Current", By = the person who restored it), the Changes bar shows what it undid, and the search index is updated as for any save (restoring keeps the user's unsent draft: it stays with its old base revision, so it shows as out of date and saving it goes through the usual conflict screen, and the page says so when there is one). It is checked against the revision the page showed as current, so a save made since fails with the usual conflict message and nothing is replaced unseen; both revisions must belong to one document (`NotFound` otherwise). Restoring the current revision, or text equal to it ignoring the whitespace the editor reformats (`DocumentMetrics.SameContent`), is refused (`Invalid`), and the page doesn't offer it: it says "This version has the same text as the current one." No button in a read-only universe (`UniverseModel.CanWrite`). The rule for what the page offers is `HistoryRestore` (C#). **Tested:** `RestoreVersionTests` (both providers: new revision with the old text and nothing rewritten, stale expected revision is a conflict, current or equal text refused, another document's revision refused, the draft is kept, found by search afterwards), the denial check in `ProviderTests`, and history page tests in `DocumentComponentTests`; checked by hand in the web host. ⏳ Not built: restoring from the historical library (F-92), where deleted documents can be read but not brought back (undelete the item in the delete log first), and a "restored from" note on the new revision (use the version label for now).

### F-48 Quick Open Document (F2) — 🟡
- F-48.1 **F2** opens a type-ahead search over all document display names (top 10 matches plus total count), then "Open Document".
- F-48.2 Display text format: **"<ParentType> <ParentName> - <DocumentName>"** (e.g. "Series Stormlight - Outline"), so you can search by owner or document name.
- **Web:** a Ctrl+K style command palette is the natural equivalent; avoid bare function keys.

---

## Cross-references

> Schema: references fit `DocumentNodeReferences` (a document is a type-12 node), but they need a reference kind to stay separate from concept↔book links (R-05) and globally unique node IDs (R-01). The v4 adapter's cross-reference storage is unimplemented, and the last commit skipped migrating them.

### F-50 Document's outgoing references — 🟢 · *(node-type config)*
- F-50.1 Each editor has a **References** tab, "What this document references:", listing entries with a type badge (color-coded by category, darker when it points at a *document* rather than an object), tag, object name, document purpose, and document name.
- F-50.2 "X" removes a reference (two-click confirm).
- F-50.3 Reference targets can be any plot element, concept, or topic, or any of their documents (22 reference types).

### F-51 Add reference via type-ahead search — 🟢
- F-51.1 A search box with a popup of up to 25 matches across plot elements, concepts, topics, and all document names; the selected match previews next to the **Add** button.
- F-51.2 Already-added targets can't be added again.
- **Web:** today the whole database is queried on every keystroke; debounce and search server-side with an index.

### F-52 Backlinks ("What references this document") — 🟢
- F-52.1 A read-only list of the documents that reference the current document.

### F-53 Auto-suggest references from text — 🟢
- F-53.1 An **Auto** button tokenizes the document's plain text, strips punctuation and the most common English words, and matches the remaining words against every referenceable name.
- F-53.2 A dialog groups the suggestions into tabs (People, Places, Things, Concepts, Events, Factions, Books, Plot Elements, Documents, Other) with checkboxes; OK bulk-adds the checked ones.
- F-53.3 The common-word stop list is a bundled resource (the most frequent English words) *(test: it loads)*.
- **Web:** run it server-side; a modal or side panel replaces the window.

### F-54 Find documents referencing an object — 🟢
- F-54.1 Reached from the plot tree or concept list context menus; opens a list of referencing documents.
- F-54.2 *(Gap: you can't open a document from this list yet; there's a code comment saying so.)*

---

## Search

### F-60 Global search — 🟡 👥
- F-60.1 Menu **Search…** opens a non-modal window with search text plus scope checkboxes:
  - General: Planning Documents, Names and Descriptions
  - Plot Elements: Series, Books, Chapters, Scenes, Story Text
  - Concepts: People, Places, Items, Events, Factions, Concepts
  - Scratchpad: Topics
- F-60.2 Two result tabs: **Documents** (element type, element name, purpose, document name, excerpt) and **Names and Descriptions**.
- F-60.3 *(Gap: results are raw auto-generated grids and you can't click through to open them.)*
- F-60.4 *(test)* Name/description search matches **either** field; document results include an excerpt; deleted items never appear in search or pickers.
- F-60.5 **Decided (Q-07): searching across every version of every document.** The search UI defaults to **latest versions only**, with an option to include all historical revisions (and deleted items). Historical hits show the revision's date and open that revision read-only, e.g. in the history viewer (F-47) or the time-travel view (F-108).
- **Web:** the UI is easy. The backend is 🟡 because full-text search was dropped in v4; you'll need a search strategy (PostgreSQL `tsvector`, SQL Server FTS, or an external engine like Meilisearch in its own container). **👥:** results must be filtered to universes the user can read (W-03; enforced by RLS on the server, A.11). Encrypted universes (F-112) are left out of search, and the page says so.

---

## Tags & Appearance

### F-70 Composite visual tags — 🟢 · *(node-type config)*
- F-70.1 Every plot element, concept, and topic has a tag encoded as 4 digits: **fill color, stroke color, shape, background color** (10 options each).
- F-70.2 10 shapes: circle, square, diamond, and 7 triangle orientations.
- F-70.3 Popup tag editor with four visual selectors; the tag icon appears in the tree, grids, reference lists, link managers, and quick-add.
- **Web:** render tags as inline SVG; the picker becomes a popover.

### F-71 Tag-colored rows — 🟢
- F-71.1 Rows and tree labels get a translucent background from the tag's background color.

### F-72 Color theme manager — 🟢 👥
- F-72.1 Tools › Manage Colors: **33** named colors *(test)*: the 6 concept-type colors, 4 plot-level colors, accent/background colors per reference category, and the 10-color tag palette.
- F-72.2 Each color has a picker and a preview (as text on light, text on black, and as a background); "Default" resets one color, "Set all to Default" resets all, and **Apply Colors** updates the whole UI live.
- F-72.3 Colors are stored **in the universe file**.
- F-72.4 *(test)* An unparseable stored color must not break loading: it falls back to the default, and the UI still refreshes.
- F-72.5 *(test)* Setting a color key that doesn't exist is rejected.
- **Web:** CSS custom properties, and a native `<input type=color>` or JS picker replaces PixiEditor.ColorPicker (WPF-only). **👥:** decide whether the palette is **per universe** (shared meaning of tag colors) or **per user** (personal theme). Probably the tag palette per universe and the UI theme per user.
- **Rework (decided):** split three ways. The **tag palette** is per universe (`TagPalette`), editable by the universe's Owner and Managers. **Node-type and view colors** are part of the universe structure, so after creation only server admins change them (F-111). The **UI theme** is a per-user preference.

---

## Statistics

### F-80 Universe statistics — 🟢
- F-80.1 Menu **Stats** opens a collapsible tree summary:
  - word count, pages, and read time for each plot element down the hierarchy
  - planning document count and words
  - concept count, documents, and words per concept type
  - topic count, documents, and words
  - totals, plus the share of words that is story text vs story plans vs concept plans vs topics
- F-80.2 An "Assumptions" section: 100k-word book, 350 words/page, 357 wpm (plus a Brandon Sanderson comparison joke).
- **Web:** a dashboard page; charts are a natural upgrade.

### F-81 Export daily counts (universe) — 🟡
- F-81.1 Rebuilds a snapshot for every day with edits, then writes `daily.csv` with story/plan words and documents, per-type concept counts, topic counts, and totals.
- F-81.2 Currently writes **into the process working directory** with no prompt.
- **Web:** offer it as a CSV download or a progress chart. It's computationally heavy (one full snapshot per day), so precompute or run it as a background job.

---

## Recovery & Audit Tools

### F-90 AutoSave manager — 🟢 👥
- F-90.1 Tools › Manage AutoSaves lists every pending autosave in the universe.
- F-90.2 Side-by-side read-only views of the current document and the autosave.
- F-90.3 "Overwrite current doc with autosave" or "Delete auto save".
- **👥:** scope it to the user's own autosaves, or show other users' autosaves to admins only.
- ✅ **Built in Phase 7 (F-90).** **Tools › Drafts** opens `universe/{id}/drafts`, the manager for the signed-in user's pending drafts (the F-44 autosaves) in that universe. A list of cards (type badge, name, "Belongs to Scene “Opening”", **DELETED** marker, "Draft of N words, saved …", and "Out of date. Saved by X on …, after this draft began." when someone saved after the draft started, W-04.2), and for the chosen draft its path, the **saved text beside the draft** (read-only, F-90.2, with word counts and dates) and two actions: **Overwrite the saved text with this draft** and **Delete this draft**, each a two-click confirm (F-90.3). The chosen draft is in the address (`?node=`). Both actions act on the draft that was shown: they pass its `SavedAt` back (`DocumentService.OverwriteWithAutoSaveAsync(nodeId, expectedRevisionId, expectedDraftSavedAt)` and `DiscardAutoSaveAsync(nodeId, expectedSavedAt)`), because autosave rewrites the one draft in place and a draft has no history to get back from: a draft written since (typed in another tab) fails with a conflict instead of saving or deleting text nobody looked at. Overwrite reads the draft and deletes it in the same transaction as the save. The page reads the saved text and the draft into locals, shows the actions only once both have loaded and the draft is still the one the list described, and ignores a slow read of a draft that was chosen before another (so a draft's text is never shown under another's name); the buttons are keyed by document so a first click on one draft never arms the next.
  - **Scope (decided, F-90 👥):** only the user's **own** drafts, for everyone including administrators. Drafts are private (W-04.2) and hold unsent text, so nobody else's are listed or readable; `GetAutoSavesAsync` filters on the signed-in user whatever the role.
  - **Overwrite:** `DocumentService.OverwriteWithAutoSaveAsync(nodeId, expectedRevisionId)` is an ordinary save of the draft's text, checked against the revision the page showed as current, so a save made since fails with `Conflict` ("Someone else changed this…") instead of replacing text nobody saw, and the page reloads. It writes a new revision and clears the draft like any save (search index included); the replaced text stays in the history. An out-of-date draft can still be put in place on purpose (the page says it would replace the newer version). The revision must belong to the document, or it fails with `NotFound` and writes nothing.
  - **Deleted documents:** a draft of a deleted document is listed and marked, and can only be deleted (a save would be refused, A.4); a read-only universe offers no overwrite (`UniverseModel.CanWrite`).
  - **Lazy:** the list reads no text (`GetAutoSavesAsync`: dates, word counts, base and current revision); the saved text and the draft's text are read when one is chosen.
  - **Rules in C#:** `DraftManagerModel` (rows, owner text, what each can do and why not). **Tested:** `DraftManagerTests` (both providers: listing with owner and current revision, out of date, deleted document, other universe, overwrite writes a revision and clears the draft, stale expected revision is a conflict and keeps the draft, wrong-document revision, deleted document), `DraftManagerSharingTests` (PostgreSQL: another user's drafts are never listed), `DraftsPageTests`; the denial checks in `ProviderTests`; checked by hand in the web host (type in a document, open the manager, overwrite). ⏳ Not built: a "Changes" diff between the saved text and the draft (the conflict screen has one, W-04.5), keeping the draft after an overwrite, and showing other users' drafts to administrators (declined above).

### F-91 Delete log viewer — 🟢 👥
- F-91.1 Tools › Show Delete Log: a grid of deletion time and item details (type badge).
- F-91.2 *(Gap: there's no undelete.)*
- **👥:** add "deleted by"; restore would be a natural web feature (W-10).
- **New design:** a delete writes a tombstone for every descendant at one timestamp (A.4), so deleting a book with 300 scenes leaves about 600 tombstones (scenes and their story texts). The log shows **one entry per delete action** (same `ValidFrom` and `EditedBy`, under one top node), with its descendants inside it; undelete (W-10) works on that entry. Phase 2's `GetDeleteLogAsync` still returns one entry per tombstone.
- ✅ **Built in Phase 7 (F-91, W-10 undelete).** **Tools › Delete log** (a Tools menu now sits next to Search in the top bar; the other Phase 7 tools join it) opens `universe/{id}/delete-log`. `SnapshotService.GetDeleteActionsAsync` turns the tombstones into one `DeleteAction` per delete action: tombstones with the same `ValidFrom` form a group, the one whose parent isn't in the group is the top node, and the rest are its `Items`. The per-tombstone `GetDeleteLogAsync` stays for tests and tools. Each entry shows the type, the name it had, **where it was** (view › ancestors › parent, as in search), what went with it ("1 Chapter, 2 Scenes, 2 Story Texts", with a Show link to list them), and who deleted it and when (display names). **Restore** calls `NodeService.UndeleteAsync` through `UiWrites` and reloads: the node and what was deleted *with* it come back under the old parent, and nothing deleted earlier does (A.4). The log keeps restored entries ("Restored … by …", with a link to the node; hidden unless "Also show what was restored" is ticked), so deleting something again is a new entry and nothing is lost from the record. Rules live in `DeleteLogModel` (C#): an entry whose parent is itself deleted has no button and says "It was inside “Opening”, which is deleted. Restore that first."; a read-only universe has no buttons (`CanWrite`). Lists show 100 entries with Show more. **Tested:** `DeleteLogTests` (both providers), `DeleteLogModelTests`, `DeleteLogPageTests`; checked by hand in the web host on SQLite (delete a scene, then its book; restore the book, which unblocks the scene). ⏳ Not built: restoring a *single* item out of an entry (undelete restores the action as one), a "deleted by" filter, and showing a restored node's references (they aren't restored, A.4). Restore passes the deletion it was shown (`UndeleteAsync(nodeId, expectedDeletedAt)`, the entry's `DeletedAt`): if the item was restored and deleted again since, with other contents, it fails with a conflict instead of bringing back a different deletion than the one the page described.

### F-92 Historical document library — 🟢 👥
- F-92.1 Tools › Show Historical Document Library: three panes: every document that ever existed (type badge, ID, owning object, **[DELETED]** marker), its revisions by edit time and name, and a read-only viewer.
- F-92.2 Contents are lazy-loaded per revision.
- **Web:** fine; paginate it, since it lists every document ever. **👥:** limit by permissions.
- ✅ **Built in Phase 7 (F-92).** **Tools › Historical document library** opens `universe/{id}/library`: every document in the universe, deleted ones included (creating a document writes an empty first revision, so one never written in is listed too) (the version history page can't open a deleted document; this can). Three panes (stacked on a narrow screen): **documents** (type badge, name, "Belongs to Scene “Opening”", **DELETED** marker, revision count, words, last saved, and where it is or was as linked steps), the chosen document's **revisions** (newest first: saved time, **the name the document had when it was saved**, words, who, "Latest"; links to open it and its version history, for a live document only), and a **read-only viewer** of one revision. "Owning object" is the document's parent, so a planning document or Story Text names its series, book, topic or scene, and "(deleted)" if that is gone too. Filter by name or owner, "Only deleted", sort by recently saved or name; the list shows 100 with Show more (F-92 "paginate"). The filter, sort, selected document and revision are all in the address (F-103). The count and the page say "every document in this universe, deleted ones included": creating a document writes an empty first revision, so a document that was never written in is listed too.
  - **Lazy loading (F-92.2):** the list reads no text, only each document's revision count, latest word count and dates (`DocumentService.GetLibraryAsync`, plus the node's latest metadata for its name, owner and deleted state). A document's revisions come from `GetRevisionsAsync` (no text) and the node's name history from `SnapshotService.GetHistoryAsync`, when the document is chosen; one revision's text is read by `GetRevisionAsync` when it is opened. The newest revision opens first.
  - **Permissions (👥):** every read needs the Viewer role on the universe, like the rest; the library shows only that universe's documents.
  - **Rules in C#:** `DocumentLibraryModel` (filter, sort, owner text, the name at each save) and `LibraryForm` (the address).
  - **Tested:** `LibraryTests` (both providers: owner, revision counts, deleted documents keep their last name, another universe's documents are absent, denial for a non-member), `LibraryModelTests`, `LibraryPageTests`; checked by hand in the web host on SQLite. ⏳ Not built: comparing two revisions in the library (the version history page does this for live documents, F-47.3), restoring a revision from the library (F-47.5 is the next piece), and a type filter.

---

## UI Conventions (cross-cutting)

### F-100 Two-click confirm delete — 🟢
- F-100.1 The first click turns the button into "CONFIRM?" (or custom text) for 1 second; a second click within that window performs the delete.

### F-101 Explicit "Apply" for metadata edits — 🟢 👥
- F-101.1 Edits to name/description/tag aren't saved until **Apply** (an orange button that appears only when dirty).
- **Web:** keep it, or switch to auto-save-on-blur. **👥:** either way, use optimistic concurrency.

### F-102 Global keyboard shortcuts — 🟡
- F-102.1 F1 opens Quick Add Concept (main window and editors); F2 opens Quick Open Document (main window).
- **Web:** browsers reserve F1 (and sometimes others); remap and show a shortcut help overlay.

### F-103 Tools as separate tabs/pages — 🟢 · 🔁
- F-103.1 Today: Search, Stats, Colors, History, Historical Library, element stats, and the reference finder are non-modal windows that can be open alongside the main window.
- **Decision:** each tool is a routable page (with its context in the URL, e.g. `/universe/{id}/search?q=…`) that can open in its own tab. Small pickers (tag editor, quick add, link managers) stay as in-page dialogs.

### F-104 Type-ahead pickers — 🟢
- F-104.1 Text box with a popup list showing "Showing first N of M matches" and a red "No results found"; used for concepts, documents, and reference targets.

---

### F-107 Soft delete everywhere — 🟢 👥
- F-107.1 *(test)* Deleting anything (plot element, concept, topic, document) marks it inactive instead of erasing it; its name and contents are preserved.
- F-107.2 *(test)* Every deletion writes a delete-log entry with time and object type (shown in F-91).
- F-107.3 *(test)* Deleted items disappear from lists, search, and pickers, but stay visible in history views (F-92) and point-in-time reads (F-108).
- **Web:** this is the foundation for undelete (W-10). **👥:** record who deleted it.

### F-108 Point-in-time ("as of") reads — 🟢
- F-108.1 *(test)* The whole universe can be read **as it existed at any timestamp**: elements, concepts, documents, and links. Items deleted later still show up when you look at an earlier time.
- F-108.2 *(test)* The list of distinct edit timestamps across the universe is available in order; it drives the daily-count exports (F-18.2, F-81).
- F-108.3 **Decided (Q-06): expose a "view universe as of <date>" utility**, read-only. It's not a first-class feature, so put it in a secondary spot (e.g. a Tools menu), not the main navigation. Uses:
  - satisfying curiosity about progress (word counts, how much existed then)
  - seeing how the universe was structured at a point in time (tree, concepts, links)
  - tracking down an old idea in a document that was later rewritten or deleted (pairs with all-versions search, F-60.5)
- F-108.4 The time-travel view should make it obvious it's a historical, read-only view (banner with the date, no edit controls), and allow jumping from an item to its revision history (F-47) or opening the document text as of that date.
- ✅ **Built in Phase 7 (F-108).** **Tools › View as of a date** opens `universe/{id}/as-of`, a page of its own rather than a mode of the views: the moment, the view and the selected item are all in the address (`AsOfForm`: `?at=` UTC to the microsecond, `view=`, `node=`), so a past state can be bookmarked and refreshed. It reads the universe at that moment through the same services the live views use (`UniverseLoader.LoadAsync(id, at)`, which marks the model read-only with `ReadOnlyKind.AsOf`, so the top bar shows "Historical view: Saga as it was on … Nothing here can be changed." (F-108.4)). Structure is today's (Q-02). The page offers **Earlier change / Later change** (the neighbours on the edit timeline), a **date-time box** (the end of the minute chosen on the viewer's clock, so 14:03 shows everything saved during 14:03), and **Jump to a day** (the state at the end of a day that had changes, with its change count). A time before the first change or after the last is held to it, and the page says so. A summary says how much existed then (items and words in documents, F-108.3). Below it, a tab per view with a read-only outline (the selected item's path opened; items stay inside this page), and for the selected item: its name, description and path as they were, its documents as of then (text, words, saved date, and a **History** link to that revision, F-108.4), its links as they were, and whether it still exists today ("Open it now" or "It has been deleted since."). Nothing in the page can write. **Quick add is not offered here** (F-108.4): no top-bar button, and the shortcut does nothing (`AsOfForm.IsAsOfPath`), because it would create concepts in the live universe under a banner saying nothing can change. When the address changes while a read is still running (stepping through dates, clicking through items) everything a read finds goes into locals and only the latest read may be drawn, so a slow answer to an earlier date can't appear under a later one; the page's "now" comes from `TimeProvider`.
  - **Data:** `SnapshotService.GetEditTimelineAsync` (F-108.2): the distinct moments the universe changed, UTC, oldest first: `ValidFrom` of node and document revisions and references, plus the moment a reference *ended* (removing a link writes no revision but changes a snapshot). `DocumentService.GetWordCountsAsync(universeId, at)` gives each document's stored word count as of a time (the caller keeps the nodes that existed). Rules for stepping and the address are in `EditTimeline` and `AsOfForm` (C#).
  - **Tested:** `EditTimelineTests` (both providers: the timeline, as-of reads of deleted and renamed items and of word counts), `AsOfModelTests`, `AsOfPageTests`; checked by hand in the web host on SQLite. ⏳ Not built: the outline opens only the selected item's branch (no expand/collapse of others), a per-type count breakdown in the summary, and comparing two moments; the edit timeline grouped by local day for the daily-count exports (F-18.2, F-81) beyond `EditTimeline.Days`.
- ✅ **The viewer's time zone (built in Phase 7).** The zone is per session (`SessionState.TimeZone`, one per Blazor circuit or app window, never a static, so two people on one server each read their own clock). Order: the user's saved choice (`UserPreferences` key `TimeZone`, an IANA name, set on the dashboard next to Theme; "Automatic" clears it), else the zone the viewer's device reports, else UTC. The **web** host asks the browser (`new Intl.DateTimeFormat().resolvedOptions().timeZone`, called through `IJSRuntime.InvokeConstructorAsync`; no JavaScript file of ours; a 3-second timeout); the **local apps** use the operating system's zone (`IDeviceTimeZone`, registered only by `AddReunionLocalApp`: the web server's own zone is never used). The layout draws no page until the zone is known (the saved choice or the device's, or the browser's answer), so a page never reads a date box or shows a time in the wrong zone and redraws. An unknown or empty name is "no zone" (`ViewerTimeZones.Find`), never an exception. `Formats.LocalTime`, `LocalDateTime` and `Ago` take the zone as a required argument: nothing in the UI calls `ToLocalTime()` or reads `TimeZoneInfo.Local` (except the local apps' `IDeviceTimeZone`). Where a date matters (links that expire, the audit lists on the administration and sharing pages) the page shows the date and time, not the time alone.
  - **Typed times (the as-of date box).** The box means the *end* of the minute typed, on the viewer's clock (F-108.3). A time the clocks skipped (02:30 on the night 02:00 becomes 03:00) means the first moment after the gap (03:00); a time the clocks showed twice (01:30 when 02:00 goes back to 01:00) means the later one; a date the calendar cannot hold once converted (9999-12-31 23:59, or 9999-12-31 23:58 in New York) is refused as "not a date and time", never thrown on (`ViewerTimeZones.ToUtc`, `AsOfForm.FromLocalInput`).
  - **Hosting.** The zone names need the operating system's time zone data: `tzdata` on Linux (and ICU, which .NET needs for IANA names on Windows). There is no server image in the repository yet; the one Phase 6 makes must include them. Without them every name is "unknown" and every viewer reads UTC: times are still right, only not on the viewer's clock.
  - **Tested:** `ViewerTimeZoneTests` (two zones reading one moment, per-session zones and their order, unknown names, a skipped time, a repeated time, the calendar's ends, days grouped by zone, the date's own zone in `Ago`), `AsOfPageTests` (the date box and a typed time in the session's zone); checked by hand in the web host (the browser's zone detected; a saved Asia/Tokyo beating the browser's America/New_York on the as-of page).

## Tech Stack (decided)

Decided in the stack planning session (2026-12). Items marked *(to validate)* are chosen but must pass the Phase 0 spike before real code depends on them.

### Guiding constraint
The developer works in C#/.NET and has **no JavaScript or React experience**, so everything must be readable and debuggable in C#. Use Blazor and NuGet component libraries; JavaScript is acceptable only *inside* maintained third-party components or as a few lines of isolated interop (e.g. clipboard on the web, F-46).

### Platform
| Topic | Decision |
|---|---|
| Runtime | **.NET 11** (STS, released 2026-11-10, end of support **2028-11-14**, the same date as .NET 10 LTS). Upgrade to .NET 12 LTS within a year of its release (Nov 2027). |
| UI framework | **Blazor**, written once in a shared Razor Class Library and hosted in different shells. |
| Data access | **EF Core 11**, PostgreSQL (server) and SQLite (local), one migrations assembly per provider (R-14). EF Core 11 throws on synchronous I/O, so the data layer is **async throughout**. |
| Server interactivity | **Interactive Server** render mode. **No WebAssembly mode**: it would need an HTTP API between the UI and the data layer. |

### Deployment hosts
| Host | Shell | Database | Targets | Status |
|---|---|---|---|---|
| `Host.Web` | Blazor Web App, Interactive Server | PostgreSQL | Self-hosted multi-user server in a homelab Linux LXC container (see [Self-hosting requirements](#self-hosting-requirements-hosted-server)) | Decided |
| `Host.Maui` | .NET MAUI Blazor Hybrid | SQLite | **Windows, Android** (required); iOS/macOS nice-to-have, untested (no Apple devices) | Decided |
| `Host.Maui` Linux target | MAUI **GTK4 backend** from `dotnet/maui-labs` (`Microsoft.Maui.Platforms.Linux.Gtk4`, BlazorWebView on WebKitGTK 6) | SQLite | **Linux desktop** (required) | *(to validate)*: experimental preview; Linux is not an announced MAUI target |
| `Host.Linux` (fallback) | **PhotinoX.Blazor** (Apache-2.0 fork of Photino.Blazor, WebKitGTK 4.1) | SQLite | Linux desktop | Only if the GTK4 backend fails the spike or is abandoned |

- The Avalonia MAUI backend was evaluated and not chosen: it doesn't support BlazorWebView yet.
- **Same services everywhere:** Interactive Server and Blazor Hybrid both run C# in a normal .NET process, so UI components call the same EF Core service classes directly in every host; only the database provider differs. A REST API is added only where something crosses the network outside the UI: `.trw3` upload (W-07), universe download/re-upload (W-08, W-13).
- **Presence and live updates** (W-04.3, W-05) use the server-side Blazor connection plus an in-memory presence service; local apps don't need them.
- **Opening documents** (F-42) ✅ *decided in Phase 5*: an `IDocumentOpener` service. The web opens a **new browser tab** (a plain `<a target="_blank">`, which pop-up blockers allow, unlike `window.open` through SignalR); the local hosts (Windows, Android, Linux) **open the document in place**, and Back returns to the list. A separate window on desktop is deferred (see Phase 5 results).

### Solution layout *(proposed)*
| Project | Contents |
|---|---|
| `ReunionLiterary.Core` | Domain types, write rules (A.4), fractional sort keys (A.6), word count (R-13); no EF or UI dependencies |
| `ReunionLiterary.Data` | EF Core model, services, search abstraction (A.8) |
| `ReunionLiterary.Data.Postgres` / `ReunionLiterary.Data.Sqlite` | Provider-specific configuration, FTS, migrations |
| `ReunionLiterary.Html` | The document HTML pipeline (F-41.3): `DocumentHtmlCleaner`, every host's `IHtmlCleaner` *(added in Phase 3)* |
| `ReunionLiterary.Importer` | `.trw3` importer (Appendix B) |
| `ReunionLiterary.Cli` | The `reunion` command-line tool: `reunion import` *(added in Phase 3)* |
| `ReunionLiterary.UI` | Razor Class Library: all pages and components, the view rules (`UniverseModel`), host wiring (`AddReunionUi`, `AddReunionLocalApp`) *(added in Phase 4)* |
| `ReunionLiterary.Host.Web` / `ReunionLiterary.Host.Maui` / `ReunionLiterary.Host.Linux` | Thin hosts: web server; Windows and Android; Linux GTK4 *(added in Phase 4)* |
| Test projects | Unit, data (against both providers), component, and end-to-end tests |

### Libraries
| Need | Package | Notes |
|---|---|---|
| Component suite | **Radzen.Blazor 13.x** (MIT) *(to validate)* | HtmlEditor (F-41), Tree (F-10; drag-drop is built in C# on its item template, F-13, see Phase 0 results), DataGrid (F-21, F-30), ColorPicker (F-72), Autocomplete (F-51, F-104), Dialog, ContextMenu, Charts (F-18, F-80). Use 13.x: older versions don't target net11.0. **Fallback:** Syncfusion Blazor (Community License; stronger editor and tree drag-drop, but vendor lock-in). MudBlazor was rejected: no rich-text editor or tree drag-drop. |
| Databases | `Npgsql.EntityFrameworkCore.PostgreSQL` 11.x, `Microsoft.EntityFrameworkCore.Sqlite` 11.x | |
| HTML sanitizing (F-41.3) | `HtmlSanitizer` (Ganss.Xss) | Server side, on every save and import |
| HTML normalization, plain-text extraction | `AngleSharp` | Import (W-07.6) and `PlainText` (A.2). `HtmlAgilityPack` is used only by the importer, to reproduce TRWEdit3's statistics word count for the report |
| Revision diff (F-47) | `DiffPlex` or a C# port of diff-match-patch | Rendered to HTML on the server |
| `.docx` manuscript export (F-17) | `DocumentFormat.OpenXml` | In `ReunionLiterary.Export`. `HtmlToOpenXml` is not used: documents hold only paragraphs and basic inline formatting, converted in C# (Phase 9) |
| Fractional sort keys (A.6) | **Own implementation** in `Core` (~150 lines) | Verified against the test cases of the `fractional-indexing` npm package; the `FractionalIndexing` NuGet port was judged too small and unproven |
| Keyboard shortcuts (F-102) | `Toolbelt.Blazor.HotKeys2` | |
| Clipboard and downloads (F-17, F-46, F-81) | `UI/wwwroot/export.js` (two functions) on the web; local apps save to the Downloads folder | The clipboard in the local apps uses the same browser-engine API for now (Phase 9) |
| Encrypted `.trw3` import (W-07.4) | **`SQLite3MC.PCLRaw.bundle`** (SQLite3 Multiple Ciphers) | Decided in Phase 0: opens SQLCipher 4 files via `cipher=sqlcipher&legacy=4` URI parameters. Works with Microsoft.Data.Sqlite 11; the older `bundle_e_sqlcipher` doesn't. **Since Phase 3 it is the only native SQLite:** `ReunionLiterary.Data.Sqlite` uses `Microsoft.EntityFrameworkCore.Sqlite.Core` with this bundle, so the app database and encrypted `.trw3` files share one SQLite build (two bundles in one process would conflict), and F-112 could use it later. |
| Sign-in (W-01) | ASP.NET Core Identity (with passkeys), `Microsoft.AspNetCore.Authentication.OpenIdConnect`; optional `Microsoft.AspNetCore.Authentication.Google` / `.MicrosoftAccount`, and `AspNet.Security.OAuth.GitHub` for GitHub | External providers are off by default |
| PostgreSQL integration tests (incl. RLS, A.11) | `Testcontainers.PostgreSql` | Runs a real PostgreSQL in Docker for tests |
| Component tests | `bUnit` | C# |
| End-to-end tests | `Microsoft.Playwright` (.NET) | Browser tests written in C# |

### Self-hosting requirements (hosted server)
The server is meant to be installed by individuals in a homelab, and a long-term goal is an install script in the **Proxmox community-scripts** project (new scripts go through its staging repository before maintainers promote them; check the current contribution rules when the time comes).
- **One Debian LXC container:** the app, PostgreSQL, and a systemd service. No other services required.
- **No outbound connections by default:** no CDNs (all CSS, JS, and fonts are served by the app), no telemetry, no automatic update checks. External sign-in providers are the only opt-in exception (W-01.3).
- **Two PostgreSQL roles:** `reunion_owner` (owns the schema, runs migrations) and `reunion_app` (used at runtime; not a superuser, no `BYPASSRLS`). See A.11.
- **First-run setup** through a one-time token in the service log (W-02.1).
- **Release artifacts:** versioned GitHub releases with a linux-x64 build; database migrations apply automatically on start or update; configuration in a fixed file location plus environment variables; a health endpoint; an update path an install script can drive.
- **HTTPS** is expected from a reverse proxy; the app also works over plain HTTP with reduced features (W-01.5).
- **License (decided 2026-12-18): AGPL-3.0-or-later**, chosen so modified copies run as a network service stay open (section 13). All dependencies checked: MIT, Apache-2.0, PostgreSQL and MPL-2.0 (HotKeys2), all compatible. Because of section 13, a modified hosted copy must offer its source to its users; a "Source code" link in the app is not built yet. Contributions from others need a CLA or a license-in-equals-license-out agreement if the license might change later.

### Development and test environment
Step-by-step setup instructions: [DevEnvironmentSetup.md](DevEnvironmentSetup.md).
- Development on Windows (the .NET 11 SDK is installed).
- **Visual Studio on Windows is the development and testing tool:** building, debugging, and running tests through Test Explorer.
  - Unit, data, and component tests run on Windows by default. The `Testcontainers.PostgreSql` tests need Docker Desktop (WSL2 backend) running on Windows.
  - Linux runs from Visual Studio: a WSL launch profile runs or debugs an app inside WSL, and Test Explorer can run tests in WSL through a `testenvironments.json` file (remote testing). Both are confirmed during the spike, especially for the GTK4 GUI app.
  - The MAUI Windows and Android targets (Android emulator or a device) are run and debugged from Visual Studio as usual.
- **WSL2 (with WSLg) is the day-to-day Linux environment.** WSLg runs Linux GUI apps as normal Windows windows, so the GTK4 build of the local app can be run and checked without starting a VM.
  - Distro: **Ubuntu 24.04** (`wsl --install -d Ubuntu-24.04`), with the GTK4 and WebKitGTK 6 runtime packages, a basic font package (e.g. `fonts-dejavu`), and the .NET 11 SDK installed inside it.
  - Visual Studio's WSL launch profile builds on Windows and runs the output in WSL. For command-line builds inside WSL, a clone in the Linux file system (e.g. `~/src/...`) is much faster than building from `/mnt/c/...`.
  - If WebKitGTK shows a blank or flickering window, try `WEBKIT_DISABLE_DMABUF_RENDERER=1` and/or `WEBKIT_DISABLE_COMPOSITING_MODE=1`.
  - Also used for: running `Host.Web` against PostgreSQL during development, and the `Testcontainers.PostgreSql` tests (Docker Desktop's WSL2 backend, or Docker inside WSL). This gives the data layer and the access rules (Phases 2 and 6) Linux coverage from the start.
- **A Linux VM is used for release checks** (desktop distro with GTK4/WebKitGTK 6, e.g. Ubuntu 24.04+ or Fedora 40+). WSLg isn't a full desktop: it has no desktop shell, tray, launcher entries, or file associations, and doesn't exercise installing a package (`.deb`, Flatpak). The VM checks those, plus behavior in a real desktop session. If WebKitGTK shows a blank window without GPU acceleration, try the same environment variables or enable 3D acceleration in the VM.
- The **LXC install script** (Phase 10) is tested in the VM or a Proxmox test container.
- Whether the GTK4 Linux target builds on Windows (for Visual Studio's WSL profile) or must be built inside WSL is checked in the spike.

### Phase 0 spike (before real implementation)
A throwaway solution with the shared UI library, `Host.Web`, and `Host.Maui` (Windows, Android, Linux GTK4 targets), to confirm:
1. Radzen HtmlEditor round-trips real HTML from a `.trw3` file (after sanitizing) without mangling it.
2. Radzen Tree drag-drop supports **reorder within siblings** and **re-parenting** (F-13), not just one of them.
3. The editor and tree run reliably on all three platforms, especially the GTK4 Linux target (in WSLg first, then once in the VM). If Linux fails, add the PhotinoX host; if Radzen fails, try Syncfusion.
4. Radzen's themes and fonts load only from the app itself (no Google Fonts or CDN requests), as the self-hosting requirements demand.
5. The Visual Studio workflow works: debugging the GTK4 app through the WSL launch profile, and running tests in WSL from Test Explorer.

### Phase 0 results *(2026-12-13, in progress)*
Spike code: branch `spike/phase0`, folder `spike/` (throwaway; not merged). Versions tested: Radzen.Blazor 13.7.0, `Microsoft.Maui.Platforms.Linux.Gtk4` 0.1.0-preview.17, HtmlSanitizer 11.0.88, Microsoft.Data.Sqlite 11.0.1, SQLite3MC 2.8.0.

| # | Check | Result |
|---|---|---|
| 1 | Editor round trip | ✅ **Synthetic samples** (manuscript styles, lists, tables, `<font>`, Word paste, script and `onerror` injection): sanitized HTML loaded into `RadzenHtmlEditor`, edited (type then delete a character), and compared after normalization. **Identical** in Chromium (Blazor Server), WebView2 (MAUI Windows), and Android WebView. WebKitGTK (Linux) adds a trailing `<br>` to some documents after editing: WebKit's usual placeholder, harmless, but the save pipeline must strip trailing `<br>` in blocks. ✅ **Real documents:** the 12 largest documents from a real universe (21–35 KB) are **identical** in Chromium, and the sanitizer changed nothing in any of them. **Finding:** on Blazor Server, `RadzenHtmlEditor` sends the whole document to the server on every change, and SignalR's default 32 KB limit on client messages dropped the connection for the one document over 32 KB. Phase 4 must raise `MaximumReceiveMessageSize` (the spike uses 2 MB) and cap document size to match, and should debounce or save on blur rather than per keystroke for long documents. MAUI hosts don't use SignalR and aren't affected. |
| 2 | Tree drag-drop | ✅ **HTML5 drag-drop doesn't work in the app hosts:** it works in Chromium (Blazor Server), but **WebKitGTK** blocks it, and in **WebView2** (MAUI Windows) the operating system takes over the drag: a "Copy" tooltip shows, and the drop never reaches the page. MAUI 11.0.10 also creates the WebView2 with `AllowDrop = false`; turning it on removed the "forbidden" cursor but didn't fix the drop. **Decision: drag with pointer events, not HTML5 drag-drop.** A mouse sends pointer events to whatever is under it, so each row's drop zones (top 30% = before, bottom 30% = after, middle = into) handle them in C#, with no JavaScript and no operating-system drag-drop. ✅ **Works in Chromium (Blazor Server), WebView2 (MAUI Windows) and WebKitGTK (Linux):** before, after and into all work; dropping a node into its own subtree is refused, and letting go anywhere else cancels. `RadzenTree` has **no built-in drag-drop**. **Touch:** on a real phone, dragging scrolls the whole tree, and touch sends every pointer event to the element where the touch started, so drop zones can't react. Touch devices use **move buttons** on the selected node instead: ✅ **Up**, **Down**, **Indent** (last child of the node above), **Outdent** (after its parent), and **Move into…** a chosen node (F-13). They share the drag-drop move code and suit keyboard users too. The spike allows any drop; the real app will also refuse drops that break the planning hierarchy (e.g. a scene inside a scene), both while dragging and in the buttons' choices. |
| 3 | Runs on all platforms | ✅ **Builds and runs** on Blazor Server, MAUI Windows, MAUI Android (API 35 emulator), and the GTK4 backend in WSLg: the editor self-test passes on each, so Radzen's JavaScript interop works in all four web views. The PhotinoX fallback isn't needed so far. ⏳ The Linux VM run is still to do. |
| 4 | No external requests | ✅ Every request on the web host goes to the app itself. Radzen 13 ships its fonts (Material Symbols, Roboto Flex, Inter, Source Sans 3) as static assets, with no Google Fonts or CDN. **Finding:** a sanitized `<img src="…">` still makes the browser fetch that URL, so the real sanitizer must allow only `data:` and app-relative image sources (W-07.6), or an imported document could make requests outside the network. |
| 5 | Visual Studio WSL workflow | ◐ The GTK4 project **builds on Windows**, but a normal Windows build doesn't run in WSL: its static web assets manifest points at Windows paths. A **Windows `dotnet publish -r linux-x64`** runs correctly in WSL. ✅ **Solved for building on Windows:** after each Windows build, a small MSBuild target rewrites the manifest's `C:\…` paths to `/mnt/c/…`. The Windows build output then runs in WSL and passes the editor self-test on all 15 samples. The project also needs a `WSL2` launch profile; without one, Visual Studio runs it as a Windows program, which fails with "GTK 4 was not found". WSL's non-interactive shells need `dotnet` on their PATH (a link in `/usr/local/bin`). ✅ **Tests:** a Windows-built test project also runs in WSL (`dotnet test` on Ubuntu, 2 of 2 passing), which is how Test Explorer runs tests through `testenvironments.json`. ⏳ Still to check by hand in Visual Studio: F5 with a breakpoint through the WSL profile, and choosing the WSL environment in Test Explorer. |
| — | SQLCipher package (W-07.4) | ✅ **Decided: `SQLite3MC.PCLRaw.bundle`** (SQLite3 Multiple Ciphers). `SQLitePCLRaw.bundle_e_sqlcipher` (used by TRWEdit3) stopped at 2.1.11, and Microsoft.Data.Sqlite 11 needs SQLitePCLRaw 3.x. SQLite3MC opens a file encrypted the way TRWEdit3 does it, on Windows and Linux. Wrong and missing passwords fail with SQLite error 26. **How:** the cipher must be chosen through URI parameters (`file:…?cipher=sqlcipher&legacy=4` plus `Password=`), because Microsoft.Data.Sqlite reads the file while opening, before any `PRAGMA` can run. |

**Other findings:**
- **Sanitizer defaults:** HtmlSanitizer drops `class` attributes (e.g. Word's `MsoNormal`) and Office tags like `<o:p>`, and rewrites inline styles into a normalized form (`0in` → `0`, `12.0pt` → `12pt`) without changing their meaning. That's the behavior we want for imports.
- **GTK4 project setup:** the Linux host needs `Microsoft.NET.Sdk.Razor` (not `Microsoft.NET.Sdk`) so the shared library's static assets are served, and it uses the standard MAUI `BlazorWebView` control with `AddLinuxGtk4BlazorWebView()`. Mark it `<SupportedOSPlatform>linux</SupportedOSPlatform>` to silence the platform-analyzer warnings.
- **MAUI page setup:** without the Blazor template's stylesheet, `#blazor-error-ui` needs `display: none`, or the error banner always shows. On Android the page needs top padding for the status bar.

### Later expansion: custom calendar systems
- ⏳ **Explore custom calendars** (fantasy worlds rarely use the modern calendar: other month names and lengths, other year counts, eras). Rule that stays fixed: **ISO 8601 is always the internal form**, used for storage, comparing and sorting; a custom calendar is a way to *show and enter* a date, converting to and from an ISO moment (a world's own epoch and calendar definition would map its dates onto ISO ones). Questions to settle then: where a calendar is defined (per universe, in the structure/template), how a date outside 0001–9999 or before the world's own epoch is held, whether a world's own time of day and day length map onto ISO, how reduced precision (year only, month only) converts, how events get dates (they have none today; the timeline sorts by a year typed in the name), and how calendars appear in search and the as-of page. Starting point: `PartialDate` and `PartialDateInput` are the only places that read or draw these dates.

### Still open for the stack
- ✅ Android form factor: **phones and tablets**, with three responsive layouts (UI layout decisions, 2026-12-13).
- ✅ `IDocumentOpener` behavior per host (F-42): decided in Phase 5.

## Implementation Phases

The order of work, decided in the planning session (2026-12). Principles:
- **Real data early:** the importer comes right after the data layer, so the schema is tested against real `.trw3` files before any UI exists.
- **Every phase is verifiable in C#:** each ends with passing tests (run from Visual Studio's Test Explorer) or a runnable result, never "trust it works."
- **Usable locally first, then hosted.**
- **Leave room for encryption:** F-112 isn't scheduled, but the [A.13 readiness rules](#a13-encryption-readiness-for-f-112) apply to every phase.

| # | Phase | Delivers | Size | Done when |
|---|---|---|---|---|
| 0 | **Spike** (throwaway) | Answers to the risky questions | S | The [Phase 0 spike](#phase-0-spike-before-real-implementation) checks pass, or the fallbacks are chosen |
| 1 | **Foundation** | Solution skeleton, build conventions, `Core` library | M | All tests pass in CI on Windows and Linux |
| 2 | **Data layer** | EF model, both providers, write rules, as-of queries | L | Write rules (A.4) and snapshot queries (A.5) pass on SQLite **and** PostgreSQL |
| 3 | **Importer** | Command-line `.trw3` import with report | M | **Milestone 1:** real files import with matching word counts |
| — | *UI layout session* | Planning only: screen layout, navigation, Android form factor (W-12) | — | Layout decisions recorded in this document |
| 4 | **App shell & views** | Web and MAUI hosts, universe dashboard, create from template, import `.trw3`, universe settings, Tree / TabbedLists / List views with create, edit, move, delete | L | Browse and edit an imported universe on Windows, Linux, and Android |
| 5 | **Documents** | Editor, save / draft / conflict handling, word count, history & diff, references, quick add, quick open | L | **Milestone 2:** usable for real writing in the local app |
| 6 | **Accounts & sharing** | Identity, setup token, invites, groups, grants, RLS, admin tools, presence, protected universes | L | A.11 security tests pass; two users with different access behave correctly |
| 7 | **Search, history & recovery** | FTS on both providers, time-travel view, delete log, historical library, draft manager, undelete / restore | M | Search finds old revisions; a deleted item can be restored |
| 8 | **Template tools** | Advanced settings editor, admin structure editing, save as template | M | A custom template can be created and used for a new universe |
| 9 | **Exports & statistics** | `.docx` manuscript, document exports and clipboard, statistics dashboard, daily counts | M | An imported book's manuscript opens correctly in Word |
| 10 | **Packaging & deployment** | Linux release build, LXC install script, systemd service, update path, MAUI app packages, universe download, shortcuts, responsive polish | M | **Milestone 3:** a fresh LXC install works for the family |
| 11 | **Agent access (MCP)** | MCP endpoint on the server, access tokens, request/approve per universe, agent tools, edit source, unwind and purge (W-14) | L | An agent edits an approved universe through a token, and an Editor unwinds its changes; every tool is refused when either switch is off |

**Ordering note:** the app shell and documents (Phases 4–5) come **before** accounts and sharing (Phase 6), so a usable local app arrives sooner. Until Phase 6 the web host runs with a temporary single development user and **must not be exposed on a network**. Services take a current-user/access abstraction from Phase 2, so Phase 6 plugs in the real rules without rewriting them. If the server needs to go on the network earlier, Phase 6 can move ahead of Phase 4.

### Phase details

**Phase 0 — Spike.** See [Phase 0 spike](#phase-0-spike-before-real-implementation): Radzen editor with real imported HTML, tree drag-drop, the GTK4 Linux target (WSLg, then the VM), no external asset requests, the Visual Studio WSL workflow. Also decide which SQLCipher package to use (W-07.4). Record the outcomes in this document; discard the spike code.

**Phase 1 — Foundation.**
- The [solution layout](#solution-layout-proposed) as projects, a `Directory.Build.props` with nullable reference types and warnings as errors, and central package management (`Directory.Packages.props`).
- In `Core`: UTC clock and UUIDv7 helpers; fractional sort keys (A.6) verified against the `fractional-indexing` npm package's test cases; the shared word-count algorithm (R-13); tag decoding (A.7); `UniverseStructure` with its validation rules and the two built-in template definitions (A.9, A.12).
- A `CLAUDE.md` describing the repository's conventions for later sessions.
- CI that builds and runs the tests on Windows and Linux.

*Phase 1 results (2026-12-13):*
- **Layout:** `ReunionLiterary.slnx`, `src/ReunionLiterary.Core`, `tests/ReunionLiterary.Core.Tests`; `global.json` (.NET SDK 11.0.101), `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `testenvironments.json`. The other projects in the [solution layout](#solution-layout-proposed) are added in the phase that fills them (Data: 2, Importer: 3, UI and hosts: 4), so the solution never holds empty projects, and CI doesn't need the MAUI workloads before there's a MAUI app.
- **Tests:** xUnit v3 on Microsoft.Testing.Platform, opted in through `global.json` (the .NET 10+ SDK's `dotnet test` requires this for xUnit v3). 160 tests pass on Windows and, from the same Windows build, in WSL (`scripts/Test-All.ps1`). The **sort keys** pass the reference package's entire test suite, ported case by case.
- **CI:** `.github/workflows/ci.yml` builds and tests on `windows-latest` and `ubuntu-latest`. ✅ The first run (2026-12-13, on the push to [GitHub](https://github.com/Ryan-Timmerman/Reunion-Literary-Editor)) passed on both. `scripts/Test-All.ps1` is the local equivalent, and also runs the tests in WSL.
- **Time:** stored timestamps are truncated to **microseconds** (`UtcTime`), PostgreSQL's `timestamptz` precision, so values round-trip on both providers and two revisions one tick apart can't collapse; `NextValidFrom` steps by one microsecond.
- **JSON:** `UniverseStructure` uses source-generated System.Text.Json (trimming-safe for MAUI and Android), camelCase names and enum strings, and rejects unknown members.
- **Structure validation:** besides the seven A.12 rules, it also checks that types with a view are allowed under the root, child rules aren't duplicated, required names aren't empty, colors are `#RRGGBB`/`#AARRGGBB`, and the palette has 10 colors.
- **Word count (R-13):** split on any whitespace; a piece counts if it contains a letter or digit; Chinese and Japanese characters count one each. On 12 real documents (51,558 words) it matches TRWEdit3's **live editor** count to within 3 words. TRWEdit3's **statistics** count was 2.4% lower, because it split only on spaces and skipped words starting with a quote mark or digit. ✅ Milestone 1 compares both (decided in Phase 3): see the Phase 3 results.

**Phase 2 — Data layer.**
- The Appendix A tables, UTC value converters (Timestamps section), partial indexes (A.3), and one migrations assembly per provider (R-14).
- Services implementing every A.4 write rule, including creating a universe from a `UniverseStructure`, and the A.5 snapshot queries (with the recursive CTE).
- A current-user / access abstraction used by every service; it allows everything until Phase 6.
- The encryption-readiness seams (A.13): `IContentProtector` (a pass-through for now) on every content read and write, a per-session key ring, and `IUniverseCapabilities` (allows everything for now). Cheap now, and they keep F-112 possible later.
- Tests run against SQLite and against PostgreSQL (`Testcontainers.PostgreSql`).

*Phase 2 results (2026-12-13):*
- **Projects:** `ReunionLiterary.Data` (the provider-neutral model, services, and the shared `ReunionDbContext`), `ReunionLiterary.Data.Sqlite` and `ReunionLiterary.Data.Postgres` (each with its own `DbContext` subclass, model differences, and migrations, R-14), and `tests/ReunionLiterary.Data.Tests`. The EF tools are a local tool (`dotnet tool restore`, then `dotnet ef migrations add <Name> --project src/ReunionLiterary.Data.<Provider>`, once per provider).
- **Provider differences** are small: SQLite stores timestamps as fixed-width UTC text (`2026-12-13T09:30:00.123456Z`) through a value converter; PostgreSQL uses `timestamptz` and `COLLATE "C"` on `Sort`. Table and column names are EF's PascalCase defaults on both, so raw SQL (the A.5 tree query) is the same text on both. Raw SQL returns only IDs and depths; rows are then loaded through LINQ, so converters and `IContentProtector` always apply.
- **Services** (`NodeService`, `DocumentService`, `ReferenceService`, `SettingsService`, `UniverseService`, `TemplateService`, `SnapshotService`, `UserService`) implement every A.4 rule that local apps need. Each operation uses its own short-lived context and one transaction with one `now`. Optimistic checks close the expected row with `UPDATE … WHERE Id = @expected AND ValidTo IS NULL` and report a conflict if no row changed. A unique-index violation also becomes a conflict. Refusals are `DataException` with a `DataErrorCode`, and their messages never contain content (A.13 rule 8). `DatabaseInitializer` applies migrations and refreshes the built-in templates on startup.
- **Seams:** `ICurrentUser`, `IUniverseAccess` (allows everything until Phase 6), `IUniverseCapabilities`, `IContentProtector` and `IUserKeyRing` (A.13), and `IHtmlCleaner`. `IHtmlCleaner` has no default registration (see the review below); until Phase 3 builds the sanitizing pipeline, only the tests register the pass-through. Tests show that every content column is written and read through `IContentProtector`, and that services refuse when `IUniverseAccess` denies.
- **Changes to Appendix A** (recorded here; A.2 still describes the intended model):
  - `NodeTypes.Key` and `ReferenceTypes.Key` keep each type's template-local key, so a universe's structure reads back as the same `UniverseStructure`. This is what "create from another universe" uses, and later "save as template". A test checks that the Classic template reads back unchanged.
  - `NodeTypeChildRules` and `ReferenceTypeRules` also carry `UniverseId`, so structure reads and RLS need no join.
  - `Universes.RootNodeId` is a plain indexed column, not a foreign key. The root node points back at the universe, and both rows are inserted in one transaction.
  - The universe root's `NodeTypes.ColorHex` is an empty string.
- **Decisions made while building:**
  - **Undelete** restores the node and the descendants that were deleted *in the same action*, which share the tombstone's timestamp. Children that had been deleted earlier stay deleted.
  - A node placed next to **equal sort keys** gets a key after all of them. *(Superseded in the UI layout session: the tied group is re-keyed, A.6.)*
  - A **move** to another parent checks `MaxChildren` at the new parent and `MinChildren` at the old one.
- **Not built yet, by plan:**
  - Phase 6: the access-control tables (A.2 "server only"), sharing, ownership transfer and membership, and RLS.
  - Phase 7: search index maintenance (A.8). ✅ Built; see A.8 "As built (Phase 7, search index)".
  - Phase 8: structure editing and saving a universe as a template.
- **Review (2026-12-13):** an adversarial review found these; probe tests reproduced the first five, while all 106 data tests passed. ✅ Fixed the same day:
  - **Concurrent writes on PostgreSQL** (SQLite was already correct: it runs one write transaction at a time). Each write read first and wrote later, so two writes could both pass their checks: two moves formed a cycle that detached a branch; a create, or a new reference, landed under a node being deleted; two "create at end" got equal sort keys; and child counts could be exceeded. **Fix:** the per-universe write lock (A.1 "Concurrent writes"): `ReunionDbContext.LockUniverseAsync`, a `pg_advisory_xact_lock` on PostgreSQL, taken right after the transaction begins in create, move, delete, undelete, add reference, save document and delete universe. `ConcurrencyTests` holds two writes between their checks and their changes (a gate in the clock, which every write reads right after its checks); with the lock removed, all four PostgreSQL cases fail.
  - **SQLite parameter limit:** EF Core sends `list.Contains(…)` as one parameter per item on SQLite, which allows 32,766, so reading or deleting a subtree of about 32,000 nodes (about 16,000 for a delete) failed. **Fix:** `IdChunks` splits ID lists into chunks of 1,000; a test reads and deletes a 33,000-node subtree.
  - **Reference intervals after a clock correction:** `DeleteAsync` closed references with a `now` taken from the node revisions only. **Fix:** the references' `ValidFrom` counts too (A.1).
  - **No structure read with IDs:** **Fix:** `UniverseService.GetStructureRowsAsync` returns views, node types, child rules and reference types with their IDs (archived ones included); the tests use it instead of reading tables.
  - **HTML cleaning failed open:** **Fix:** no default `IHtmlCleaner` registration, and drafts are cleaned and counted like saves (A.2).
  - **Same-universe integrity was app-only:** **Fix:** the composite keys of A.3; a test inserts a node with another universe's type and a revision with a mismatched `UniverseId`, and both are refused.
  - **Settings weren't validated:** **Fix:** `UniverseSettingKeys` in Core types the known keys (A.9); the settings service and `StructureValidator` both check them. Unknown keys are still accepted (open in A.9).
  - **Primary-key collisions were reported as conflicts:** now only unique indexes other than primary keys become `Conflict`; a duplicate ID is a bug and surfaces as one.
  - **Tests:** `AccessTests` now calls every universe-scoped service method and checks the role it needs and that every check names the right universe; the test content protector marks values with their universe, so reading under the wrong one fails; the PostgreSQL tests use the Debian image (`postgres:17`, `en_US.utf8`), so the sort-order test depends on `COLLATE "C"`.
  - Built with the fixes: archive / unarchive and delete universe (A.4, Q-13). The `Initial` migrations were regenerated for both providers (nothing had shipped).
- **Tests:** after the review, 65 data tests run on SQLite (a file per test) and on PostgreSQL (`postgres:17` through Testcontainers; one migrated template database, copied per test), plus one registration test: 131 in all. With the Core tests (167), all 298 pass on Windows and in WSL. Docker Desktop serves both: Windows reaches it through its named pipe, and WSL through its socket. Settings:
  - `REUNION_TEST_POSTGRES` points the tests at an existing server, or turns them off with `none`.
  - Without Docker, the PostgreSQL tests are skipped, unless `REUNION_REQUIRE_POSTGRES=true`.
  - CI requires them on Linux and turns them off on Windows, whose runners can't run Linux containers.

**Phase 3 — Importer.**
- A console tool (`reunion import <file>`) implementing Appendix B on top of the Phase 2 services, writing history with original timestamps.
- The HTML normalization and sanitization pipeline (F-41.3, W-07.6), shared later with the editor's save path.
- The import report (W-07.7): counts per type, warnings, and story word counts before vs. after.
- Things the Phase 2 services don't do yet, to settle when the importer is designed:
  - **Original timestamps:** the services take every time from the injected `TimeProvider`, so the importer needs its own service scope with a clock it sets per legacy row (or the services need an explicit-time entry point for imports).
  - **Auto-created children:** creating a Scene also creates its Story Text (R-08), so the importer must fill that one rather than create another (`MaxChildren = 1`).
  - **Deleted items and history:** the services can only reach a deleted state through delete; importing a deleted item with its history means replaying create → edits → delete at the original times.
  - **Undelete grouping:** undelete treats tombstones with the *same timestamp* under a node as one delete action (Phase 2 decision). Legacy timestamps may be coarse, so separate imported deletes could share a time and be restored together; check this against real files.
- **The cleaner fails closed:** the data layer registers no default `IHtmlCleaner`, so a host without one fails when it first resolves a data service, instead of storing raw HTML. The pass-through cleaner exists only for tests. The importer and the hosts register the real pipeline.

*Phase 3 results (2026-12-13):*
- **Decisions (asked at the start of the phase):**
  - **Word-count check (Milestone 1):** both. Every imported revision's stored `WordCount` must **exactly** equal `WordCounter` (R-13) on the legacy HTML, so cleaning never changes a count. TRWEdit3's own statistics count (reproduced with HtmlAgilityPack) is reported for information, and live documents that differ from it by more than **5%** (and at least 3 words, so tiny documents don't flood the list) are listed; they don't fail the import.
  - **Encrypted files (W-07.4)** are supported now. The tests build a SQLCipher 4 file with SQLite3MC. ✅ A real file encrypted by TRWEdit3 (`The Katalogos Project.trwedit`, 3.1.4) imported and passed every check on 2026-12-13: 54 nodes, 18 document revisions, word counts all matching (1,952 live words; TRWEdit3's statistics: 1,912). Its one warning: 2 documents have content but no docMap row (never attached to an object in TRWEdit3), so they aren't imported.
  - **Real-file test:** opt-in. `REUNION_TEST_TRW3` names a file (and `REUNION_TEST_TRW3_PASSWORD` its password); without it the test is skipped, as in CI. Committed tests use small synthetic files the tests build.
  - **Output:** `reunion import` writes `<name>.reunion.db` and `<name>.reunion.import-report.md` next to the source file by default.
- **Projects:** `ReunionLiterary.Html` (`DocumentHtmlCleaner`), `ReunionLiterary.Importer` (legacy reader, mapper, report, `Trw3Importer`), `ReunionLiterary.Cli` (the `reunion` tool), with `ReunionLiterary.Html.Tests` and `ReunionLiterary.Importer.Tests`.
- **Original timestamps:** a new `ImportService` (in `ReunionLiterary.Data`) takes a whole `HistoryImport` (nodes with their revisions, documents, labels and reference lifetimes, each with its own times) and writes it, with the universe, in **one transaction**; nothing is written if any check fails. It keeps the other services' rules: chains are contiguous (`ValidTo` = next `ValidFrom`), document HTML is cleaned and counted like a save, content goes through `IContentProtector`, the importing user owns the universe and is `EditedBy` on every row (B.4 step 8), and the **final** state must obey the child rules (live parents, Story Text 1/1) and reference rules. Earlier history is checked only for what queries need (parents exist and are allowed at each revision's time; Q-02). Universe creation was split out of `UniverseService.CreateAsync` so both use the same code. This replaces the "clock per legacy row" idea: replaying edits through the services one by one couldn't express legacy deletes or moves faithfully.
- **Mapping rules added to B.4** (in `LegacyMapper`; each change is counted or warned about in the report):
  - **Times:** `editTime` is UTC (TRWEdit3 wrote `DateTime.UtcNow`), parsed with up to 7 fractional digits and truncated to microseconds. A time is moved forward only to keep each chain strictly increasing (1 µs steps) and to keep a node no older than its parent, a document no older than its node, and a link no older than its nodes. The universe is created at the file's oldest time.
  - **A document node** exists from its first docMap row or its first content, whichever is older.
  - **Deletes cascade** as A.4 does: when a node is deleted, each live child with no later revision gets a tombstone at the **same** time, so undelete restores them together (this settles the Phase 2 "undelete grouping" concern for imports). A node still live under a deleted parent at the end is deleted too, with a warning.
  - **Story Text:** a live scene without one gets an empty one; extra ones become Planning Documents. Both are warnings.
  - **References** end when either node is deleted, and a link that starts while a node is deleted is skipped.
  - **Labels:** an empty or inactive `docVersionTags` row removes the label.
  - **Skipped with a warning:** objects under a missing parent (with their subtree), documents of skipped owners, content with no docMap row, links to unimported nodes. Autosaves are counted, not imported (Q-04).
  - **Structure:** the built-in Classic template with the file's `appStyles` type colors and `TagCategory0`–`9` palette (invalid colors are warned about and keep the template's); `Category…` and `InvalidConcept` keys are ignored.
- **HTML pipeline (`DocumentHtmlCleaner`, F-41.3, W-07.6):** body only; `script`, `style`, `iframe`, `object` and similar elements are removed with their content; `<font>` becomes a `<span>` with the same styles (`size` 1–7 → CSS keywords); attribute-less spans are unwrapped; a `<br>` that ends a block after text is removed (the WebKit finding from Phase 0), while `<p><br></p>` and `text<br><br>` keep their meaning. Then HtmlSanitizer, with **disallowed elements unwrapped rather than dropped**, so their text and the word count stay. Form controls are disallowed (HtmlSanitizer allows them by default). Links may use http, https, mailto or be relative; anything the browser loads by itself (`img src`, CSS `url()`) must be a `data:image/png|jpeg|gif|webp|bmp` URL or a path on the app (protocol-relative URLs are refused), as Phase 0 required. Cleaning is idempotent.
- **Untrusted files (W-07.8):** the source is copied into a new temporary folder, marked read-only, and opened read-only with `immutable=1` (so a file left in WAL mode still opens); the original is never opened. Unknown schema versions, the v4 layout, non-SQLite files, and missing or wrong passwords fail with a clear `ImportException`.
- **`reunion import`:** `--out`, `--report`, `--name`, `--user`, `--overwrite`, `--append`; the password is prompted (`--password`) or read from `REUNION_IMPORT_PASSWORD`, never taken as an argument. Exit codes: 0 imported and checked, 1 error (a newly created database is deleted), 2 imported but a check failed. A database with exactly one user keeps that user as the owner; otherwise a new user is created.
- ✅ **Milestone 1: real file** (`TRW3.trwedit`, schema 3.1.4, `beCareful`): 446 nodes with 1,091 revisions, 692 document revisions, 27 labels, 112 cross-reference and 68 appears-in lifetimes, 0 warnings. All 692 revisions' word counts match exactly; live story text is **128,329 words** (TRWEdit3's statistics: 125,640, 2.1% lower; 5 documents differ by more than 5%). Live nodes read back per type match. 328 times were moved, almost all because 293 rows share the timestamp of an early bulk migration (2019-04-26 00:33:18). The source file's SHA-256 was unchanged afterwards.
- **Tests:** `ImportTests` (data, both providers) cover history at original times, cleaning and counting, labels, reference lifetimes, delete and undelete, structure, eleven refusals that write nothing, and content through `IContentProtector`. `ReunionLiterary.Importer.Tests` builds legacy files with the real tables' columns (plain and SQLCipher-encrypted) and covers every B.3 table, the mapping rules above, sanitizing, the report, the CLI, and the opt-in real file. `ReunionLiterary.Html.Tests` covers the pipeline. All 412 run on Windows (one opt-in skip) and in WSL.

**UI layout session.** A planning conversation before Phase 4: page layout for the views, the side panel, navigation between universes and views, Android form factor and responsive rules (W-12).

*UI layout decisions (2026-12-13):*
- **Form factor (W-12):** Android **phones and tablets** both. One responsive UI in the shared library serves every host; no per-host layouts.
- **Breakpoints: three layouts**, chosen by CSS media queries on width (no JavaScript):
  - **Wide (≥ 1024px):** desktop, landscape tablets. Two panes: tree or grid on the left (about 40%), the side panel on the right, with a resizable splitter (width kept for the session).
  - **Medium (600–1023px):** portrait tablets, small windows. The tree or grid takes the full width; the side panel opens as a **drawer** sliding over it from the right when an item is selected, and closes with ✕ or Back.
  - **Narrow (< 600px):** phones in portrait. **One pane at a time:** the list, then the selected item's detail full screen with a ← arrow. View tabs move to a **bottom tab bar** (icon and short label per view; a "More" menu past 5 views); the universe name and Tools stay in a slim top bar.
- **Universe shell:** one **top bar**: the universe name with a ▾ menu (All universes, Universe settings), a **tab per view** in the structure's order (F-110.6), then Search and a Tools menu (F-103). Everything below it is the view.
- **Startup (F-03): always the dashboard.** Its top has a **Continue** button ("Continue: My Saga › Text Library › Scene 2") that returns to the last universe, view and selected item. It's hidden on first run and when that universe is gone or archived.
- **Dashboard (F-02, F-06):** a **card** per universe: name, word count, last edited, and owner and role (from Phase 6). Most recently edited first; it wraps to one column on phones. Above the cards: **New universe** and **Import .trw3**; archived universes behind a "Show archived" toggle (Q-13).
- **Views (F-110.6) share one layout:** the tree or grid, then the side panel for the selected node.
  - **Tree:** the view's top-level create buttons (e.g. "+ Series") sit under the tree. A node whose child rule is `EditButton` (a Scene's Story Text, F-10.4) gets a small ✏ on its **tree row** and a "Write story text" button at the top of the side panel.
  - **TabbedLists:** **horizontal sub-tabs**, one per node type, above the grid (scrolling sideways on phones), with the reference filter (F-23, "Filter: 2 books ▾", a multi-select) at the right end of that row, highlighted while active.
  - **List:** one grid, plus a type column when the view has several types.
- **Side panel:** a header (tag icon, type and name, ⋯ menu), the **Name / Description / Tag** editor with Apply (F-12, F-101), the `EditButton` documents, the `DocumentsPanel` children (F-40: name, ✏ Write, two-click ⌦), and "+ <child type>" buttons for `Nested` children. The ⋯ menu holds the context actions (F-16, F-22) and Delete (two-click, F-100).
- **Empty panel:** a view opens with its **last selected item** selected again (persisted per view, below). With none, or once it's deleted, the panel shows a short "Select an item" hint and the view's create buttons.
- **Unapplied edits:** selecting another node, switching view, or navigating elsewhere in the app **applies** the pending name/description/tag edit automatically, with the usual optimistic check (W-04.6). A conflict keeps the edit in the panel and shows who changed the node. Closing the tab or window with an unapplied edit shows the browser's generic warning (the same `beforeunload` interop as F-43).
- **Moving nodes (F-13):** mouse users drag with pointer events (Phase 0). **Touch devices** get the move buttons (Up, Down, Indent, Outdent, Move into…) as a button row in the side panel, shown by a `(pointer: coarse)` media query; desktop has drag-drop only. Targets that break the structure's child rules are refused while dragging and left out of "Move into…".
- **Routes and URLs** (F-103; the view route was already fixed in A.2):
  - `/` the dashboard; `/universe/{id}` opens the universe's last view (else its first); `/universe/{id}/view/{key}?type={typeKey}&node={nodeId}`, where `type` is the TabbedLists sub-tab and `node` the selection; `/universe/{id}/settings` (Q-14); tools at `/universe/{id}/{tool}` (e.g. `search?q=…`); documents at their own URL (Phase 5, F-42).
  - A refresh or a pasted link restores the view, sub-tab and selection.
- **Back:** selecting a node **replaces** the URL (no history entry), so Back leaves the view rather than stepping through clicks. Switching view, universe or tool **adds** an entry. In the narrow and medium layouts, opening the detail pane or drawer adds an entry, so Android Back returns to the list.
- **State when switching:**
  - **Persisted** in `UserPreferences` (survives restarts, follows the user on the server): `LastUniverseId`, `LastView:{UniverseId}` (view key), `LastSelection:{UniverseId}:{ViewKey}` (node ID), and `BookFilter:{UniverseId}` (F-23).
  - **Session only** (a scoped C# state service, lost on restart): tree expansion, scroll position, the open sub-tab, and the splitter width.
- **Tools** (search, stats, history, time travel, delete log) open in the **same tab or window**, and Back returns to the view; on the web a middle-click still opens a new tab. **Documents** keep F-42: a new tab on the web, a new window in desktop apps, in place on Android (`IDocumentOpener`, confirmed in Phase 5).
- **Document page (Phase 5):** a top row with the title, an owner breadcrumb ("Book WoK › Ch 1 › Scene 2"), Save and History; the formatting toolbar; the editor in a page-width column; a status bar with words (+delta), pages, read time and "Draft saved 14:02" (F-44, F-45). **References and backlinks** (F-50–F-52) sit in a **collapsible right panel** that shrinks to an icon strip; in the medium layout it's a drawer, and on phones a "References" tab next to "Text".
- **Universe settings page (Q-14):** `/universe/{id}/settings`, from the universe name ▾ menu: name and description, tag palette (F-72), `IsProtected` (F-05.4), and Archive (Owner, Q-13); Sharing joins it in Phase 6. Local apps show all of it to the local user.

**Phase 4 — App shell & views.**
- `Host.Web` (temporary single dev user) and `Host.Maui` (Windows, Android, Linux GTK4; or the PhotinoX fallback if the spike chose it).
- Universe dashboard and picker (F-02, F-03, F-06), create universe from a template or another universe's structure, with Advanced settings (F-01, F-110).
- The three view kinds built generically from the structure (F-110.6), with create, edit + Apply, two-click delete, drag-drop and touch move buttons (F-10–F-13, F-20–F-24, F-30, F-100, F-101); tags as inline SVG (F-70, F-71); "⋯" action menus (F-16, F-22).
- **Import .trw3 from the dashboard** (W-07; added 2026-12-13; **server administrators only since Phase 6**, 2026-12-14: the old files belong to one person, so on a server only an administrator sees the button, and `ImportService.ImportAsync` and `ImportJobs.Start` refuse anyone else; local apps and the `reunion` tool run as an administrator): the same `Trw3Importer` as `reunion import`, with a password prompt for encrypted files, the untrusted-file handling of W-07.8 (on the web an upload with a size limit, run as a background job with progress), and the import report shown in the app.
- **Universe settings page** (`/universe/{id}/settings`, Q-14; added 2026-12-13): rename (a universe rename, not a root-node edit: Phase 4 adds `UniverseService` rename, checking `Manager`, and makes `NodeService` refuse edits to the root, as Q-14 decided), description, tag palette (F-72), `IsProtected` (F-05.4: stored and editable now; the read-only behavior of F-05.5 comes with Phase 6), and archive / unarchive (Q-13).

*Phase 4 results (2026-12-13):*
- **Projects:** `ReunionLiterary.UI` (Razor Class Library: pages, components, and the view rules in plain C#), `ReunionLiterary.Host.Web` (Blazor Interactive Server), `ReunionLiterary.Host.Maui` (Windows and Android), `ReunionLiterary.Host.Linux` (MAUI's GTK4 backend, a separate project as in the spike), and `tests/ReunionLiterary.UI.Tests` (model rules on real SQLite universes, services, bUnit components). Apple targets aren't built (nice-to-have).
- **Decisions made while building:**
  - **The view rules are C#, not Razor:** `UniverseModel` is built from the structure rows, every live node and the palette, and answers what each view shows, which create buttons exist, where a node may be dropped (`MoveFor`, `CanMoveInto`), the filter targets and the link kinds. Components only draw it. After each write the model is reloaded from the services (simple and always consistent; fine for universes of a few thousand nodes).
  - **Move rules in the UI** mirror the service: a node may only move to a parent whose child rule shows it the same way (a tree child stays a tree child, a top-level node stays top-level), never into its own subtree, with room under the new parent and `MinChildren` kept at the old one. Under an alphabetical parent a drop means "into". Up and Down at the top level of a TabbedLists view stay within the tab's type.
  - **Tie re-keying (A.6)** is in the data layer: `TreeQuery.Place` returns the key and the tied siblings to re-key; create and move write them in the same transaction, at the same `now`.
  - **Root and rename (Q-14):** `NodeService.EditAsync` refuses the root (`Invalid`); `UniverseService.RenameAsync(universeId, expectedRootRevisionId, name, description)` checks `Manager`, keeps the tag, and reports a conflict like any edit.
  - **Preferences:** `PreferenceService` (per user, last write wins) and `PreferenceKeys` (`LastUniverseId`, `UiTheme`, `LastView:{u}`, `LastSelection:{u}:{view}`, `BookFilter:{u}` as comma-separated node IDs). Deleting a universe removes its four kinds (A.4).
  - **Dashboard cards** (`UniverseService.GetActivityAsync`, from IDs, types and the stored `WordCount`, never content): **manuscript words**, the live documents an export would contain (types whose `ManuscriptRole` is Text, under a live node whose role is Manuscript; not shown when the structure has no Text type), and **words in all documents**. "What's inside" expands the card to the live node count per type, with the type's configured name, plural and color (words too for document types), in the order the views show them. Cards sort by the latest node or document revision.
  - **Links (F-24):** reference rules that name both a source and a target type become link sections in the side panel and the ⋯ menu ("Appears in" from a person, "Features" from a book, tabbed by type). Open-ended rules (cross-references) are the references panel of the document page (Phase 5). `ReferenceService.GetOfTypeAsync` feeds the book filter (F-23).
  - **Import from the app:** `InputFile` on every host (it works in BlazorWebView too), copied into a new temp folder under a fixed name, `Trw3Importer.NeedsPassword` asks for a password only when needed, and `ImportJobs` runs the import in its own service scope **as the user who started it** (`JobUser`), then deletes the folder. Progress is a running/succeeded/failed card on the dashboard with the report; the importer has no progress callback yet. Size limit: 512 MB (`Reunion:MaxImportBytes` on the web).
  - **Startup:** `AppStartup` runs registered `StartupStep`s once (migrations, templates, the user); `MainLayout` shows "Loading…" until then, so the local apps never block their window. Local apps take the database's oldest user as the local user, or create one (`LocalUsers`, shared with `reunion import`).
  - **Layouts:** CSS media queries draw the three layouts; `RadzenMediaQuery` tells C# which one is showing, so selecting in the medium and narrow layouts replaces the URL with the new selection and then adds an `open=true` entry (Back closes the detail onto that selection; ✕ and ← call `history.back`, one line of interop). Wide uses `RadzenSplitter` (40 / 60). The tree draws its own selection (Radzen's follows clicks, not the URL).
  - **Unapplied edits:** `NodeEditor` holds the pending Name / Description / Tag edit; selecting, creating, moving and leaving apply it first (`NavigationLock`, which also gives the browser's leave warning). On a conflict the edit is kept and rebased on the current revision, with who changed it and when; Apply again replaces their change.
  - **Not prerendered:** the web host renders interactively only, so pages read the database once and the navigation lock works from the start.
  - **Web host until Phase 6** *(superseded: PostgreSQL is now the real server with accounts; SQLite stays the development mode, see Phase 6 as built)*: one development user (`Reunion:DevUserId`, a server admin); SQLite by default (`%LOCALAPPDATA%\ReunionLiterary\web-dev.db`) or PostgreSQL (`Reunion:Database = Postgres` and `ConnectionStrings:Reunion`); it **stops at startup if asked to listen on anything but loopback**, and `AllowedHosts` is the loopback names. SignalR's message limit is 2 MB (Phase 0 finding).
  - **Local data folders:** Windows `%LOCALAPPDATA%\Reunion Literary\net.reunionliterary.editor\Data\reunion.db` (the manifest's publisher name), Android the app's files, Linux `~/.local/share/net.reunionliterary.editor/reunion.db` (the GTK4 backend doesn't implement `FileSystem.AppDataDirectory`).
  - **Document buttons** (✏, "Write story text", ✏ Write) were shown and said the editor comes in the next version. *(Built in Phase 5.)*
- **Not built, by plan:** the rest of the Tools menu in the top bar (everything planned for Phase 7 is built: Search, F-60, and Tools › Delete log, F-91, View as of a date, F-108, Historical document library, F-92, and Drafts, F-90). *(Sharing and owner/role on cards were built in Phase 6.)* *(Document opening and F-54 were built in Phase 5.)*
- **CI:** Windows installs `maui-android` and `maui-windows` and builds everything; Linux builds `ReunionLiterary.Linux.slnf` (everything but the MAUI project, so the GTK4 host is built there).
- **Checked:** in Chromium (the web host): create a universe, create and nest nodes, auto-apply on selection, drag-drop in the tree and the grids, links and the book filter, two-click delete, rename and settings, Continue, and the medium and narrow layouts with Back. MAUI Windows started, migrated its database and showed its window; the Linux app ran in WSLg and created its database. ⏳ Still to check by hand: Android on the emulator or a phone (touch move buttons), drag-drop in WebView2 and WebKitGTK with the real app, and the Linux VM.
- **Review (2026-12-13):** an adversarial review found 14 issues (two reproduced). ✅ All fixed the same day:
  - **Imports locked the local apps** (reproduced): SQLite has one writer and an import is one transaction, so every UI write (even saving "last view") waited 30 s and then failed. **Fix:** pages write through `UiWrites`, which refuses with "An import is running…" while an import holds a single-writer database (`ImportOptions.PauseWritesDuringImports`, set for SQLite on every host), turns `SQLITE_BUSY`/`LOCKED` into a message, and makes preference writes best-effort. Local apps wait at most 5 s for a lock held by another program (`reunion import`). A second import waits for the first.
  - **Host filtering depended on the working directory** (reproduced): `AllowedHosts` came from `appsettings.json` in the current folder. **Fix:** the content root is the app's folder, and middleware refuses, from the first request, any request whose remote address isn't loopback or whose `Host` header doesn't name this computer (DNS rebinding). The startup check now also stops when the server doesn't report its addresses.
  - **A deleted book stayed in the filter**, hiding everything: the filter keeps only targets the view still offers (`UniverseModel.LiveFilter`), cleans the preference, and reloads per view.
  - **Lost edits:** an edit to a node deleted elsewhere now gives a notice (and the click goes on) instead of vanishing; a refused delete keeps the pending edit (the selection goes only once a delete worked, also when an ancestor is deleted); applies run one at a time, and text typed during a save is kept and applied after it.
  - **Uploads:** the upload folder is tracked from the start and deleted on any failure, cancel or page leave; `ImportJobs` deletes only `reunion-upload-*` folders directly in the temp folder (and `Start` refuses other files); folders older than a day are swept at startup.
  - **Alphabetical parents:** children are shown manual first, then alphabetical by name; a drop next to an alphabetical sibling under the same parent is no move (Up/Down off), under another parent it means "into". Up and Down step over nodes the filter hides.
  - **✕ after a deep link** with `open=true` replaces the URL instead of going Back out of the app.
  - **Access before state:** a stale or deleted revision is reported only after the access check (`NodeService` edit, move, delete; `UniverseService.RenameAsync`), so someone without access learns nothing about it.
  - **One local user rule:** `reunion import` now uses the oldest user too (it created a new user when a database had several).
  - `MoveAsync`'s summary now says that tied siblings get revisions too (A.6).
  - **Tests added:** `ViewPageTests` (bUnit on a real database: leaving applies the edit, a node deleted elsewhere, a conflict kept and re-applied, a refused delete, the cleaned filter), writes during an import and under a foreign lock, upload folder safety and sweeping, alphabetical moves, filtered neighbours, the request check, access before state, and the CLI's user with several users.
- **Tests:** 67 UI tests; with the rest, 504 (one opt-in skip) on Windows and in WSL.
- **First use (2026-12-14):** feedback from trying the app, ✅ done:
  - **Themes (F-72, the per-user UI theme):** Light, Dark, Solarized light and Solarized dark, picked at the foot of the dashboard and stored as the `UiTheme` preference. **Solarized light is the default**, as TRWEdit3 used its background. `MainLayout` puts the theme's class on the page and draws the stylesheets: Radzen's `material-base.css` and `material-dark-base.css` (the unused one disabled, so switching needs no reload), then `reunion.css`, whose `--rl-*` colors (and, for Solarized, Radzen's `--rz-*` colors) are set per theme. The hosts' pages no longer link stylesheets themselves. Node-type colors stay as configured in every theme.
  - **Where the data is:** the dashboard's foot shows the database: the SQLite file's full path, or the PostgreSQL database and host (`DatabaseLocation`, registered by each host; never a password).
  - **Dashboard cards** show manuscript words and words in all documents, and expand to node counts per type (see above).
  - **Blank tags:** the default tag (a circle in palette slot 0, white) looked like a radio button beside every row. Lists now leave it out and keep its space; the tag picker still shows it. The documents panel shows a document icon, and a document's name opens it.
  - **"Show archived"** and its checkbox wrap as one.
  - **Tests:** 69 UI tests; with the rest, 506 (one opt-in skip) on Windows and in WSL (PostgreSQL skipped: Docker wasn't running).

**Phase 5 — Documents.**
- Each document at its own URL, opened through `IDocumentOpener` (decide its behavior per host here, F-42).
- Editor (F-41), explicit save with the optimistic check, draft autosave and conflict screen (F-43, F-44, W-04), live word count (F-45).
- Planning documents and story text (F-14, F-40), history, diff and version labels (F-47), references, backlinks, auto-suggest, and referencing-documents list (F-50–F-54), quick add and quick open (F-25, F-48).

*Phase 5 results (2026-12-14):*
- **Built:** a document at `/universe/{id}/document/{nodeId}` (F-42) and its history at `…/history?revision={id}` (F-47); the editor, explicit save, draft autosave, conflict screen and live counts (F-41, F-43–F-45, W-04); references, backlinks, Auto and "Find documents that reference this" (F-50–F-54); Quick open and Quick add (F-48, F-25). The Phase 4 document buttons now open the page.
- **Opening documents (F-42, decided):** `IDocumentOpener` with `OpensInNewTab` and `OpenAsync`, and `DocumentLink` draws every "open this document" control from it. **Web:** a real `<a target="_blank">` (a pop-up blocker refuses `window.open` called from the server). **Windows, Android, Linux:** in place; Back returns to the list. The MAUI hosts use the default `InPlaceDocumentOpener`; only `Host.Web` registers `NewTabDocumentOpener`. ⏳ **Deferred:** a separate window on desktop (MAUI `OpenWindow` with its own `BlazorWebView` start path), because two windows share one SQLite file and one `UiWrites` pause flag, which needs its own check. F-42.2/F-42.3 (focus an already-open document) stay optional.
- **Editor (F-41):** `RadzenHtmlEditor` (Radzen is already the component library; no JavaScript of ours). **Toolbar (F-41.2, decided):** Undo, Redo, text style (paragraph and headings), Bold, Italic, Underline, Strikethrough, Subscript, Superscript, four alignments, bullet and numbered lists, Indent, Outdent, Link, Remove link, Remove styling. No images, fonts, colors or source view: the manuscript export (F-17) only needs paragraphs and basic inline formatting. Pasted HTML goes through `IHtmlCleaner` before it enters the editor (F-41.3), and saves are cleaned by the data layer as before. On Blazor Server the editor sends the whole text on each change, and SignalR's limit is 2 MB, so **documents are limited to 500,000 characters of HTML** (`DocumentMetrics.MaxHtmlLength`): `DocumentService` refuses a longer save or draft with `Invalid`, and the page says so instead of failing.
- **Saving (F-43, W-04):** Save (and **Ctrl+S**, also while the editor has the focus) writes a new revision checked against the revision the text started from. "Changed" ignores whitespace and case (`DocumentMetrics.SameContent`, F-43.3). After a save, the editor's own HTML is the comparison, whatever the cleaner made of it. Leaving the page (a link, Back) first puts unsent text in the draft, and the browser's own leave warning is only for text the draft doesn't hold yet; this replaces F-43.2's "Save before quitting?", because the draft keeps the text either way.
- **Drafts (F-44, decided):** instead of "every minute" (F-44.1), unsaved text goes to the draft **3 seconds after typing pauses, and every 20 seconds of steady typing**; the status bar shows "Draft saved 14:02". The timings are `EditorTimings` (tests use short ones). Opening a document with a draft that differs asks to load it or use the saved version (F-44.2); one that matches is dropped quietly. A loaded draft keeps its **base revision**, so saving after someone else's save is a conflict, not a silent overwrite.
- **Conflict (W-04.5):** the user's text is written to their draft first; then the page names who saved a newer version and when, and shows their version beside a diff of what the user changed (green added, red removed). Buttons: **Keep editing**, **Save mine over theirs** (two clicks; theirs stays in History), **Take theirs** (two clicks; the draft is dropped).
- **Status bar (F-45):** words with the change since opening, pages (`Words per page`, default 350) and read time (`Words per minute`, default 357), refreshed every second from `WordCounter`. Read time reads "< 1 Minute", "N Minutes", "H Hours M Minutes" or "> 1 day. You really should split up this document" (`DocumentMetrics`).
- **History (F-47):** a list of revisions (`DocumentService.GetRevisionsAsync` returns them without their content), newest first, with Saved, Words, Pages, By, Version and Changes. The **Changes bar** and the **Change from Previous** tab come from `RevisionDiff`, a word-level diff by **DiffPlex** (MIT) of the plain texts, shown as encoded `<ins>`/`<del>`. The bars of the newest 30 revisions are worked out in the background and the older ones when selected, so a long history opens at once. The version label saves on blur or Enter and clears when emptied. **Restore this version** was added in Phase 7 (F-47.5).
- **References (F-50–F-53):** `ReferencesPanel`. A document's reference type is the one with a rule to any type (`UniverseModel.DocumentReferenceType`: Classic's `crossReference`); a structure without one says documents can't reference anything. The picker (`NodePicker`, up to 25 matches, "No results found" in red, "Showing first N of M") excludes the document and the root, and what is already referenced (F-51.2). **Auto (F-53, decided):** a name is suggested when **any of its significant words** appears in the text (a full match first, then by matched words), where significant means not in the bundled common-words list (`CommonWords.txt`, ~280 words; a test loads it, F-53.3) and not a possessive `'s`; documents still carrying their type's generic name ("Story Text", "New Document") are left out, since they would match nearly any text. Tabs group the suggestions by type; the checked ones are added together. The panel is a **collapsible right panel** on wide screens, a **drawer** on medium and a **References tab** on phones.
- **Find documents that reference this (F-54):** an item in the ⋯ menu of the side panel opens a list of the referencing documents, each a `DocumentLink` (F-54.2's gap is closed).
- **Quick open and Quick add:** in the top bar and on **Ctrl+K** and **Ctrl+Shift+K** (F1 and F2 are the browser's, F-102). Quick open searches `UniverseModel.Documents()` by display name, "Series Stormlight - Outline" (F-48.2), with every typed word required, case ignored, names that start with the text first, 10 shown with the total. On the web, picking shows an "Open document" link to click (the new tab needs a real click); elsewhere it opens at once. Quick add (F-25) is a modal rather than a separate window, with the type, name, description, tag picker and a live preview; it **refuses a duplicate name within the type, ignoring case, in the dialog only** (`UniverseModel.HasTopLevelName`): the service doesn't enforce it, and Phase 6 may. A success notifies every open list through `SessionState.UniverseChanged`.
- **Shortcuts and the "no JavaScript files" rule:** shortcuts use **Toolbelt.Blazor.HotKeys2** (MIT), a NuGet component that ships its own small script; none of ours is added, and the rule stands (the only interop of ours is `history.back`). If the script isn't there (a test, a host that blocks it), the page works without shortcuts.
- **Layout:** the document page and the history page use the three layouts (wide, medium, narrow). Found by looking at the pages in a browser and fixed: the history list ran under the detail pane (its column is now as wide as its table needs, up to half), and the phone's Text/References tabs were 190 px tall.
- **Tree follow-ups (2026-12-14):** a row that becomes the selected one (a breadcrumb or link opens the list with it selected) **scrolls itself into view** by taking the focus (`TreeRow`; the browser scrolls a focused element into view, so there is no script of ours). The tree is also made explicitly a left-aligned block with full-width rows (`.rl-tree .rz-tree`, `.rz-treenode-label` in `reunion.css`), because Radzen's inline-block tree and the row's `width: 100%` inside a shrink-wrapped label are measured differently by WebKitGTK and WebView2. **Misaligned rows in a narrow window (found from a Linux screenshot, reproduced in Chromium):** Radzen's expander column is a flex item that shrinks with the row's overflow, in proportion to its size, so in a row with a long name or description it came out narrower than in the others and each row's handle, tag and name sat a few pixels apart. The expander now keeps its width (`.rl-tree .rz-tree-toggler { flex: none }`) and only the label, whose description is cut with "…", gives way. ⏳ The result hasn't been seen on the Linux app itself.
- **Review follow-ups (2026-12-14):** an adversarial review of the Phase 5 commit found the following; all are fixed and have tests (each new test was checked to fail without its fix).
  - **Edits that only changed case or a space couldn't be saved** and the draft was dropped ("john" → "John", "alot" → "a lot"). "Changed" now counts case and whether there is whitespace, not how much (F-43.3 above).
  - **Ctrl+S didn't redraw the page** (the HotKeys callback isn't an event), so the status, the Save button and a conflict stayed as they were: the shortcut calls `SaveNowAsync`, which redraws.
  - **A double-click or held Ctrl+S saved twice**: the save checks again, inside the gate, that there is still something to save.
  - **A failed background tick** ended the draft timer for good; now the message "Something unexpected went wrong" shows in the status bar, the timer goes on, and the message clears when a tick succeeds. The conflict screen's reads are guarded the same way.
  - **Text typed in the last seconds was lost when the page closed** (no leave warning on the local hosts): `DisposeAsync` writes it to the draft once, briefly and best effort.
  - **An import could trap the user on the page** (writes pause, so neither Save nor the draft works): leaving is refused once with an explanation, and going again leaves.
  - **Diffs run on a worker thread** (`RevisionDiff.BetweenAsync`), in the conflict screen and the history page. The time still grows with the square of the text when the versions hardly match (about 2 s for two different 40,000-word texts; the 500,000-character cap makes about 8 s the worst), but the page no longer freezes. A "too different to show" limit was not added.
  - **Smaller:** Quick add that creates the item but fails to set its description or tag still tells the lists and says what is missing; the document page and the references panel follow `UniverseChanged` and a renamed universe model; the first revision's Changes bar is computed; a draft that is only an older revision it started from is dropped instead of showing old text as current; a draft is not discarded while another document is loading; unticking a suggestion while adding doesn't break the loop; a type badge on a dark color has white text; the dialog and drawer scrims are `--rl-scrim` variables.
  - **Not done:** access-denied tests for `GetRevisionAsync` and `GetRevisionsAsync` (they check access as a Viewer; no test names it), and a test for the Quick add partial failure (it needs a write that fails after another succeeded).
- **New packages:** `DiffPlex` 1.9.0 and `Toolbelt.Blazor.HotKeys2` 6.2.1 (central versions in `Directory.Packages.props`).
- **Tests:** `DocumentMetricsTests`, `ReferenceSuggesterTests` (Core); revision list, missing revision and over-long saves (Data); `DocumentModelTests` and `RevisionDiffTests`, `DocumentPageTests` (open, refuse a non-document, save, whitespace-only changes, over-long text, draft after a pause, live count, draft offer, saved version, conflict with keep / save over / take theirs, rename, breadcrumb) and `DocumentComponentTests` (Quick add and open, Auto, add and remove references, backlinks, history rows, diff, labels) (UI). **608 tests (one opt-in skip) passed on Windows and in WSL**, 130 of them UI tests (this includes the tree and review follow-ups below); the Data tests ran on both SQLite and PostgreSQL.
- **Checked in Chromium (the web host):** create a universe, add a Person with Quick add, create a planning document and open it, type, see the draft saved and the count change, Auto suggest and add the reference, Ctrl+S, save a second revision, History with the Changes bar, the diff and a version label, Quick open with Ctrl+K, and the narrow (phone) layout. ⏳ **Not checked by hand:** the conflict screen between two real browsers (covered by bUnit), Android, the Linux VM, and the editor's behavior in WebView2 and WebKitGTK (paste from Word, the toolbar, Ctrl+S inside the editor).
- **Milestone 2:** the local Windows app opens documents in place, saves, drafts and shows history, but ⏳ it hasn't been used for real writing yet; that is the check that closes the milestone.

**Phase 6 — Accounts & sharing.**
- Everything in W-01–W-03 and A.11: Identity with passkeys, first-run setup token, invites, groups, grants, `UniverseAccess` recompute, RLS policies and roles, admin tools, audited self-grant.
- Presence and live updates (W-05) and immediate revocation (W-03.8).
- The access service's query form (W-03.10) and the answer to Q-12 (how admins see universe names).
- Concurrency tests with two real users on PostgreSQL: the per-universe write lock (A.1) under load, and that a Viewer can't take it.
- Protected universes and release channels (F-05), since they matter as soon as real data meets test builds.

**Phase 6 as built** *(2026-12-14)*
- **Decisions**
  - **D1, where the access tables live.** `Groups`, `GroupMemberships`, `UniverseGrants`, `UniverseAccess`, `Invites` and `ServerSettings` are in the **PostgreSQL model only** (`AccessModel.Configure`, called from `PostgresReunionDbContext`); the base context has no `DbSet` for them and the services use `db.Set<T>()`. SQLite (the local apps and the development web host) keeps `AllowAllUniverseAccess` and one user. A server is PostgreSQL plus `AddReunionServerAccess()`.
  - **D2, admin label (Q-12).** `Universes.AdminLabel`, in both providers' migrations; see Q-12.
  - **D3, Identity is a separate context.** `ReunionIdentityDbContext` lives in the new `ReunionLiterary.Server` project with its own migrations and history table (`__IdentityMigrationsHistory`) in the same database, so the data project stays free of ASP.NET. `ReunionIdentityUser` (a `Guid` key equal to `Users.Id`) adds `DisplayName`, `IsAdmin` and `CreatedAt`; the sign-in cookie carries the `Admin` role claim and a `display_name` claim. The `Users` row and the account are made one after the other and the first is undone by hand if the second fails (two contexts, no shared transaction).
  - **D4, the `UniverseAccess` recompute is SQL.** `SECURITY DEFINER` functions (`reunion_recompute_universe`, `_universes`, `_group`, `_everyone`, `_user`) rebuild the rows in the same transaction as the change; `AccessRules` (Core) is the oracle that tests compare the SQL with (`SharingConcurrencyTests` does so after 50 concurrent changes). Who may change what is enforced by the source tables' own policies (a grant needs Manager, a membership a group admin or an administrator).
  - **D5, how row-level security applies to the app.** The app connects as the database owner and runs `SET ROLE reunion_app` on every connection except a migration's (`ReunionDbContext.RunAsSchemaOwner`); the `RowLevelSecurity` migration creates the role and grants the owner membership in it. `PostgresRowSecurity.VerifyEnforcedAsync` runs at startup and **stops the server** if the connection would bypass the policies (superuser or `BYPASSRLS`) or the policies are off. No `FORCE ROW LEVEL SECURITY`: it would also filter the definer functions. The Identity context connects as the owner, because the Identity tables have no policies.
  - **D6, system context.** Flows with no signed-in user (redeeming an invite, first-run setup, the built-in template refresh, `UserService.EnsureAsync`) use `OpenSystemAsync` (session user `Guid.Empty`, administrator): "the app vouches". A signed-out circuit is `Guid.Empty` and not an administrator, so it reads nothing.
  - **D7, invites.** The token is shown once as a link (`/invite/<token>`) and stored as a SHA-256 hash. `ClaimAsync` uses the invite up atomically (only one of two concurrent redeemers wins) and sets `UsedAt`; `CompleteInviteAsync` sets `UsedBy` once the `Users` row exists; a failed sign-up `ReleaseAsync`es the invite so a mistyped password doesn't burn it. A password-reset link is the same row with `Kind = PasswordReset`.
  - **D8, sign-in.** Password sign-in (ASP.NET Core Identity, at least 10 characters, locks out for five minutes after eight wrong tries). The pages (`/login`, `/setup`, `/invite/<token>`, `/reset/<token>`) are static-rendered forms in `Host.Web` (`[ExcludeFromInteractiveRouting]`), so they need no script. The first run prints a setup token to the log; it is kept in memory, compared in constant time, and retired once an administrator exists. The web host fails closed: a fallback authorization policy requires a signed-in account for everything but the sign-in pages and static assets; each circuit re-checks its account every minute (`ReunionAuthenticationStateProvider`: disabled, deleted, reset or demoted accounts end their sessions). Sign-out is a POST to `/logout`.
  - **D9, ⏳ deferred, with reasons.** **Passkeys** (W-01.1) need the browser's WebAuthn API, which means a small script of ours, against the "no JavaScript files" rule; they also need HTTPS. **External sign-in (OIDC, W-01.3)** is optional and off by default. Both go to a follow-up; the Identity schema already includes the passkey table (schema version 3), so neither needs a migration.
- **Review fixes (the adversarial review of Phase 6, 2026-12-14).**
  - **D10, every way an administrator can raise their own access is audited (W-03.6).** After a sharing change recomputes `UniverseAccess`, an administrator whose *own* row went up (their own grant, a group they are in, Everyone, or becoming the owner) must pass the universe's `AdminSelfGrant` capability, and the grant that did it is flagged `IsAdminSelfGrant`. Changes of owner are recorded in the append-only `UniverseOwnerChanges` table (`Universes` isn't versioned), flagged the same way. Joining a group that already has access, as an administrator, is refused (a membership can't carry the flag): grant yourself access from the universe's sharing instead.
  - **D11, locks.** Everything that changes who is in a group, or gives a group its first grant, takes a transaction-scoped advisory lock on the group (`ReunionDbContext.LockAudienceAsync`) before any universe lock; the same for Everyone (sharing with Everyone, adding or removing an account). Order is always: Everyone, then groups by ID, then universes by ID. Without it, a member removed at the same moment as the group's first grant could keep a row for the universe.
  - **D12, removed and disabled accounts.** A removed account keeps its `Users` row but gets `RetiredAt` (a shadow property, PostgreSQL only): the recompute gives it no access (not even from Everyone) and it can't be a new owner or a grant's audience. A password reset never lifts a *disabled* account (only an administrator enables one); disabling, removing or demoting an account expires the reset links made for it and the invites it made. A group administrator's invite counts only for groups they still administer, as plain members, when it is redeemed. `ReleaseAsync` only gives back a claim that was never completed. The last-administrator check counts only enabled administrators and runs one at a time per process.
  - **D13, policies.** UPDATE policies repeat their USING as WITH CHECK, and a trigger (`reunion_guard_versioned`) lets a history row (grant, membership) change only by being closed, or by a grant being marked as a self-grant (never unmarked). Invites a non-administrator inserts must be plain invites. A signed-out circuit (the empty ID, not an administrator) reads no users, settings or templates (`reunion_signed_in()`). A group's name is readable by whoever can see a grant to it, so a Manager's panel names it; the member count and the explainer's group list come from definer functions (a plain member can read only their own membership).
  - **D14, sessions.** The cookie's security stamp is checked every minute, not every 30, and a new circuit is checked against the account two seconds after it starts, so a demoted or disabled account's old cookie doesn't keep an administrator role in a new tab. Presence is joined only after a document has loaded in its universe. Deleting a universe tells the people who had access (`AccessEvents`); a failing listener can't stop the others or undo the commit.
  - **Hosting notes.** `/logout` is a `POST` with the antiforgery token, but `SameSite=Lax` treats sibling hosts on the same registrable domain (a homelab `*.home.example`) as the same site: don't put untrusted sites on sibling names. The cookie is `Secure` only if the request was HTTPS (`SecurePolicy = SameAsRequest`): terminate TLS at the proxy and set `TrustForwardedHeaders`. `TrustForwardedHeaders` believes any client's `X-Forwarded-*`: only enable it when the port is reachable *only* through the proxy. A search's text is in the address (`?q=`, F-103), so a reverse proxy's access log records what people search for: trim query strings from that log if it matters.- **Host configuration (`Reunion` section).** `Database = Postgres` makes the host the real server (no loopback restriction, `AllowedHosts` must be set to the server's names, e.g. `*` behind a trusted proxy). `TrustForwardedHeaders` (off) believes a reverse proxy's `X-Forwarded-*`. `DataProtectionKeysPath` is where the cookie-signing keys persist (default `%LOCALAPPDATA%\ReunionLiterary\keys`; back it up). `InstanceLabel` and `InstanceColor` draw a banner on every page (F-05.6). A non-release build (Beta, Dev) shows "Beta build" or "Dev build" without a label.
- **F-05 as built.** `ReleaseChannels.FromVersion` (Core) turns the build's informational version into Stable, Beta (a SemVer pre-release suffix) or Dev (a Debug build, no version, `0.0.0`, or a `-dev` suffix). `UniverseLoader` makes a protected universe read-only on Beta and Dev until **Unlock for this session** (`SessionState.Unlock`); a Viewer's universe is read-only too. The rule is `UniverseModel.CanWrite`: create buttons, moves and Quick add disappear, the document editor and title are disabled. The services still check (the UI only hides).
- **UI added.** Visibility choice when creating a universe (private by default, your groups, everyone); owner and role on dashboard cards; a **Sharing** section on the universe settings page (Manager and Owner: grants by group, person or everyone, change and remove, admin label, ownership transfer, history); `/groups` (group admins add and remove members and make invite links); `/admin` (accounts: reset link, disable, make or remove administrator, delete, per-user report; invites; every universe's label, owner and sharing; audit log; the `AllowEveryoneSharing` setting) and `/admin/universe/<id>` (sharing and the access explainer, never content); signed-in name and Sign out on the dashboard.
- **Presence and revocation.** `PresenceService` (in memory, one per process) shows "Alice is editing / viewing" on a document; it only informs, the optimistic save is the guard (W-04.1). `AccessEvents` is raised after a commit that lowers someone's access: a circuit looking at that universe is sent home (access gone) or reloads and shows the lower role (W-03.8).
- **Tests.** `AccessRulesTests` and `ReleaseChannelTests` (Core); `SharingTests`, `RowLevelSecurityTests`, `SharingConcurrencyTests` and `ReviewFixTests` run as the server does (an ordinary owner login that drops to `reunion_app`, `AddReunionPostgres(..., enforceRowSecurity: true)`), and `ReviewFixTests` pins each review finding: the audit flags, the audience locks, removed accounts, raw-SQL attacks on the policies, the startup check and `SharingConcurrencyTests` (50 concurrent changes converge on the oracle; a Viewer is refused at once while another session holds the universe lock; a writer queues behind it and then succeeds) (Data, PostgreSQL only); `AccountTests` (Server: setup, invites, concurrent redemption, reset, disable, remove); read-only model and `PresenceService` tests (UI).
- **Checked in Chromium against PostgreSQL:** first-run setup with the logged token, sign-in, a universe created and opened as `reunion_app` under RLS, groups, sharing with a group, the protected-universe banner and unlock, the administration page. ⏳ **Not checked by hand:** two real users at once, the invite flow in a second browser, reverse-proxy cookies over HTTPS.

**Phase 7 — Search, history & recovery.** FTS on both providers (R-12, A.8) and the global search page (F-60), the time-travel view (F-108), delete log (F-91), historical library (F-92), draft manager (F-90), restore version and undelete (W-10).

**Phase 7 as built** *(2026-12-14)*: every piece is built, and each feature's "Built in Phase 7" bullet says how: full-text search and the search page (F-60, A.8), the **Tools** menu next to Search with **Delete log** (F-91, W-10 undelete), **View as of a date** (F-108), **Historical document library** (F-92) and **Drafts** (F-90), and **Restore this version** on the version history page (F-47.5). Decisions worth knowing: the edit timeline includes the moment a link was removed (F-108.2); drafts in the manager are the signed-in user's own only, administrators included (F-90, W-04.2); restoring writes a new revision and rewrites nothing (F-47.5). Times are shown in the viewer's own time zone (F-108, "The viewer's time zone"), saved as the `TimeZone` preference or taken from the browser or device. Everything is read through the same services as the live views, so the permissions and the privacy rules are the same.

**Phase 8 — Template tools.** Advanced settings at creation (F-110.3), admin structure editing (F-111), save a universe as a template, template management.

**Phase 8 progress** *(2026-12-15)*: **complete: data layer, screens, template tools and the acceptance tests are built and tested.**
- ✅ **Schema:** migration `StructureEditing` on both providers (`IsArchived` on `NodeTypeChildRules` and `ReferenceTypeRules`, `Universes.StructureVersion`), and PostgreSQL migration `AdminStructureRead` (administrators read the structure tables, `TagPalette` and `UniverseSettings` of every universe; content stays behind the self-grant).
- ✅ **`StructureService`** (administrators only, no universe access needed; in local apps the local user): `GetAsync` (structure + version), `PlanAsync` (what an edit would archive, with live node and reference counts, for the confirmation), `ApplyAsync` (matches by key, archives what is missing, un-archives what returns, checks the version after the universe lock). The palette and settings are not changed by it (they keep their own editors, F-72). Refused: removing a system type, changing a type's system key, and changing `HasDocument` on a type that already has nodes.
- ✅ **`TemplateService`**: `ListAllAsync`, `GetAsync`, `CreateAsync`, `CreateFromUniverseAsync`, `DuplicateAsync`, `UpdateAsync` (checks `UpdatedAt`), `SetArchivedAsync`; built-ins are read-only and can't be archived.
- ✅ **Archived rules** block new placements, moves into a new parent, undeletes, auto-creates and new references (`UniverseRules`, `ReferenceService`) and the create buttons, drops and link kinds in `UniverseModel`; existing nodes keep the rule's display and ordering.
- ✅ **Structure editor** (`StructureEditor`, with `StructureDraft` in `UI/Model` holding every editing rule in C#): five tabs, **Views** (name, kind, filter by reference type, order), **Types** (names, plural, name of a new one, the view it appears in, color, default tag, has a document, manuscript role, order), **What goes where** (child rules grouped under their parent: how children are shown, order, at least/at most, create automatically, button text), **References** (types with both labels, and which types each may join) and **Tag colors**. It lists the A.12 problems as you edit; the host disables Save while there are any. Decisions: keys are made from the name once ("Family Line" → `familyLine`) and never change, so renaming keeps everything pointing at the part; giving a type a view adds the root's rule that view needs (and taking it out removes that rule again, but never a documents-panel rule); removing a type or reference type removes its rules and any view filter that used it; choosing "Edit button" sets the maximum to 1; system types can't be removed; an untouched draft writes back exactly what it read (sort numbers included).
- ✅ **Template pages** (administrators; in the local apps the one user): **Universe templates** (`/admin/templates`, linked from the dashboard footer) lists every template, built-in or not, archived ones too, with New (a copy of any template; copy **Blank** to start from scratch), Duplicate and Archive. `/admin/templates/{id}` is the editor: name, description, the structure editor, explicit Save (checks `UpdatedAt`, blocked while the structure has problems) and Discard; a built-in template opens read-only with Duplicate.
- ✅ **Tried with a real structure:** a *family history* built only in the editor from Blank (a Family Tree view of family lines → people → children, each person with an automatic Biography behind the Edit button, plus planning documents; a Family Timeline view of periods → events sorted by name, so a year in the name keeps them in order; references Involves, Spouse and Other parent; the timeline filters by Involves). A universe made from it works in the running app, and `FamilyTreeStructureTests` builds the same structure through `StructureDraft` and uses it.
- ✅ **Two settings on every reference type** (decided 2026-12-15): **Direction** (one way: "parent of / child of"; both ways: "married to") and **Lasts** (always: "child of"; for a period: "married 1955–1980"). Both ways means one label, one section on each node, one stored row (so the "Spouse shows twice" problem is gone), rules that match either way round, and no self-links. For a period means optional start and end dates, as **ISO 8601** text (`PartialDate`: `1955`, `1955-06`, `1955-06-12`, then optionally `T14`, `T14:30` or `T14:30:45`; reduced precision, no zone; unknown allowed; start after end refused), and repeats for the same pair when the start differs. Dates are the family's own history, separate from when a row was written (`ValidFrom`), are protected content (A.13), and are edited like any versioned row. Direction can't change once links exist; "for a period" can be turned on any time (existing links have no dates) but off only while no live link exists. Explicit flags rather than guessing from equal labels, so editing a label can never reinterpret stored links. The family structure uses it: Spouse is both ways and for a period; Other parent is one way and always. In the editor: Direction and Lasts choices per reference type; on a node, timed links show a Start and an End and can be added again. **Entry** (`PartialDateInput`, rules in `DateEntry`): a year box, then month, day and time controls that each wait for the one before, so an invalid date can't be made; the day list follows the month and leap years. **ISO 8601 is the one internal representation** (decided 2026-12-15): dates are stored, compared (`PartialDate.IsAfter`, as far as both say) and sorted as ISO text, whatever the UI shows or accepts. Other calendars (see below) would change how a date is shown and typed, never what is stored. Years are 0001–9999 for now (no expanded-year or BCE forms).
- ✅ **Structure page for an existing universe** (`/admin/universe/{id}/structure`, `UniverseStructurePage`; linked from the admin universe page, and from universe settings for the local user): the same structure editor on the universe's live structure, for a server administrator with no access to the universe's content. Save asks `StructureService.PlanAsync` what would be **archived**; if anything, the page lists it with how many nodes (views, types) or links (reference types) each holds and waits for "Archive and save", else it saves at once. It sends the `StructureVersion` it opened at, so a change by someone else is reported ("Someone else changed this universe's structure…") instead of overwritten. A new view, type or reference type never takes the **key of an archived one** (`StructureEditState.ArchivedKeys` → `StructureDraft.ReservedKeys`; a new "Person" after archiving Person gets `person2`), because keys are how edits match parts and the old key would bring the archived type's nodes back. The palette and settings are not part of this page (own editors, F-72).
- ✅ **Removed types** (`/universe/{id}/removed`, Tools menu → "Removed types", shown only when something is removed; `RemovedTypesPage`, rules in `UniverseModel.RemovedNodes`): a type an administrator archived **disappears from the views** (its nodes are no longer listed at the top level or under a parent, and nothing under them is reachable that way) but nothing is deleted. The page lists every node of an archived type that isn't inside another, with everything below it (a node of a live type under a removed one included), in tree order and indented, each marked with its type and "removed". Picking one shows its description, where it was, its documents (its own and its children's) with an Open link, and its links with their labels and dates (read-only for now). Quick Open and search still find documents under removed nodes.
- ✅ **Change a node's type** (`NodeService.ChangeTypeAsync`, A.4 "Change type"; offered on the Removed types page as "Change its type to", choices from `UniverseModel.TypesItCanBecome`): the node keeps its ID, place, text, documents and history; only `Nodes.NodeTypeId` changes (the type is on the node, not on a revision, so older views of it show the new type too) and a new revision marks when. One transaction under the universe lock. Refused unless the new type is live and allowed under the parent (with room), the old type can leave the parent (`MinChildren`), the new type can hold every child the node has, both types have a document or neither does, and every live link still matches a live reference rule of its type (the message names the link type: remove it first). The universe's root can't change type.
- ✅ **Dates on nodes** (decided 2026-12-15): a node type has a **Dates** setting (`NodeTypes.DateMode`: none, a date, or a start and an end; edited in the structure editor). A node revision carries `StartText` and `EndText`: ISO 8601 text as for link periods (`PartialDate`, F-24), protected content (empty stays empty), copied by every new revision, so a type change, move or restore keeps them. Rules in `NodeService.ReviseAsync`: dates may only be named for a type that has them; each is a valid `PartialDate`; a date type has no end; an end needs a start; the start isn't after the end. An edit that names no dates (`NodeEdit.Start/End` null) keeps what the node has. **If a type loses its dates the nodes keep them, hidden**: nothing shows or edits them, and they come back if the setting does. Dates aren't searched. The side panel shows `PartialDateInput` controls for a dated type. A child rule can order **by date** (`ChildOrdering.ByDate`, only for a dated child type): earliest start first by ISO text (`PartialDate.IsAfter`, so 1204 comes before 1204-03), undated last, then by name; like alphabetical order it ignores sort keys and can't be rearranged by hand. The validator refuses by-date ordering of a type without dates (`order-by-date-without-dates`).
- ✅ **Save as template:** the universe page in Administration has a **Save as a template** panel (name, optional description). It copies the structure, tag palette and settings, never content, and opens the new template in the editor.
- ✅ **Adversarial review of Phase 8 (fixes):** an administrator without access to a universe gets the structure editor's counts from the `reunion_structure_usage` function (checks `reunion_is_admin()`, returns counts only; migration `StructureUsage`), so refusals and confirmations work under row-level security. A structure edit that takes a type out of its view is confirmed first and lists the top-level nodes no view would show (`StructurePlan.Unreached`). Change type may also name a new parent (a type and the type it sat under can be removed together), respects the new type's child maximums and minimums, and treats a link type with no rules as allowing any pair, the same as adding a link; links of an archived link type don't block it. Node types, reference types and rules are read after the universe lock. Reordering under an archived rule is allowed. Template saves are a conditional update (two saves from one version: one wins). A point-in-time type keeps a hidden end date on edit. Validation: reachability is a walk from the root, and one new node may auto-create at most 1,000 nodes. `dateMode` is stored as text (numbers still read). The structure and template pages disable the editor while saving and refuse to navigate away from unsaved edits. Not changed, by decision: archived parts can't be restored (the confirmation no longer says they can); a removed link type's last rule leaving it unrestricted; saving a universe as a template copies its settings except the manuscript author name, and a protected universe's template is protected too.
- ✅ **Relationship lists and the History and Politics template (2026-12-15):** on a node's page each relationship section shows its links as a plain list (the other end's name, its type as a colored pill when the section spans several types, and dates), with an **Edit** button that opens the add/remove pane; the section's heading collapses it and, collapsed, says how many of each type ("7 People, 3 Factions"). The list shows the relationship's own period as an accent pill when it has one, otherwise the other node's dates in italics, never both; equal start and end show one date (`PartialDate.Describe`). The add pane has a name search and long lists scroll. Dates show as text with a pencil that opens the year/month/day/time controls (`PartialDateInput`); "End = start" copies the start. The built-in **History and Politics** template was exported from the seeded war universe (a throwaway seeder outside the repo).
- ✅ **Advanced settings (F-110.3):** the New universe panel has an "Advanced settings" checkbox that opens the structure editor on a copy of the chosen template or universe structure. Create is blocked while it has problems. The new universe gets the edited structure; the template is never changed. Phase 8 has nothing left to build.
- ✅ **Phase 8 acceptance test: restructure a TRWEdit3-style universe (recorded 2026-12-15; run and passed in the browser on 2026-12-15, with no code changes needed).** Take a universe made from **TRWEdit3 Classic**, with Events in it, and in the UI only:
  1. In the admin structure editor for that universe, **remove the Event type** (archived; the confirm shows how many events it holds) and **add an "Event Timeline" view** with a **Timeline Event** type (a chronological tree, optionally grouped by period).
  2. The removed events **stay reachable**: a "Removed types" list shows every node of an archived type, opens it, and keeps its documents, links and history.
  3. **Manually move each one onto the timeline** ("Change type to…" Timeline Event, then place it under the timeline); the node keeps its ID, planning documents, links and history.
  4. **Make up an ISO 8601 date (and optionally an end) for each event**, entered with the date controls; the timeline lists them chronologically by that date.
  5. **Every noun-type node can be linked to an event** (people, places, items, factions, concepts: a reference type from Timeline Event to each, shown on both ends) **and documents can be connected to events** (planning documents under an event, and cross-references to and from it).
  Needs, in build order: (a) the **admin structure page for an existing universe** (`StructureService.PlanAsync`/`ApplyAsync`, `StructureVersion` conflict check; already built in the data layer); (b) a **"Removed types" list** of nodes whose type is archived (read-only view of them, with their documents and links); (c) **change a node's type** (a data operation: closes the revision and writes one with the new type, only to a type the new parent's rules allow, copying the content; refused to or from a type with a document unless both have one; recorded in history and the search index); (d) a **date field on node types** (decided 2026-12-15): a type marked "has a date" takes an ISO 8601 start and optional end (`PartialDate`, the `PartialDateInput` controls), stored as protected content (A.13) on the node revision, drawn on the node, and used to order a view chronologically (a view/child-rule ordering "by date"); (e) reference rules for events ↔ every noun type, which the Classic template doesn't have. Until (d) exists, a year typed into the name with alphabetical order is the stand-in used by the family-history structure.
  **Result of the run** (Classic universe with 3 events, 2 people, a planning document under one event; all in the browser): (1) on the structure page, added an "Event Timeline" view, a **Timeline Event** type with "A start and an end" dates, rules Universe → Timeline Event (ordered by date) and Timeline Event → Planning Document (documents panel), a two-way-readable **Involves** link type (reads "involves" / "involved in", for a period) with rules from Timeline Event to person, place, item, faction and concept (the event↔noun rules are made in the editor of the test universe only; the Classic template is unchanged), then removed Event: the confirm said "Type Event holds 3 nodes". (2) Removed types listed the 3 events and, below one, its planning document. (3) "Change its type to" Timeline Event moved all three (the planning document went with its event) and they left the list; typing years 1173, 1174 and 1175-02 reordered the timeline chronologically. (4) On an event, the Involves section offers People, Places, Items, Factions and Concepts; adding two people showed "Involved in" on each person; a document's references panel offered the timeline events and kept a cross-reference to one. Noted, not fixed: the add row of a link with dates is cramped on a narrow window; the year box accepts more than four digits.

**Phase 9 — Exports & statistics.** Manuscript `.docx` (F-17), document exports and clipboard (F-46), per-element and universe statistics (F-18, F-80), daily counts (F-18.2, F-81).

**Phase 9 progress** *(2026-12-15)*: **built and tested; not yet tried by hand in the local apps (Windows, Android, Linux).** Branch `phase9/exports-statistics`.
- ✅ **Statistics (F-18.1, F-80):** `StatisticsCalculator` (Core, pure) adds up stored word counts (R-13), never counts text. `StatisticsService` reads the live nodes and counts at a time (so `?at=` works, F-108) and the A.9 rates, falling back to the defaults. A word is **story text** when its document's type has the `Text` manuscript role, and a **plan** word otherwise. A type is a **story type** when it has a manuscript role or a child rule lets it hold one (Series holds Books); keys and names are never read (A.12). `StatsPage` (`/universe/{id}/stats`, Tools → Statistics; `?node=` for one element, linked from a node's ⋯ menu): cards (story words, pages, read time, all words, documents), the story tree (collapsible, native `<details>`, with words, pages and read time per level), **where the words are** (story text, story plans, and the plans of each other section, by the top-level node the document sits under), a **by type** table (nodes, documents owned, words) and the **assumptions** (typical book, words per page, reading speed). Not ported: the Brandon Sanderson joke.
- ✅ **Manuscript export (F-17):** `ManuscriptBuilder` (Core) walks the subtree of a node whose type has the `Manuscript` role (a `Chapter` role starts a page headed "Chapter N", a `Section` role starts a scene separated by a centered "#", a `Text` role contributes its document), applies **F-17.4** (`ManuscriptTypography`: straight quotes become curly, judged across bold/italic runs, double and non-breaking spaces collapse) and keeps bold, italic and underline. The title page is the title, "by <author>" (the **`ManuscriptAuthorName` setting**, left out when empty; the hard-coded name is gone) and "about N words" (nearest 100 below 10,000 words, else nearest 500). `ManuscriptRenderer` makes the plain text and the styled HTML (inline styles, so a word processor keeps them). `ReunionLiterary.Export` (new project) writes the **`.docx`** with `DocumentFormat.OpenXml` 3.5.1: Courier New 12 pt, double-spaced, half-inch first-line indent, US Letter with one-inch margins, set once in the styles so changing the font in Word changes the book. `ExportService.BuildManuscriptAsync(nodeId, at)` gathers it (one batched read of the documents, `DocumentService.GetManyAsync`); the book's ⋯ menu has **Export manuscript (.docx)** and **Copy manuscript for a word processor** (F-17.5). Decision: **`HtmlToOpenXml` is not used**; documents hold only paragraphs and basic inline formatting (F-41.2), so one small conversion in C# does the job and keeps the output in our hands. **Chapters (decided 2026-12-15):** a chapter with no text yet is left out and takes no number, so the numbering has no gaps; text outside any chapter (an epilogue directly under the book) gets its own page without a heading. Not done: a running header with the author and page number.
- ✅ **Document exports (F-46):** the document page has an **Export** menu on what is in the editor now, saved or not: **save as text** (.txt, UTF-8), **copy as text**, **copy with formatting** (HTML with the plain-text fallback) and **copy as a manuscript** (F-17.4 formatting, `ManuscriptRenderer.ParagraphsToHtml`).
- ✅ **Daily counts (F-81, F-18.2):** `DailyCounts` (Core) replays the stored revisions **once**, in time order, and counts after the last change of each local day, so the cost is the history plus the universe's size per day, not a snapshot per day (this is what the spec feared as "heavy"; no background job is needed at these sizes). `DailyCountsService` reads only IDs, parents, times and word counts. Universe CSV: date, story words, plan words, total words, documents, then a column per node type that ever had a node. Element CSV: a column per child with the story words below it (a deleted child keeps its column with 0; equal names get "(2)"), documents of its own, total. Days are the **viewer's time zone** (`SessionState.TimeZone`). `Csv` quotes per RFC 4180 and **defuses a name starting with `=`, `+`, `-` or `@`** with a leading apostrophe, because a universe is shared and a spreadsheet would run it as a formula. The file starts with a UTF-8 byte-order mark so Excel reads accents. **Export daily counts (CSV)** is on the statistics page (universe and element). **Chart (added after the first pass):** the statistics page has an **Over time** section (`DailyCountsChart`, Radzen charts, no new script). `DailyChart` (Core) decides what is drawn: words and node counts are charted apart (different scales); a total is a step line (flat until the day before the next edit, not a slope across a quiet month); **Added per day** is the change from the day before, net of removals, as columns (words only); more than 400 days are grouped by week (Monday); the series shown at first are the eight heaviest, with check boxes for the rest (a book with forty chapters isn't forty lines). `DailyTable` now says which columns are words or counts and which node type a column counts. Series use a fixed palette, not node-type colors (too pale to draw lines with). Short histories show point markers. The chart's text alternative is a summary line and the CSV button. Not done: a chart of an element's own documents, zooming, and theme-specific axis colors beyond muted text and border lines.
- ✅ **Getting the file to the user (decided 2026-12-15):** `IFileSaver` and `IRichClipboard`. **The web host uses a small maintained script, `UI/wwwroot/export.js`** (two functions: download a stream, copy plain text and HTML to the clipboard), loaded on demand as a module from `_content/ReunionLiterary.UI/`; if it can't load, only export stops working. This is a deliberate exception to "no JavaScript files": the rule exists to keep most code in C#, and neither a download nor a rich clipboard copy can be done without browser script (an HTTP endpoint would avoid the download script but needs per-request user and row-level-security plumbing outside the circuit, and a rich copy still needs script). The bytes are built inside the signed-in circuit, so access checks and RLS apply as for every read. The local apps **save to the user's Downloads folder** (`DownloadsFolderFileSaver`; on Android `AndroidFileSaver`, through the media store, or the share sheet before Android 10; it never replaces a file, and says where it saved), because a download from the app's own web view isn't dependable everywhere. Their clipboard uses the same web-engine API, **which is not yet verified in WebView2, WebKitGTK or Android WebView**; if the engine refuses, the menu says so and the `.docx` still works. Copying needs HTTPS or localhost and permission to use the clipboard.
- ✅ **Tried in a real browser:** the `.docx` download delivered a 2.8 KB blob with the Word content type through `export.js`. A clipboard copy could not be confirmed there: the browser pane denies clipboard-write (the failure message appeared as designed).
- ✅ **Tests:** Core (manuscript structure, typography, rounding, renderers, daily counts, CSV), Export (the file opens as a Word document with the right structure and styles), Data on SQLite and PostgreSQL (statistics, manuscript read as of a time, daily counts), UI (statistics page, export menus with a faked saver and clipboard, file names and the Downloads saver).

**Phase 10 — Packaging & deployment.** Linux release artifacts and the [self-hosting requirements](#self-hosting-requirements-hosted-server) (install script, systemd service, migrations on start, health endpoint, update path), MAUI app packages, universe download (W-08, W-13.1), keyboard shortcuts and help overlay (F-102), responsive polish (W-12).

**Phase 10 plan** *(2026-12-15)*: the work items, order and risks are in [Phase10Plan.md](Phase10Plan.md). Decisions: the Linux server build is **self-contained** `linux-x64` (installer needs only PostgreSQL; .NET fixes arrive with a new release); Windows app ships as an **unpackaged zip** (unsigned, SmartScreen may warn); Linux desktop as **tar.gz** (`.deb`/Flatpak later); universe download goes through `IFileSaver` first (measure with a large universe) and the **search index is rebuilt on first open**; versions are `0.x` by phase until a 1.0 decision. Open: repository visibility (needed only before a public release). License decided 2026-12-18: AGPL-3.0. One-line Proxmox install decided 2026-12-18: each release publishes `proxmox-create.sh`, pinned to that release, which a Proxmox host runs to make an unprivileged Debian 13 container (nesting on), install with `install.sh`, and print the setup token (docs/SelfHosting.md). Revised the same day after the first real run: community-scripts style (Default / Advanced menus in `whiptail`, spinner steps, `var_*` settings without menus), VLAN tag, static IP, DNS server; it waits for the address and for DNS separately, with time limits (a DNS server the container couldn't reach had hung the first version). Review fixes (2026-12-19): the version is checked (format, and that the release's `SHA256SUMS` exists) before anything is made; Ctrl-C or TERM kills the running step and offers removal (only when it was interrupted during create, or later; a failed `pct create` is never removed, since "already exists" may be someone else's container); a "Checking the internet from the container" step uses bash's `/dev/tcp` (the template may lack curl), and downloads and apt get time limits (apt's are left in `/etc/apt/apt.conf.d/80reunion-timeouts` so `install.sh` uses them too); the host itself must reach github.com for the version check; a wrong gateway is told apart by `ping` inside the container where it exists; 0.11.0's variable names (`CTID`, `MEMORY`, …) are refused naming their `var_*`; numbers with leading zeros, unknown `var_mode`/`var_verbose` values and `var_mode=advanced` without a terminal are errors; hostnames may be FQDNs; IDs used on other cluster nodes are refused. Not tried on a real Proxmox host yet.
**Phase 10 progress** *(2026-12-17, branch `phase10/plan`)*:
- ✅ **Update from the Proxmox one-liner** (2026-12-19): run again on the host (or `var_mode=update`), it updates a `reunion`-tagged container with the new release's `deploy/update.sh`; no downgrades (forward-only migrations); optional snapshot. `update.sh` also installs missing packages and the release's service file, restored on rollback.
- ✅ **Server health and settings:** `/healthz`, `/healthz/ready` (database answers); on Linux `/etc/reunion/appsettings.json`, keys under `/var/lib/reunion`, one-line journal logging under systemd (`ServerHosting`).
- ✅ **Install, tried in a Debian 13 container with systemd:** `deploy/install.sh`, `update.sh` (backup first, rollback when the new version isn't ready; keeps the new and previous versions), `backup.sh`, `restore.sh` (who may connect to the database is kept); [SelfHosting.md](SelfHosting.md). Not tried: a real Proxmox LXC, a reverse proxy.
- ✅ **Universe download (W-08, W-13.1):** `UniverseFileService` writes a SQLite file (A.10) from either database, read in one repeatable-read transaction; Manager or higher and the `Download` capability (encrypted universes only; `IsProtected` doesn't block it). The downloader is made the file's oldest user, so the local app signs in as them. No search index in the file: it is built when opened. Button on universe settings.
- ✅ **Shortcuts (F-102):** `Shortcuts` is the one list, used to register and by the help (Ctrl+/, and Tools → Keyboard shortcuts).
- ✅ **Responsive (W-12):** every page fits 375 px and 800 px on an empty universe; fixed the New universe panel on phones, the year box (four digits), and Android drawing under the status bar.
- ✅ **Release builds** (`release.yml`): server, deploy scripts, Linux desktop and CLI (tar.gz), Windows app and CLI (zip), Android APK only when the signing secrets exist. Each publish command was run locally; **the workflow itself has never run**. Fixed on the way: the Linux app quit on `--db`.
- ⏳ **Left:** create the Android keystore (secrets `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, key alias `reunion`); run the workflow once by hand; install on a real LXC; try manuscript export by hand on Windows, Android and Linux (Phase 9; the developer verified clipboard export on 2026-12-17); walk the layouts with real content (dated links, removed types).

**Phase 11 — Agent access (MCP).** Everything in W-14 (Implied Web capabilities): the `/mcp` endpoint, personal access tokens and their page, the server switch and the per-universe request / approval, the tools, the edit-source column (migration on both providers), unwind, purge, limits, and the admin audit view. Depends on W-03, W-04, W-05, W-06 and A.11. Built; see W-14.10.

**Not scheduled yet:** re-uploading an offline universe (W-13.3), which waits for the merge-rules session (W-13.4); comments (W-11, ⏳); additional view kinds (F-110.6, ⏳); encrypted universes (F-112, ⏳), which would come after Phase 6 and Phase 7 because it changes sharing and search. Every phase follows the [A.13 readiness rules](#a13-encryption-readiness-for-f-112) in the meantime.

## Schema Analysis & Recommendations (R-xx)

Analyzed (historical): the original `ReunionEditor.LocalDb` EF Core project, since superseded (its tables are recorded in [Appendix C](#appendix-c--superseded-reunioneditor-schema-for-the-record)), plus how TRWEdit's EF Core "v4" adapter (`TRWEdit.Database/EfCore/*`) maps TRWEdit3 data onto those same tables.

### Design goals (decided)
1. **Point-in-time consistency:** the whole universe, including every parent link, reference, and document, can be examined as of any timestamp, and links are always consistent within that snapshot.
2. **Every node is uniquely addressable** in a single nodes table, regardless of type.
3. **Correct server-side temporal queries** from the start; no in-memory workarounds.
4. **Two deployment modes from one model:** a shared multi-user server and local single-user apps.
5. **Full-text search** in both modes.
6. Node types, parent/child rules, and reference types are **user-configurable data**, not code.
7. **References are snapshottable** (configuration is not: node types, child rules, and reference types always show their *current* settings, even in past snapshots; see Q-02) exactly like nodes and documents: a snapshot at `t` shows the links that existed at `t`.
8. **Offline round trip:** a universe can be downloaded, edited offline in the local app, and re-uploaded (W-13). How offline changes are *merged* is deferred to a future session; the schema only has to make it possible (global IDs, full history, timestamps on everything).
9. **All timestamps are UTC** in storage and on the wire; conversion to local time happens only in the UI (see [Timestamps](#timestamps-utc)).

### How today's schema falls short of those goals
- **Revisions without a separate identity.** Each `DocumentNodes` row is a revision (`Id`) of a logical node (`NodeId`), but `NodeId` is allocated as `MAX+1` *per node type*, so it isn't unique in the table, and lookups by `NodeId` alone can cross types.
- **Links pin revision rows.** `(ParentRowId, ParentNodeId)`, `(NodeArowId, NodeAid)`, and `(DocumentRowId, DocumentId)` point at a specific *revision* of the target. A snapshot at time *t* then shows the child linked to whatever parent revision existed when the **child** was last written, not the parent as it was at *t* (e.g. a renamed parent shows its old name). Pinned rows make snapshots inconsistent rather than consistent.
- **Node and document revisions are coupled one-to-one** even though they change independently: saving text adds a document revision while the node keeps pointing at the first one.
- **"Current revision" is computed in memory** (`GroupBy(NodeId)` after `.ToList()`), a temporary workaround for a NuGet issue.

### Target temporal model (summary; full spec in [Appendix A](#appendix-a--target-schema-specification))
The key rule: **every link references a stable identity (a node ID), never a revision row. Point-in-time consistency comes from resolving every table at the same timestamp `t`.**
Every versioned row carries `ValidFrom` / `ValidTo` (`ValidTo = NULL` means current). A row is visible at `t` when `ValidFrom <= t AND (ValidTo IS NULL OR ValidTo > t)`. A change closes the current row (`ValidTo = now`) and inserts the new one in one transaction.

| Table | Key columns | Notes |
|---|---|---|
| `Universes` | `Id`, `OwnerUserId`, `RootNodeId`, `CreatedFromTemplateId`, `CreatedFromUniverseId`, `CreatedAt`, `CreatedBy` | Scope for everything below (R-03). The universe's name lives on its root node's revisions. Access comes from the owner plus `UniverseGrants` (W-03). In local mode: one implicit user. |
| `NodeTypes` | `Id`, `UniverseId`, `Name`, `PluralName`, `DefaultNewName`, `HasDocument`, `IsSystem`, appearance (`ColorHex`, `Icon`, default tag as the four R-15 columns), `ViewId` (replaces the earlier `Navigator` enum, see `UniverseViews`), `SortOrder`, `ManuscriptRole` | R-07. "Document-bearing" is a capability: Story Text and Planning Document are just node types with `HasDocument = true`. **Not versioned** (Q-02): add `IsArchived` instead of deleting, since historical revisions keep referencing the type. |
| `UniverseViews` | `Id`, `UniverseId`, `Key`, `Name`, `Icon`, `SortOrder`, `Kind` (Tree / TabbedLists / List), `FilterReferenceTypeId`, `IsArchived` | The universe's tabs and the UI each uses (F-110.6). **Not versioned** (Q-02). |
| `NodeTypeChildRules` | `Id`, `ParentNodeTypeId`, `ChildNodeTypeId`, **`MinChildren`**, **`MaxChildren`** (NULL = unlimited), `AutoCreate`, `ChildrenOrdering` (Manual/Alphabetical), **`ChildDisplay`** (Nested / DocumentsPanel / EditButton / Hidden), `CreateLabel`, appearance overrides | Replaces `DocumentChildrenTypes`; unique on `(Parent, Child)`. Scene → Story Text = min 1 / max 1 / auto-create (R-08). |
| `Nodes` | **`Id`** (globally unique), `UniverseId`, `NodeTypeId`, `CreatedAt`, `CreatedBy` | **Identity only, immutable.** One table for all node types (R-01). A node's type never changes. |
| `NodeRevisions` | `Id`, `NodeId` → `Nodes`, **`ParentNodeId` → `Nodes`**, `Name`, `Description`, `TagShape`, `TagFill`, `TagStroke`, `TagBackground` (R-15), `Sort` (string fractional key, R-16), `IsDeleted`, `ValidFrom`, `ValidTo`, `EditedBy` | Metadata history. The parent is a *node ID*, so moves are versioned and a snapshot resolves the parent's revision valid at the same `t` (R-02). Delete = closing the last live revision with a tombstone revision (`IsDeleted = true`) so the delete log has time and author. |
| `DocumentRevisions` | `Id`, `NodeId` → `Nodes`, `Contents` (HTML), `WordCount`, `ValidFrom`, `ValidTo`, `EditedBy` | Content history, **independent of metadata revisions** (R-09, R-13). Only for nodes whose type `HasDocument`. |
| `DocumentVersionTags` | `Id`, `DocumentRevisionId`, `Text`, `ValidFrom`, `ValidTo`, `EditedBy` | Labels attach to an immutable revision row, which is the one place pinning a revision is correct (F-47.2). |
| `ReferenceTypes` | `Id`, `UniverseId`, `Name`, `ForwardLabel`, `ReverseLabel`, allowed source/target node types, appearance | R-05: e.g. "references" / "referenced by", "appears in" / "features". **Not versioned** (Q-02); archive rather than delete. |
| `NodeReferences` | `Id`, `SourceNodeId` → `Nodes`, `TargetNodeId` → `Nodes`, `ReferenceTypeId`, `ValidFrom`, `ValidTo`, `CreatedBy`, `EndedBy` | **Snapshottable** like everything else: each row is one lifetime of a link. Removing a reference closes it (`ValidTo`, `EndedBy`), and re-adding inserts a new row, so a snapshot at `t` returns exactly the links that existed at `t` (goal 7). Unique on `(Source, Target, Type)` where `ValidTo IS NULL`. |
| `Users`, `DocumentAutoSaves`, `UniverseSettings`, `TagPalette`, `UserPreferences` | see [R-10 schema](#r-10-schema-additions) | |

**Why application-managed `ValidFrom`/`ValidTo` rather than database temporal tables:** EF Core's built-in temporal support (`TemporalAsOf`) is **SQL Server-only**, it wouldn't work in local SQLite apps, and system-versioned tables **don't allow writing past timestamps**, which the `.trw3` importer needs to preserve TRWEdit3's history (W-07.5). The same SQL works on SQLite, PostgreSQL, and SQL Server.

**Indexes that make it fast:** partial/filtered unique index `NodeRevisions(NodeId) WHERE ValidTo IS NULL` (exactly one current revision per node; doubles as an optimistic-concurrency guard, R-04); `NodeRevisions(ParentNodeId, ValidTo)`; `NodeRevisions(NodeId, ValidFrom)` for as-of lookups; the same pattern on `DocumentRevisions` and `NodeReferences`; `Nodes(UniverseId, NodeTypeId)`. Partial indexes are supported by SQLite, PostgreSQL, and SQL Server (filtered index).

**ID type (decided by the offline round trip):** **UUIDv7 GUIDs** for every identity (`Nodes`, revisions, references, node types, reference types, universes, users). Rows created offline can't collide with rows created on the server, so a re-upload never has to renumber anything, and UUIDv7 values are time-ordered so they index well. Revision rows need GUIDs too, not just nodes, because offline revisions are uploaded as rows.

### Recommendations

| ID | Recommendation | Effort | Status |
|---|---|---|---|
| R-01 | **Globally unique node identity** in a single `Nodes` table (UUIDv7), separate from revisions; node type is fixed on the identity row. | S | ✅ Decided |
| R-02 | **All links reference node IDs, never revision rows**; consistency comes from resolving parent, references, and content at the same timestamp. | S | ✅ Decided |
| R-03 | **Tenancy & universe scoping**: one install = one server for one household; a single shared database (T1) with **no tenant concept**. `UniverseId` is on every universe-scoped table, **including the content tables** (denormalized so row-level security can filter without joins). Universes have an owner and are shared through grants (W-03). See [Tenancy options](#tenancy-options-r-03). | S | ✅ Decided |
| R-04 | **Attribution & concurrency**: `EditedBy` on every revision row; writes fail if the current revision changed since it was read (enforced by the partial unique index). | S | ✅ Decided |
| R-05 | **`ReferenceTypes` table** plus `ReferenceTypeId` on references; concept↔book links and cross-references become two seeded reference types. | S | ✅ Decided |
| R-06 | *(Merged into R-07: unique `(Parent, Child)` on `NodeTypeChildRules`.)* | — | — |
| R-07 | **Node-type & child-rule configuration** (*not versioned*: snapshots use the current configuration, Q-02): `NodeTypes` gets default appearance (color, icon, default tag), naming (`DefaultNewName`, `PluralName`), `HasDocument`, `ViewId`, `SortOrder`, `ManuscriptRole`, `IsSystem`. `NodeTypeChildRules` gets **`MinChildren` / `MaxChildren`**, `AutoCreate`, ordering, **`ChildDisplay`**, create label, and appearance overrides. **Views** (`UniverseViews`) replace the fixed navigators, and a universe's whole configuration is created from a **template** (F-110, A.12); after creation only server admins edit it (F-111). | S–M | ✅ Decided |
| R-08 | **Story Text is its own node type** with `HasDocument = true`, attached to Scene via a child rule with min 1 / max 1 / auto-create. Planning Document is likewise a document-bearing node type allowed under many parents with no max. | S | ✅ Decided |
| R-09 | **Separate content history**: `DocumentRevisions` keyed by `NodeId` with its own validity, independent of metadata revisions; drop `DocumentId`/`DocumentRowId` from nodes. | S | ✅ Decided |
| R-10 | **New tables for remaining TRWEdit3 data**: `DocumentVersionTags`, `DocumentAutoSaves`, `UniverseSettings`, `TagPalette`, `UserPreferences`, and a minimal `Users`. Detailed in [R-10 schema additions](#r-10-schema-additions). | S | ✅ Decided |
| R-11 | **Correct server-side temporal queries**: `ValidFrom`/`ValidTo` with the indexes above, translated to SQL by EF Core. No client-side grouping. Find and fix the NuGet issue behind the old workaround rather than working around it. | M | ✅ Decided |
| R-12 | **Full-text search in both modes** behind one search abstraction: SQLite **FTS5** locally (with `snippet()`/`highlight()`), PostgreSQL **`tsvector` + GIN** with `ts_headline` on the server (or SQL Server Full-Text if that provider is chosen). **Index every document revision** (revisions are immutable, so each is indexed once at save time) plus node names/descriptions, tagged with `NodeId`, `ValidFrom`/`ValidTo`, and a deleted flag, so one index answers both "latest only" (default: `ValidTo IS NULL` and not deleted) and "all versions" queries (Q-07, F-60.5). Maintain the index in the same transaction as the revision write; scope results by universe and the user's access (W-03, A.11). On PostgreSQL a `tsvector` column on `DocumentRevisions` filled by the app (not a generated column, so encrypted universes can skip it, A.13); on SQLite an external-content FTS5 table over `DocumentRevisions`. | M | ✅ Decided |
| R-13 | **`WordCount` stored on each `DocumentRevision`** (and each autosave) at save time, so statistics are aggregates and there's one word-count algorithm. | S | ✅ Decided |
| R-14 | **Two providers from one EF model**: SQLite for local single-user apps; a server database for the hosted system (**PostgreSQL recommended** for LXC and its FTS). Keep the model provider-neutral (no provider-specific column types, GUID IDs, app-managed temporal columns); put provider-specific pieces (FTS, partial-index SQL) behind interfaces; use **one migrations assembly per provider**, as EF Core requires. | M | ✅ Decided |
| R-15 | **Structured tag columns**: `TagShape`, `TagFill`, `TagStroke`, `TagBackground` (small ints 0–9 referencing `TagPalette` slots for the colors) replace the 4-digit int on `NodeRevisions`; `NodeTypes` gets the same four columns for its default tag. The importer decodes the old int (`fill = d0`, `stroke = d1`, `shape = d2`, `background = d3`). | S | ✅ Decided |
| R-16 | **String fractional sort keys** on `NodeRevisions`, with parent stored as `ParentNodeId` (adjacency list). Built-in hierarchy types were evaluated and rejected for this model; see [R-16 explained](#r-16-sort-keys-explained). | S | ✅ Decided |
| R-17 | ~~Remove TRWEdit3 assumptions from the ReunionEditor project~~ | — | ⚪ Obsolete: that solution is being replaced by a new one; Appendix A has no legacy assumptions, and legacy mapping lives only in the importer (Appendix B) |

### Timestamps (UTC)
- **Rule:** every stored timestamp (`ValidFrom`, `ValidTo`, `CreatedAt`, `SavedAt`, `UpdatedAt`) is UTC; APIs exchange UTC (ISO-8601 with `Z`); the UI converts to the viewer's local time for display only.
- **SQLite (local apps):** SQLite has no datetime type and EF Core stores `DateTime` as text without a time zone. Add a value converter that writes UTC and reads values back as `DateTimeKind.Utc`, and keep a fixed-width format so text ordering equals time ordering (or store Unix milliseconds as `INTEGER`).
- **PostgreSQL (server):** map to `timestamp with time zone`; Npgsql requires `DateTimeKind.Utc` values for it, which enforces the rule.
- **Precision:** timestamps are truncated to microseconds (PostgreSQL's precision) on both providers, so they round-trip exactly.
- **Write times come from the server clock** for online edits. Offline edits use the local device's UTC clock; how clock skew affects merging is for the merge session.
- **"Per day" features use the viewer's time zone:** daily word-count exports (F-18.2, F-81) and "edits on day X" group UTC timestamps by the user's local day, so `UserPreferences` stores the user's IANA time zone (falling back to the browser/OS zone). **As built (Phase 7):** the `TimeZone` preference, the fallback order and how the zone is found are under F-108 ("The viewer's time zone"); every time the UI shows goes through it.
- **Import:** TRWEdit3 wrote `DateTime.UtcNow` (the v4 layer asserts `Kind == Utc`), so imported times are treated as UTC; spot-check a few during import testing.

### R-10 schema additions

| Table | Columns | Versioned? | Features | Notes |
|---|---|---|---|---|
| `Users` | `Id`, `DisplayName`, `CreatedAt` | no | W-01, R-04 | Minimal identity for `EditedBy`/`CreatedBy` columns; sign-in data lives in server-only ASP.NET Core Identity tables (W-01, A.2). Local apps have one local user; mapping a local user to a server account on upload is a merge-session question. |
| `DocumentVersionTags` | `Id`, `DocumentRevisionId`, `Text`, `ValidFrom`, `ValidTo`, `EditedBy` | yes | F-47.2 | Labels attach to an immutable revision row. Versioned so relabeling keeps history. |
| `DocumentAutoSaves` | `Id`, `NodeId` → `Nodes`, `UserId` → `Users`, `BaseDocumentRevisionId`, `Contents`, `WordCount`, `SavedAt` | no (scratch data) | F-44, F-90 | **One draft per user per document** (unique `NodeId, UserId`). `BaseDocumentRevisionId` records which saved revision the draft started from, so the UI can warn "someone saved a newer version since your draft." Deleted when that user saves. |
| `UniverseSettings` | `Id`, `UniverseId`, `Key`, `Value`, `ValidFrom`, `ValidTo`, `EditedBy` | yes | F-05, F-17, F-45, F-80 | Key/value with known keys defined in code: `IsProtected` (false; replaces `BeCarefulWithData`, F-05), `ManuscriptAuthorName`, `WordsPerPage` (350), `WordsPerMinute` (357), `TypicalBookLength` (100,000). Versioned so historical statistics can use the assumptions in force at the time. |
| `TagPalette` | `Id`, `UniverseId`, `Slot` (0–9), `ColorHex`, `Label`, `ValidFrom`, `ValidTo`, `EditedBy` | yes | F-70, F-72 | Shared per universe so tag colors mean the same thing for every collaborator. `Label` is new and optional (e.g. "red = needs revision"). Defaults are the TRWEdit3 palette. |
| `UserPreferences` | `Id`, `UserId`, `Key`, `Value`, `UpdatedAt` | no | F-03, F-23, theme | Known keys: `LastUniverseId`, `TimeZone`, `UiTheme` / color overrides, per-universe book-filter selection (F-23.2), and the last view and selection per universe (UI layout decisions). Not part of a universe, so it isn't included in a universe download. |

Where the remaining TRWEdit3 colors go: concept-type and plot-level colors become `NodeTypes.ColorHex`; reference-category accent/background colors become `ReferenceTypes` appearance (R-07, R-05). Only UI chrome colors are a per-user preference.

### Tenancy options (R-03)
**Decision: T1 with no tenant concept.** The server is self-hosted in a homelab: each household installs its own server, so multiple tenants per install aren't needed. Separation *within* a household (family and friends who mustn't see each other's work) comes from per-universe sharing with users and groups (W-03), enforced by EF Core query filters plus PostgreSQL row-level security (A.11). `Universes.TenantId` is dropped. The options considered:

| Option | How it works | Pros | Cons |
|---|---|---|---|
| **T1 Shared database, tenant column** | All tenants in one database; EF Core global query filters on `TenantId`/`UniverseId`; optionally PostgreSQL **Row-Level Security** as a second guard | Cheapest to run; one migration; cross-tenant admin and reporting are easy | A missed filter leaks data (RLS mitigates); per-tenant backup/restore/delete means filtered dumps; one tenant's load affects others |
| **T2 Schema per tenant** (PostgreSQL schemas) | One database, one schema per tenant, chosen per request | Stronger separation; per-tenant dump with `pg_dump -n` | EF Core model caching per schema is awkward; migrations run once per schema; little benefit over T1 or T3 |
| **T3 Database per tenant** | Same server, one database per tenant; connection string resolved per request from a small catalog database | Strong isolation; trivial per-tenant backup, restore, export, and deletion; can move a tenant to another server | Migrations fan out to every database; connection pooling per database; more operational work as tenants grow |
| **T4 Container (LXC) per tenant** | Full app stack plus database per tenant, provisioned on Proxmox | Strongest isolation; fits the Proxmox deployment; per-tenant versions and resources | Heaviest operations (provisioning, updates, monitoring per tenant); only sensible for a small number of tenants |
| **Hybrid** | T1 for small or free tenants, T3/T4 for large or sensitive ones | Matches cost to need | Two code paths to test |

The local single-user app is effectively T3 with one user.

### R-16 sort keys explained
**What `Sort` is for.** Siblings under the same parent (chapters in a book, scenes in a chapter, items in a manually ordered list) are displayed in `Sort` order. In TRWEdit3, `Sort` is an integer first set to the row's ID, and a drag-drop move **permutes the existing values among all siblings** (`PlotElementVM.UpdateAfterMove`): moving the last of 20 scenes to the top rewrites the `Sort` of all 20.

**Why that's a problem for the new design.**
1. **History noise:** in an append-only model every rewritten sibling gets a new revision. One drag-drop creates 20 revisions, 19 of which say nothing meaningful, and they all show up in history and snapshots.
2. **Concurrent and offline edits collide:** if a user reorders offline while someone on the server adds a scene to the same chapter, both sides have rewritten overlapping rows, so the merge sees conflicts on items nobody actually moved.
3. **Write amplification:** a large chapter or a long concept list rewrites many rows per move.

**The fix: give each item a key that sorts between its neighbors**, so a move writes exactly one revision (the moved item's).

| Approach | Example | Pros | Cons |
|---|---|---|---|
| Integers with gaps | 1000, 2000, 3000; insert between 1000 and 2000 → 1500 | Simple, numeric | Gaps run out after ~10 inserts in the same spot, then siblings must be renumbered (the same problem, just rarer) |
| Decimal/double midpoint | 1.0, 2.0 → 1.5 → 1.25 → … | Simple | A `double` runs out of precision after ~50 inserts at the same spot; decimals grow without a natural limit |
| **String fractional index** (recommended; known as "fractional indexing", similar to Jira's LexoRank) | `"a0"`, `"a1"` → insert between → `"a0V"` | **Never runs out**: there's always a string between two others; plain ordinal string comparison; libraries exist for .NET and JS | Keys grow slowly with repeated inserts in the same spot (occasionally rebalance); needs **ordinal/binary collation** (SQLite's default `BINARY` is fine; PostgreSQL needs `COLLATE "C"` on the column) |

**Built-in hierarchy types (evaluated, not chosen).** SQL Server's `hierarchyid` does exactly this kind of between-two-siblings key generation (`parent.GetDescendant(left, right)`), and PostgreSQL's `ltree` extension stores similar label paths. Neither fits this schema:
1. **They encode the whole path from the root**, not just the position among siblings. Moving a chapter to another book changes the path of the chapter **and every scene, story text, and planning document under it**, so one move rewrites the entire subtree, which is the history-noise and offline-conflict problem again, only bigger.
2. **Not portable:** `hierarchyid` is SQL Server-only (EF Core maps it only for SQL Server), `ltree` is PostgreSQL-only and doesn't generate in-between labels itself, and SQLite (local apps) has neither. R-14 needs SQLite + a server DB.
3. **Their main benefit is fast subtree queries**, which the adjacency list (`ParentNodeId`) gets from `WITH RECURSIVE` common table expressions. All three databases support those, and they work as-of any timestamp by filtering each level on `ValidFrom`/`ValidTo`.

**Decision:** keep the parent as `ParentNodeId` (adjacency list) plus a string fractional key for order among siblings. In effect it's `hierarchyid`'s `GetDescendant` behavior for one level only, implemented in the app so it works on every provider. If subtree reads become a bottleneck later, a derived (non-versioned) path or closure table can be added as a cache without changing the history model.

**Implementation details.**
- `Sort` becomes a string column on `NodeRevisions` (the key is part of the versioned metadata, so snapshots show the order at `t`).
- **Ties:** two offline users can generate the same key for different items in the same spot; order ties by `NodeId` so every client agrees, and a later edit can separate them.
- **Alphabetical lists** (child rules with `ChildrenOrdering = Alphabetical`) ignore `Sort` entirely.
- **Import:** assign keys from TRWEdit3's existing order (e.g. evenly spaced keys).
- **Rebalancing** (rewriting keys that have grown long) is rare and should be an explicit maintenance action, so it doesn't add history noise during normal editing.

### Open questions (Q-xx)

| ID | Question | Related | Answer |
|---|---|---|---|
| Q-01 | Adopt string fractional sort keys (R-16)? | R-16, F-13 | Use built-in DB support if suitable, else fractional keys → **fractional keys** (built-in types encode full paths and aren't portable; see R-16) |
| Q-02 | Should node types, child rules, and reference types be **versioned** too, so a past snapshot shows the configuration in force then (e.g. "Person" before it was renamed "Character"), or do snapshots always use today's configuration? | R-07, R-05, F-108 | **Current configuration only.** Consequences: types are archived instead of deleted; child-count limits are enforced on write only, so historical snapshots may show counts that break a since-tightened rule; the UI should tolerate that |
| Q-03 | Attribution & concurrency (R-04): record `EditedBy` on every row, and reject saves made from an out-of-date copy? Or defer the concurrency part to the merge session? | R-04, W-04, W-06 | **Both now** (R-04 ✅) |
| Q-04 | Import scope (W-07.5): bring over full revision history and deleted items, or current state only? Pending autosaves? | W-07, F-47, F-107 | **Full revision history, deleted items, and cross-references; not autosaves** (see W-07.5) |
| Q-05 | Structured tag columns (R-15), or keep the 4-digit encoded int? | R-15, F-70 | **Structured columns** (R-15 ✅) |
| Q-06 | Expose point-in-time browsing ("view universe as of <date>") as a user feature, or keep it internal for statistics and history? | F-108.3 | **Expose as a secondary, read-only utility** for progress curiosity, past structure, and recovering old ideas (F-108.3) |
| Q-07 | Should full-text search ever cover historical revisions, or only current content? | R-12, F-60 | **UI offers all-versions search, defaulting to latest only** (F-60.5, R-12) |
| Q-08 | Real-time collaborative editing of the same document (W-04), or one editor at a time? Can be deferred to the UI and merge sessions. | W-04, F-41 | **One editor at a time; no real-time co-editing** (see W-04). Real-time co-editing would need a JavaScript CRDT library (Yjs/Automerge) tied into the editor, which doesn't fit a C#/Blazor-first stack |
| Q-09 | Clean up the legacy assumptions in the new project now (R-17)? | R-17 | Obsolete: a brand-new solution replaces ReunionEditor |
| Q-10 | Can server admins read the content of universes that aren't shared with them? | W-03, A.11 | **No, not automatically.** Admins see every universe's metadata (name, owner, sharing) and can change any grant, but reading content requires an **audited self-grant**, enforced by RLS too. (Root on the container can always read the database directly; only encryption could prevent that.) |
| Q-11 | Row-level security in PostgreSQL? | R-03, W-03 | **Yes** (A.11): a backstop against app bugs such as a missed filter or raw SQL, not against a compromised app server |
| Q-12 | How do admins see a universe's **name** (W-03.6, Q-10) when the name lives on the root node's `NodeRevisions`, a content table that RLS hides from admins (A.11) and that F-112 would encrypt? | Q-10, A.11, A.13 | **Decided (Phase 6):** a nullable, non-content `Universes.AdminLabel`, which starts as the universe's name at creation and which only the owner can change (`SharingService.SetAdminLabelAsync`); administrators see only the label, never a name read from content, so encrypted universes can blank it. Options considered: admins see only ID, owner, sharing and dates until they self-grant; or a separate, non-content display label on `Universes` that the owner agrees is visible to admins (and that encrypted universes leave blank) |
| Q-13 | Can a universe be **deleted** or archived? | F-01, F-02, F-107, W-07 | **Both** (decided 2026-12-13). The owner can **archive** a universe and unarchive it (`Universes.ArchivedAt`). **Server admins** can **delete** a universe entirely, the one exception to "never hard-delete" (A.4). PostgreSQL has no secure-delete feature, so deletion isn't a forensic guarantee on either provider |
| Q-14 | Who may **rename** a universe? The name is the root node's name, so renaming edits the root, which F-11.3 says can't be edited. Phase 2 lets any Editor do it through the normal edit. | F-11.3, W-03 | **Manager or Owner**, through the universe settings page (`/universe/{id}/settings`), never from the tree (decided 2026-12-13, UI layout session). The node service refuses edits to the root node; a separate universe rename checks `Manager`. Local apps allow it to the local user |

### Feature ↔ schema notes
- **Covered by the target model:** the plot tree, concept lists, topics, planning documents, story text, revision history, soft delete and delete log (tombstone revisions), the historical library, point-in-time statistics (F-108), concept↔book links and cross-references (R-05).
- **Deferred to future sessions:** offline merge behavior (W-13.4). UI layout was decided before Phase 4 (UI layout decisions). Tenancy (R-03), access control (W-01–W-03) and concurrent editing (W-04 / Q-08) are decided. All other R-xx and Q-xx items are decided.
- **Node types of the TRWEdit3 Classic template** (one of the built-in templates, F-110; full definition in A.9; system types are marked `IsSystem`):

  | Node type | Allowed under | Min/Max | Document? |
  |---|---|---|---|
  | Universe root | — | — | no |
  | Series | Universe (Text Library view) | 0 / ∞ | no |
  | Book | Series | 0 / ∞ | no |
  | Chapter | Book | 0 / ∞ | no |
  | Scene | Chapter | 0 / ∞ | no |
  | **Story Text** | Scene | **1 / 1, auto-create** | yes |
  | Person, Place, Item, Event, Faction, Concept | Universe (Reference Topics view) | 0 / ∞ | no |
  | Topic | Universe (Scratchpad view) | 0 / ∞ | no |
  | **Planning Document** | Series, Book, Chapter, Scene, the six concept types, Topic | 0 / ∞ | yes |

  Seeded reference types: **"references" / "referenced by"** (cross-references, F-50–F-54) and **"appears in" / "features"** (concept↔book, F-23/F-24).

## Implied Web / Multi-user Capabilities (not in TRWEdit3)

These don't exist in the desktop app; they're listed so they can be curated alongside it.

| ID | Capability | Notes | Status |
|---|---|---|---|
| W-01 | User accounts & authentication | **Decided:** ASP.NET Core Identity (password + passkeys), invite-only; optional OIDC/OAuth2 external sign-in, off by default. See details below | ✅ |
| W-02 | Groups & membership | **Decided:** server admins, groups with members and group admins, invite links. See details below | ✅ |
| W-03 | Universe sharing & permissions | **Decided:** owner + grants to users, groups, or everyone; roles None/Viewer/Editor/Manager/Owner; per-user overrides; audited admin self-grant; RLS. See details below | ✅ |
| W-04 | Concurrent editing strategy | **Decided:** one editor at a time; optimistic concurrency + presence + soft lock, no real-time CRDT. See details below | ✅ |
| W-05 | Presence & live updates | "Who's here / who's editing", push tree and list changes (SignalR) | ✅ |
| W-06 | Change attribution | "Edited by" in history, delete log, and autosaves | ✅ |
| W-07 | Import `.trw3` files | **Required** (testing at minimum). See details below. | ✅ |
| W-08 | Universe backup / export | Full download of a universe for portability; same file format as W-13 | ✅ |
| W-09 | Server administration | Users, groups, universe access, audit (see W-02.6, W-03.7); quotas and usage reporting are optional extras | ✅ |
| W-10 | Restore version / undelete | Fills the gaps in F-47.5 and F-91.2 | ✅ |
| W-11 | Comments / review notes | A common collaborative-writing need; optional | ⏳ |
| W-12 | Responsive / mobile layout | Desktop app assumes a ≥1000px window. **Decided:** phones and tablets; three layouts at 600px and 1024px (UI layout decisions) | ✅ |
| W-13 | Offline round trip | Download a universe, edit it in the local app, re-upload. **Wanted.** See details below | ✅ |
| W-14 | Agent access (MCP) | **Decided:** agents examine, search and edit universes on a user's behalf through an MCP endpoint; off by default, per-universe approval by an admin, never above Editor, unwind and purge. Phase 11. See details below | ✅ |

### W-01–W-03 Accounts, groups, and sharing (decided)
Context: the server is installed by an individual in a homelab. The person who installs it manages the data locally, may let family and friends use it, and may need to keep some of them from seeing each other's work. Schema: [A.2 Access control](#access-control-server-only); database enforcement: [A.11](#a11-row-level-security-postgresql).

**W-01 Sign-in**
- W-01.1 **Local accounts are always available:** ASP.NET Core Identity with username/password and **passkeys** (built into the Blazor Web App template since .NET 10). Works with no outside connection.
- W-01.2 **Invite-only:** no open registration. Accounts are created by redeeming an invite (W-02.4).
- W-01.3 **External sign-in is optional and off by default:**
  - A generic **OpenID Connect** provider (`Microsoft.AspNetCore.Authentication.OpenIdConnect`), which works with self-hosted identity providers such as Authentik, Keycloak, Authelia, or Pocket ID, so nothing leaves the network.
  - Public providers (Google, Microsoft, GitHub) for installers who want them. Only the sign-in exchange goes to that provider; universe data never does.
  - An external login can only **link to an invited account** by default. An admin option can allow automatic account creation for anyone from the configured self-hosted provider.
- W-01.4 **Configuration** of external providers is through environment variables / `appsettings` (simple for install scripts) and takes effect on restart; an admin settings page can come later.
- W-01.5 **HTTPS:** password sign-in works over plain HTTP, but passkeys and the browser Clipboard API (F-46) need HTTPS or `localhost`. Document putting the server behind a reverse proxy (Caddy, Nginx Proxy Manager, Traefik) for HTTPS.
- W-01.6 **Local apps have no sign-in:** one implicit local user. Mapping it to a server account on re-upload belongs to W-13.4.

**W-02 Users, groups, and invites**
- W-02.1 **Server admin** role (Identity role). The first admin is created at **first run**: the service prints a one-time setup token to its log, and opening the app with that token creates the admin account.
- W-02.2 **Groups** (e.g. "Family", "Writing club") are named sets of users. A user can belong to several groups. Groups don't own universes; they're audiences universes are shared with (W-03).
- W-02.3 **Group roles:** `Member` or `GroupAdmin` (can manage that group's membership). Server admins can manage every group.
- W-02.4 **Invites:** single-use, expiring links that can pre-assign groups and group roles. Created by server admins (and group admins for their own groups). Shown for copying, so **no email server is required**; SMTP delivery is optional.
- W-02.5 **Password reset** without email: an admin generates a single-use reset link.
- W-02.6 **User removal:** a user's owned universes must be **transferred** to another owner first, so no universe is left without one. Disabling a user (keeping their account and attribution) is the default; deletion is explicit.

**W-03 Universe sharing and permissions**
- W-03.1 **Every universe has exactly one owner** (`Universes.OwnerUserId`); ownership can be transferred.
- W-03.2 **Roles,** lowest to highest: `None` (blocked) < `Viewer` < `Editor` < `Manager` (can change sharing) < `Owner` (delete, transfer). A `Commenter` role can be added if W-11 is built.
- W-03.3 **Grants** give a role to an **audience**: a specific **User**, a **Group** (every current *and future* member), or **Everyone** on the server (including future accounts). Encrypted universes (F-112) allow only User grants.
- W-03.4 **Effective role** (one rule, used by the app and the database):
  1. The owner is always `Owner`.
  2. Otherwise, **a grant to that specific user wins**, even if it's lower than their group or Everyone grants; a user grant of `None` blocks access entirely. This is how an admin restricts one member of a shared group.
  3. Otherwise, the **highest** of the user's group grants and the Everyone grant.
  4. Otherwise, no access.
  - Example: universe shared with Family as Editor → a new family member automatically gets Editor; a user grant "Kid2: Viewer" downgrades just that person. If Kid2 leaves Family, the group-derived access goes away, but the explicit user grant stays until removed.
- W-03.5 **Creating a universe** asks for visibility, defaulting to **Private**: private (no grants); share with one or more of *the creator's* groups, each with a role; or share with everyone on the server with a role (server setting `AllowEveryoneSharing` can disable this); or, once F-112 exists, **Encrypted**, which shows its trade-offs and allows sharing with specific users only. All of it can be changed later on the universe's Sharing page by its Owner or Managers.
- W-03.5a **Global visibility (decided 2026-12-16):** a universe can be made readable by anyone, signed in or not, for demos. It is a fourth audience type, `Global` (grant `AudienceType = 3`, no `AudienceId`, always Viewer). Off by default: an administrator turns on the server setting `AllowGlobalSharing`, which also opens the door itself, so turning it off ends anonymous access at once (circuits re-check every 2 seconds then each minute, with the setting cached for 10 seconds). A visitor who hasn't signed in acts as a built-in **guest account** (`GuestAccount.UserId`, a `Users` row with no sign-in; the host gives its requests the guest principal except on the sign-in pages). The guest only ever gets Global grants: the recompute gives Global's Viewer to every live user, and Everyone's grant to everyone but the guest, so the existing `UniverseAccess` and row-level security rules apply unchanged. Because the guest is every visitor at once, it is read-only whatever the rows say (security review C-1, 2026-12-16): `AccessRules.Effective` and the SQL recompute give it Viewer from a Global grant and nothing else, never ownership, its own grant or a group's (the `GuestReadOnly` migration, `GuestReadOnlySql`, which also recomputed what it had); and the services refuse it as a grant audience, a new owner, a group member or the target of a reset link, and leave it out of the people pickers. The guest can't create a universe, invite, or save preferences (policies and services), and reads only the names of the owners of what it can read. Accounts also read Global universes (as with Everyone, the setting only gates new grants). Written by the `GlobalVisibility` migration (hand-written SQL, `GlobalVisibilitySql`). Not done: rate limiting for anonymous visitors (put a reverse proxy in front), and a per-browser theme for the guest.
- W-03.6 **Server admins and private content (Q-10):** admins see every universe's metadata (name, owner, sharing) and can change any grant or transfer ownership, but **don't see content automatically**. To read a universe, an admin grants themselves access, which is recorded in the grant history (audited self-grant). RLS enforces this too (A.11). Encrypted universes (F-112) don't allow self-grants at all, and allow ownership transfer only to a user who already has access.
- W-03.7 **Admin tools:** a list of every universe with owner and sharing; edit any grant; transfer ownership; an **access explainer** ("Why can Alice see this? Editor, via group Family; overridden by a user grant"); a per-user report of everything they can reach; the grant and membership history as an audit log.
- W-03.8 **Revocation is immediate:** when someone's access drops, their open sessions are notified and their editors close (uses the presence service, W-04.3).
- W-03.9 **Downloads** of a universe (W-08, W-13) copy its entire history, so they require `Manager` or higher. Encrypted universes (F-112) can't be downloaded.
- W-03.10 **Enforcement:** a single access service that every read and write path uses, EF Core global query filters on `UniverseId`, and PostgreSQL row-level security as a backstop (A.11). The local single-user apps have no grants. The access service needs a **query form** as well as a check: "the universes this user can read, with roles", used by universe lists, search (F-60) and admin tools. Phase 2's `IUniverseAccess` only has `EnsureAsync` (check one universe, throw if denied), so its universe list checks universes one at a time; Phase 6 adds the query form and changes `UniverseService.ListAsync` to use it.
- W-03.11 Access-control tables are **server-only** and not included in universe downloads (A.10).

### W-04 Concurrent editing strategy — ✅ Decided
One editor at a time per document, built on what Appendix A already provides. Real-time co-editing (Q-08) is not planned.
- W-04.1 **Optimistic saves:** every save sends the `DocumentRevisions.Id` (or `NodeRevisions.Id` for metadata) it started from. If another save happened in between, the write is rejected (A.4; enforced by the partial unique index, R-04) and the user is told who saved the newer version.
- W-04.2 **Private autosave drafts:** one `DocumentAutoSaves` row per user per document (F-44). When a draft's `BaseDocumentRevisionId` is no longer current, opening it warns that someone saved since.
- W-04.3 **Presence:** show who is viewing or editing a document ("Alice is editing"), and push tree and list changes to other viewers (W-05). Hosted mode only; the local single-user apps skip it.
- W-04.4 **Soft lock (optional):** opening a document that someone else is editing defaults to read-only with an "Edit anyway" action. Advisory only; W-04.1 remains the real guard.
- W-04.5 **Conflict resolution:** a rejected save shows the other user's version next to the user's own using the history diff (F-47); the user merges by hand and saves again. Nothing is lost, because the user's text stays in their autosave draft.
- W-04.6 Applies the same way to metadata edits (F-12, F-101) and moves (F-13): a stale write is rejected and the view refreshes.
- W-04.7 Related: the offline round trip (W-13) has to handle conflicting revisions anyway; its merge rules (W-13.4) can reuse the W-04.5 conflict UI.

### W-13 Offline round trip — ✅ Wanted
- W-13.1 **Download:** export a universe, including its full history, node types, reference types, settings, and palette, as a file the local app opens directly. The natural format is the local app's own SQLite database (same schema, R-14), so "download" is producing a one-universe SQLite file.
- W-13.2 **Edit offline** in the local single-user app; new rows get UUIDv7 IDs and UTC timestamps, so nothing collides with the server.
- W-13.3 **Re-upload:** send the file back and apply the offline revisions to the server universe.
- W-13.4 **Merge behavior is deferred** to a future session: conflicts, user mapping, clock skew, and what happens if the server universe changed meanwhile. The schema supports any approach because every change is an append-only, timestamped, attributed row with a global ID.
- W-13.5 Related: W-07 (the `.trw3` importer is a one-way cousin of re-upload), W-08 (backup uses the same format), R-16 (fractional sort keys reduce reorder conflicts).
- W-13.6 Not available for encrypted universes (F-112.5).

### W-14 Agent access (MCP) — ✅ Decided 2026-12-18
AI agents (Claude Code, Claude Desktop, local models) examine, search and modify a universe on behalf of a user, through a Model Context Protocol endpoint on the hosted server. Not in the local apps. Scheduled as Phase 11.

**W-14.1 Data leaving the network (installer's choice)**
- An agent backed by a cloud model sends what it reads to that model's provider, which the "no data leaves the network" rule otherwise forbids. So agent access is **off by default**, and turning it on (W-14.3) shows a warning saying so. Which agents to use, and whether to expose the server beyond the LAN, is the installer's choice.

**W-14.2 Endpoint and sign-in**
- `/mcp` in `Host.Web` (Streamable HTTP transport), from the C# SDK `ModelContextProtocol.AspNetCore`. PostgreSQL (the real server) only.
- **Personal access tokens:** a user creates them on their own page, names each one, picks an expiry and a role cap (W-14.4), and can revoke them. Shown once, stored as a SHA-256 hash (like invites, D7). The request carries the token as a bearer header.
- An `ICurrentUser` built from the request's token principal (`WebCurrentUser` reads a Blazor circuit, which MCP calls don't have). The guest account (W-03.5a) can never hold a token. Disabling a user, or revoking a token, stops its next call.
- ⏳ **Deferred: OAuth 2.1** (the MCP authorization spec, with dynamic client registration), which claude.ai connectors need. Conflicts with nothing; tokens stay.

**W-14.3 Turning it on**
- Server setting `AllowAgentAccess` (default `false`), changed by a server admin. Off means no agent access anywhere, at once (the same immediacy as `AllowGlobalSharing`).
- With it on, a universe's **Owner or Manager requests** agent access for that universe, and a **server admin approves** it. An admin can revoke it at any time; an Owner or Manager can turn it off without approval (only turning it on needs approval).
- Requests, approvals, revocations and turn-offs are versioned rows, so the history shows when agents were allowed. A new table needs its RLS policy in the same migration (A.11).
- Both switches are checked on every tool call, in one place.

**W-14.4 What an agent can do**
- An agent acts as the token's user with that user's effective role (W-03.4), **capped at Editor**: an agent never has Manager or Owner rights. A token can be capped lower (Viewer). A read-only universe (`UniverseModel.CanWrite`) stays read-only.
- **Tools:** list universes; read trees and items; read documents (current and as-of, F-108); search (F-60); history; create items; edit name, description, dates and tag; move and reorder; add, date and remove links; save documents; label versions; the delete log; soft delete, undelete and restore a version (W-10).
- **Not available** (they need Manager or Owner, or aren't for agents): sharing, ownership, admin tools, structure editing, downloads and exports (W-03.9), imports. An agent can **propose** the structure of a new universe, which only a person creates (W-14.12).
- Every tool calls the existing services, so the write rules (A.4), `IUniverseAccess`, RLS, the search index (A.8) and `IContentProtector` (A.13) apply unchanged. No new SQL over content.
- Agent writes push live updates to open sessions (W-05) like any other write.

**W-14.5 Documents and conflicts**
- A Markdown table carries a column's alignment (`:---`, `:---:`, `---:`) when every cell in the column has it. A restore checked against a revision that is no longer current is a conflict.
- Agents read and write **Markdown** by default and HTML on request. Markdown is converted to HTML (a Markdown NuGet package such as Markdig), and both go through `DocumentHtmlCleaner` and `DocumentMetrics.MaxHtmlLength`.
- An agent save sends the revision it started from and is rejected if someone saved in between (W-04.1).
- An agent save is also **refused while a person has that document open for editing** (presence, W-04.3) and **while a protected universe is locked** (F-05). The agent gets a clear message.
- Agents have no autosave drafts.

**W-14.6 Attribution**
- An **edit-source column** on the revision tables names the token that made the change (NULL for a person). History, the delete log and the version list show "Alice (via agent: *token name*)". A migration on both providers; local apps carry the column but never fill it.
- An admin audit view lists agent activity per universe and per token.

**W-14.7 Unwind and purge**
- **Unwind:** any Editor can undo agent changes back to a chosen time, for the whole universe or for documents only. It reverts **only revisions with an agent source**, by appending new revisions that restore the earlier state (so the unwind is itself audited and reversible). An item a person edited after the agent is skipped and listed for manual review.
- **Purge:** an Owner can permanently delete agent revisions made after a chosen time. Refused for any item a person edited after the agent (the edit builds on agent text). This is the **one exception to append-only history** (A.1, A.4), so it must also clean up the search index (A.8), autosave drafts whose base revision is purged, and leave as-of reads (F-108) consistent. Recorded in the audit view (what was purged, by whom, not the content).
- **Undo keeps linked items** (2026-12-19): unwind doesn't delete an item an agent made (or brought back) while a person's link to it would remain. The item is listed for review, and its document is left alone.

**W-14.8 Limits**
- A rate limit per token (default 60 calls a minute), paged results (default at most 200 items a call) and size caps per call (`DocumentMetrics`). Defaults in code; a server admin can change them in server settings.

**W-14.9 Tests**
- Sharing and RLS tests run as the production setup (`server.AsAppRole`). One test runs every tool and checks each is refused with either switch off, with a revoked or expired token, and as the guest. The role cap, the soft-lock and protection refusals, unwind (including skipped items) and purge each have tests.

**W-14.10 As built (Phase 11, 2026-12-18)**
- **Endpoint:** `ModelContextProtocol.AspNetCore`, stateless Streamable HTTP at `/mcp`, only in server mode (`AddReunionAgents` / `MapReunionAgents`). The `AgentToken` scheme reads `Authorization: Bearer rla_…`; a disabled account or a guest gets 401. The handler resolves services in its own scope so the request's scoped `ICurrentUser` becomes `AgentCurrentUser` (never an admin), and every tool checks that before running.
- **Tools:** `list_universes`, `get_structure`, `get_tree`, `get_item`, `read_document` (markdown, html or text), `search`, `get_history`, `create_item`, `edit_item`, `move_item`, `save_document` (markdown or html, optimistic check on `expectedRevisionId`), `delete_item`, `undelete_item`, `restore_document_version`, and since W-14.11 `list_links`, `add_link`, `edit_link_period`, `remove_link`, `label_version`, `remove_version_label`, `list_deleted`. Markdown is Markdig in (raw HTML off except `<sub>`, `<sup>`, `<u>`, `<br>`; only `~~strike~~` among the extensions) and our own writer out (`DocumentMarkdown.FromHtml`, which escapes anything in literal text that Markdown would read as formatting); saved HTML still goes through `IHtmlCleaner`. A Markdown save is **refused** when the revision the agent read doesn't survive the round trip (alignment, colour, fonts, colspan, image sizes, tables without a header row): the agent is told to read and save as HTML. Reading as Markdown is always allowed.
- **Access:** `AgentRules.Effective` = min(user's role, token cap, Editor), and `None` unless the server switch is on and the universe's state is Approved. States (`UniverseAgentAccess`, versioned, audited): Off, Requested, Approved, Denied; RLS lets a Manager write only Off or Requested.
- **Attribution:** `AgentTokenId` on `NodeRevisions` and `DocumentRevisions`, stamped by the context on insert from the session user. Document history, the library's version list and the delete log show "via agent: *name*" (`AgentBadge`); no page shows an item's own revision list, so those cover W-14.6's "item history". Token names are given only for tokens seen on revisions of a universe the caller can read (Viewer, administrators included), or the caller's own. Managers see per-token activity counts on the universe's settings page.
- **Unwind marks its own revisions** (`IsAgentUndo`): they are a person's revisions, but purge doesn't count them as "a person edited after the agent", or purging after an unwind would skip everything. Unwinding twice from the same time changes nothing; unwinding again from an earlier time goes further back (an item is left alone only when it already matches the target).
- **Purge** is the SECURITY DEFINER function `reunion_purge_agent_revisions` (PostgreSQL only; owner check, advisory lock, re-chains `ValidTo`). It skips items a person changed after the agent, items with a person's version labels or drafts it can't repoint, and agent-made items something else still refers to. Each purge is an `AgentPurges` row (counts only).
- **Warning (W-14.1):** before a Manager or Owner can ask for agents, the universe's settings show a red-edged warning that everything an agent reads goes to its AI model and can't be called back, and not to allow agents in a universe that holds anything sensitive; the request button stays disabled until they tick "I understand". While agents are asked for or allowed, a short reminder stays above the controls.
- **Limits:** server settings `AgentCallsPerMinute` (60) and `AgentMaxItems` (200), 1-100,000, on the admin page's Agents tab, next to the switch, the request list (approve, deny, turn off) and every token (revoke).
- **Review fixes (2026-12-19), decisions:**
  - *Drafts:* an agent's save never deletes drafts, and `save_document` / `restore_document_version` refuse while the token's user has a draft of that document (other people's drafts are private under RLS; theirs survive and show as out of date).
  - *Which item a write goes to:* `edit_item`, `move_item`, `delete_item` need `expectedRevisionId` to be the named item's current revision; document saves and restores need the revision to belong to the named item. Protection, presence and draft checks run on that item. `delete_item` is refused while a person has the item or a document under it open. Presence is re-checked just before the write but outside the transaction (accepted: the revision check still prevents lost text).
  - *Limits:* `list_universes` returns `{universes, truncated}` and `get_structure` gains `truncated`, both capped by `AgentMaxItems`. Failed bearer sign-ins: 20 a minute per address, then that address is refused for the rest of the minute (behind a proxy without forwarded headers every client shares one address). Protocol calls (`initialize`, `tools/list`) aren't counted. `get_history` reads no document text. `asOf` must end in `Z` or an offset.
  - *Unwind:* only a person's revision after the agent's first change since the chosen time counts as "a person changed it"; the unwind restores the state just before the agent's first change. An item is "agent-made" when its first revision is the agent's. The plan is checked against the tree it would make: a restore under a deleted parent or inside itself is skipped ("its old place is no longer valid"), an agent-made item stays while anything kept is under it (judged by where items will be after the restores), and documents of agent-made items the unwind keeps are left alone. Links ended by an agent's delete start again (as a new row by the person) when both ends stay live, the type isn't archived and no live link of that type joins them.
  - *Purge:* the same "person changed it" rule. It also removes an unwind revision that put agent text back (stored values compared in SQL, IDs only, which relies on unwind copying stored values unchanged: a deliberate reading of A.13), and reopens links an agent's delete ended. `AgentPurges` rows survive a universe delete, like `UniverseOwnerChanges`. "Delete for good" always covers items and documents, so it's off while "Documents only" is ticked.
  - *Protection:* unwind and purge refuse a protected universe unless the caller says it's unlocked (`protectionUnlocked`; the panel passes `UniverseModel.CanWrite`). On a read-only universe the panel offers Preview only.
  - *Times:* the default unwind time is exactly when the agent state last changed (UTC); a picked time the clocks skipped means the first moment after the gap, a repeated one the later moment (`ViewerTimeZones.ToUtc`). "I understand" resets whenever the state changes.
  - *Ownership:* transferring a universe turns its agent access Off (from any state), so the new owner asks again.
  - *Tokens in the database:* RLS and a guard trigger let a token row change only to be revoked, once; `RoleCap` is 1 or 2 and `ExpiresAt` at most 366 days after `CreatedAt` (bounded against `CreatedAt`, not the database clock). `reunion_delete_universe` also removes `UniverseAgentAccess` rows.
  - *Admin checks:* every server-admin check is `IsPersonAdmin` (an admin, and not an agent).
- **Not built:** other people's open pages don't refresh when an agent writes (no cross-user live tree updates exist yet; agent writes behave like another person's). An admin view of a single token's history beyond counts. OAuth 2.1 (Deferred, W-14.2).
- **Load test tool** (2026-12-19): `src/ReunionLiterary.LoadTest` (`reunion-loadtest`) fills a universe with about 750,000 generated words through `/mcp`, with simulated readers, and reports call times. It is a test tool, not part of the product; see its README.

**W-14.11 Editing features added to the agent tools — ✅ Built (2026-12-19)**

Found while generating test data: things a person with the Editor role can do that an agent couldn't. None changes who may do what; each tool calls the existing service.

| # | Feature | As built |
|---|---|---|
| 1 | **Dates** | `create_item` and `edit_item` take `start` / `end` (`""` clears). `get_item` returns what the type shows. `get_structure` gives each type's `dates`: `none`, `point` or `period`. Creating with a description or dates is one write (`NodeDetails`), so a refused date creates nothing |
| 2 | **Links** | `list_links` (both directions, as-of), `add_link`, `edit_link_period` (replaces both dates; the link gets a new ID), `remove_link`. The last two name an item at one end, and refuse a link that isn't that item's. `get_structure` gives `linkTypes` with their rules |
| 3 | **Tags** | `edit_item` takes `tag` (`shape`, `fill`, `stroke`, `background`; omitted parts stay). `get_item` returns the tag and the universe's palette |
| 4 | **Change type** | **Not wanted**: a rare cleanup after a restructure, done in the UI; an agent doing it wrongly across many items would be tedious to check |
| 5 | **Version labels** | `label_version` (an empty label is refused), `remove_version_label`; the revision must belong to the named item. `get_history` returns labels |
| 6 | **Delete log** | `list_deleted`: deletions not yet restored, newest first, capped by `AgentMaxItems`, with how many items come back with each |
| 7 | **Positions** | `create_item` and `move_item` take at most one of `first`, `beforeItemId`, `afterItemId`; none means last |

- **Checks:** every new write is refused in a protected universe. None changes document text, so the open-document and draft checks (W-14.5) don't apply, and none adds searchable text beyond the description at creation (tested).
- **Links and labels are attributed and undone** (added the same day, migration `AgentLinksAndLabels`): `NodeReferences` and `DocumentVersionTags` rows carry the agent that wrote them and the agent that ended them, and whether an unwind wrote or ended them. The migration marks, on the server, links that agent deletes ended and unwinds started again before the columns existed.
  - *Shown:* "via agent" on a link in the side panel's link lists and on a version label in document history; the universe's agent activity counts link and label changes. A removed link or label shows nowhere, as for a person's.
  - *Unwind* (not with "documents only"): a link's rows form a chain (a change of dates, or an unwind putting it back). What was live just before the agent's first change is live again: added links end, removed and re-dated ones return (both ends live, type not archived, no live link saying the same). A label goes back the same way, per document version. A person's change after the agent's keeps it and is listed.
  - *Purge:* agents' link and label rows are deleted with the unwind rows that put them back, and what an agent ended is live again if nothing replaced it. An agent's re-dating that a person then changed stays. An agent's label no longer keeps its item from being purged; a person's still does. `AgentPurges` counts links and labels.
- **Not offered, by the W-14.4 role cap:** the tag palette's colors and labels and universe settings (the services require Manager), structure editing, sharing, imports and exports. Adding any of these would **conflict with W-14.4** (never above Editor).
- The load test tool still puts the year in each event's name and doesn't add dates or links.

**W-14.12 Universe designer — ✅ Built (2026-12-23)**

A user tells their agent what they want to write; the agent interviews them and saves a **design** (a proposed structure) in their account; the user reviews it in the New universe panel and creates the universe. Design and build order: `UniverseDesignerPlan.md`.

- **The agent proposes; only a person creates.** No tool creates a universe or changes a structure, and `UniverseService` refuses agents on create. A design does nothing until a person uses it, so the W-14.4 ban on structure editing stands. The designer and the user are the same person; everyone who can make an agent token may design.
- **Tools:** `start_universe_design` (the guide, the format, the limits, built-in templates only, since custom ones may hint at private projects; templates as W-14.13 says), `save_universe_design` (create, or replace with `expectedVersion`; an invalid design saves nothing and returns every problem), `list_universe_designs`, `get_universe_design`, and the prompt `design_universe` (the same guide). They need the server's agent switch on each call and a live token (read-only tokens can't save), count against the call limit, and need no per-universe approval.
- **Format:** `StructureBlueprint`, smaller than `UniverseStructure` (no system keys, root, palette, settings or sort numbers), with key, length and count limits on top of the A.12 validator. At most 20 unused designs per user. Also refused: under the universe, a type without a view (nothing would ever show it) and any `show` but `nested`; text that can't be stored (control characters except line breaks and tabs in the description; half a surrogate pair); a property given twice. The save tool's input schema lists the choices and required fields. The outline accounts for every type ("Not in any tab" for the rest).
- **Using a design:** the tool returns `/?design=<id>`; unused designs are also listed under "Start from" (`CreateFromDesignAsync`: the universe is made and the design marked used in one transaction, refused if the design was revised since it was shown). Designs are PostgreSQL-only and their owner's alone under RLS, administrators included. A used design can be deleted where a link to it says it was used.
- **Share codes** (server only, a person only): `rld_…`, stored as a hash, 14 days, revocable, one per design. A code is for the design as shared: revising the design, deleting it or creating a universe from it ends the code, as does making a new one. Redeeming copies the design into the redeemer's account (version 1, no agent, their 20-design limit, checked again); several people may redeem one code. Wrong, expired, withdrawn and ended codes get one message. No tool makes, shows or takes a code. A code that arrives after another design was chosen in the panel is withdrawn, not shown.
- **Disabled and removed accounts (decided 2026-12-23):** disabling ends the account's share codes at once and keeps its designs, since it can be enabled again. Removing deletes all its designs, used and unused, in the same transaction as the rest of the removal; universes made from them stay. A session of the removed account still open can't save or redeem a design. (A disabled account's open session lasts up to a minute, W-02.6, and could make a new code in it.)
- **Ways past the table's policies** (all SECURITY DEFINER): `reunion_redeem_design_code` (name, description and structure of a live code; nothing for signed-out or guest callers), `reunion_end_design_shares` and `reunion_delete_removed_designs` (server administrators only, the second only for an account already marked removed; neither shows anything).
- **Design files** (`.reunion-structure.json`: `format`, `version`, `design`): saved from a design on a server; opened by every host, local apps included. A file is untrusted: at most 256 KB, read no further than that, blueprint limits and validator, every problem listed, newer versions refused. An opened file is held in memory and saved only as the universe created from it.

**W-14.13 Tools that small models can use — ✅ Built (2026-12-24)**

A locally run model needed five attempts to save a design, then made "series" that were planning documents (their IDs differ by a few characters) and could not see why a book was refused under them. Nothing was wrong with the structure or the permission rules; the tools' words were not enough.

- **Keys, not only IDs:** `create_item` takes a type's key, name or ID, and `add_link` a link type's. `get_structure` gives each type's `key`, `holds`, `goesUnder`, `onlyOne` and `about` (planning documents hold nothing), an `outline` of the whole, and lists planning documents last.
- **Answers say what happened:** items carry `typeName`. `create_item` lists what was made automatically (`alsoCreated`) and notes a sibling of the same type and name (`note`); it still creates the second one.
- **Refusals name the item and the way:** a placement the rules don't allow says which item the parent is, what its type holds and where the child's type goes. Item names go only into these MCP messages, never into `DataException` (A.13).
- **Design input** (`BlueprintInput`): `typeId` is read as `key`, and `"null"` or `""` as a field left out where that can't change the meaning (an empty link end stays refused: it would mean "any type"). Unknown fields and wrong kinds of value are all reported at once, with where a misplaced field belongs. An unknown view is answered with the views there are.
- **One per parent:** the outline says so, and `save_universe_design` warns for every `editButton` rule, since a model chose it without meaning to limit a chapter to one scene. Not guessed from type names.
- **Less to read and copy:** `start_universe_design` gives template names, and one template's design when `template` names it; designs are written without null fields; the save tool's input schema has no `["string", "null"]` types.
- ✅ **Fixed (was backlog): a universe ID given as an item ID.** A small model passed a universe's ID to `get_tree` and `create_item` and, told only that the node doesn't exist, reported the universe as broken (the two IDs can differ by a few characters). Done: every tool that takes an item ID also takes a universe ID as its root item (`ItemIdAsync`; the root keeps its protections, tested in `McpEndpointTests`), and `get_structure` gives `rootItemId`. Conflicts with nothing.

### W-07 Import `.trw3` files — ✅ Required
- W-07.1 Upload a TRWEdit3 universe file and convert it into a new universe owned by the importing user (private until shared, W-03).
- W-07.2 **Extensions:** the tests create `*.trw3`, but the TRWEdit3 File dialogs filter on `*.trwedit`. Accept both.
- W-07.3 **Schema versions:** files report a schema version (tests expect `3.1.4`), and the code also has a newer "v4" EF Core schema (`UsesV4Schema`). The importer should detect the version and reject unknown ones with a clear message.
- W-07.4 **Encrypted files:** universes may be SQLCipher-encrypted (former F-04), so the import form needs a one-time password field used only to decrypt the upload. The Linux container needs a SQLCipher-capable SQLite provider for this.
- W-07.5 **What to carry over (decided):** everything's current state **plus full revision history** (metadata and document text, original timestamps), **deleted items** (as tombstone revisions, so the delete log and historical library are complete), concept-book links, and **cross-references**. **Not** pending autosaves.
  - Cross-references must be read from the v3 `crossReferences` table, because the v4 EF Core adapter never implemented them. Each TRWEdit3 reference (one of 22 types: object or object's document) becomes a `NodeReferences` row of type "references" from the source document's node (Story Text / Planning Document) to the target node, which is either the object itself or its document node.
  - Concept-book links become `NodeReferences` of type "appears in", with their own history.
  - History rows get `ValidTo` = the next revision's `ValidFrom`, and the current row stays open.
- W-07.6 **HTML normalization** of imported documents (see F-41.3).
- W-07.7 Import report: counts per type, warnings for anything skipped or unmappable, and a verification step (word counts before vs after) so the import is useful as a test.
- W-07.8 Large files: run the import as a background job with progress; set upload size limits. Uploaded files are untrusted SQLite databases, so open them read-only in an isolated temp location.
- W-07.9 **ID mapping:** TRWEdit3 IDs are per type (Series #3 and Concept #3 can coexist), so the importer builds a `(legacy type, legacy ID) → new Node GUID` map and uses it for parents, documents, concept-book links, and cross-references.
- W-07.10 **Preserve history timestamps:** TRWEdit3 revisions are imported as `NodeRevisions` / `DocumentRevisions` with their original edit times as `ValidFrom`, and the next revision's time as `ValidTo`. This is why the schema uses application-managed validity rather than DB temporal tables (R-11).
- W-07.11 **Structural mapping:** each imported universe is created from the built-in **TRWEdit3 Classic** template (F-110, A.9); a scene's `StoryText` document becomes its Story Text child node; every other document becomes a Planning Document child node.
- W-07.12 Imports work in both deployment modes (server upload and opening a file in the local app).
- Related existing code: `DataMigrator` project.

---

## Hosting Flags (Linux LXC)

> **UI technology:** the existing UIs (TRWEdit3 WPF and the Uno template in ReunionEditor) are discarded; the new UI is Blazor (see [Tech Stack](#tech-stack-decided)). The hosted server runs on Linux in an LXC container; the local apps run on Windows, Android, and Linux through MAUI Blazor Hybrid. Native apps have no browser tabs, so F-42 goes through `IDocumentOpener` there.


Things in TRWEdit3 that can't run in a Linux container as-is:
- **SmithHtmlEditor** (WPF) → replaced by browser-native rich text (F-41).
- **PixiEditor.ColorPicker** (WPF) → replace (F-72).
- **System.Windows.Clipboard / WinForms SaveFileDialog / MessageBox** → browser downloads, Clipboard API, and web dialogs (F-17, F-18, F-46, F-81).
- **Local user settings** (`LastSavePath`) → server-side preferences (F-03).
- **Writing files to the working directory** (`daily.csv`) → never in a container (F-81).
- **SQLCipher** is only needed by the importer (W-07.4), to decrypt uploaded encrypted files.
- Portable as-is: HtmlAgilityPack, DiffMatchPatch, and EF Core all run on Linux.

## Observed Bugs (don't carry over)

- Global search: the **Events** filter is wired to the *Items* checkbox (both doc and name searches).
- Global search: the **Topics** and **Names and Descriptions** checkboxes have no effect.
- Color manager: the Scratchpad *background* entry uses the *accent* key (`Category("Scratchpad", true)` appears twice).
- Quick Add Concept: when the prompt is already open, it focuses that window and then opens a second one anyway (missing `return`).
- Manuscript title page: the author name is hard-coded.
- New scratchpad topics default to the name "New Document" instead of something like "New Topic" (F-30.4).
- The File › New/Open dialogs use `*.trwedit`, while tests and existing files use `.trw3` (W-07.2).

---

# Appendix A — Target Schema Specification

This appendix is the **authoritative, self-contained specification** of the new data model. It's written to be stack-neutral; notes for EF Core (the chosen data layer) are marked *EF:*. Nothing here depends on the ReunionEditor solution, which will be deleted; its old schema is summarized in Appendix C for the record only. The stack is EF Core 11 on .NET 11 (see [Tech Stack](#tech-stack-decided)).

## A.1 Conventions

| Topic | Rule |
|---|---|
| Identifiers | Every identity column is a **UUIDv7** (`Guid`), generated by the application (not the DB) so offline clients can create rows. *EF:* `Guid.CreateVersion7()` (.NET 9+); mark keys `ValueGeneratedNever`. SQLite stores GUIDs as TEXT by default; canonical UUIDv7 text sorts in time order. |
| Timestamps | **UTC everywhere** (see [Timestamps](#timestamps-utc)). Column type: PostgreSQL `timestamptz`; SQLite TEXT in a fixed-width ISO-8601 format with a converter that reads values as `DateTimeKind.Utc` (or INTEGER Unix ms). |
| Validity | Versioned tables use a half-open interval **[`ValidFrom`, `ValidTo`)**; `ValidTo = NULL` means current. Visible at `t` ⇔ `ValidFrom <= t AND (ValidTo IS NULL OR ValidTo > t)`. |
| One write = one timestamp | Every row written by a single user action (e.g. deleting a subtree) uses the **same** `now`, inside **one transaction**. |
| Monotonic per row chain | A new revision's `ValidFrom` must be greater than the previous revision's `ValidFrom`; if the clock says otherwise, use previous + 1 tick. A write that **closes rows of other chains** (a delete closing references, for example) picks a `now` later than the `ValidFrom` of every row it closes, so no interval ends before it starts (a corrected clock could otherwise make a row invisible at every time). |
| Concurrent writes | Writes to one universe must give the same result as if they ran one after another. Every write that checks the tree before changing it (create, move, delete, undelete, add reference, and the child-count rules) takes a **per-universe write lock** first, inside its transaction: PostgreSQL `pg_advisory_xact_lock` on the universe ID; SQLite already runs one write transaction at a time (`BEGIN IMMEDIATE`). Optimistic checks (R-04) still apply on top. Without the lock, PostgreSQL's default isolation lets two writes pass their checks together: two moves can form a cycle that detaches a whole branch, and a create or a new reference can land under a node being deleted (found in the Phase 2 review). |
| Attribution | Every versioned row has `EditedBy` (→ `Users.Id`); reference rows have `CreatedBy` / `EndedBy`. |
| Strings | Names are NOT NULL (empty allowed for descriptions). HTML document content is NOT NULL (empty string for a new document). |
| Soft delete | Nothing user-visible is ever hard-deleted; see A.4. |
| Configuration tables | `UniverseViews`, `NodeTypes`, `NodeTypeChildRules`, `ReferenceTypes`, `ReferenceTypeRules` (the universe's structure, created from a template, A.12) are **not versioned** (Q-02). Once any node or reference uses them they are archived (`IsArchived`), never deleted. |

## A.2 Tables

Types: `uuid`, `text`, `int`, `bool`, `ts` (UTC timestamp). PK = primary key, FK = foreign key, ∅ = nullable.

### Identity, scope, and users

**`Users`** — minimal identity for attribution. Included in universe downloads (only `Id` and `DisplayName`). On the server, sign-in data lives in the ASP.NET Core Identity tables (keyed by `Guid`, `IdentityUser<Guid>`), one-to-one with `Users` by `Id`; those tables are server-only (W-01).

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | Same value as the Identity user's `Id` on the server. |
| `DisplayName` | text | |
| `CreatedAt` | ts | |

**`Universes`** — one row per universe; the universe's *name and description* live on its root node's revisions.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `OwnerUserId` | uuid FK → `Users` | Exactly one owner (W-03.1); changed only by an ownership transfer. In local mode: the local user. |
| `RootNodeId` | uuid FK → `Nodes` | The node of the system type "Universe". |
| `CreatedFromTemplateId` | uuid ∅ | Template the structure was copied from (F-110.5); information only, no live link, no FK (templates may be archived, and downloads don't carry them). |
| `CreatedFromUniverseId` | uuid ∅ | Universe the structure was copied from, if any; information only. |
| `CreatedAt` | ts | |
| `CreatedBy` | uuid FK → `Users` | |
| `ArchivedAt` | ts ∅ | Set when the owner archives the universe: it leaves the universe list but keeps everything, and can be unarchived (Q-13). Not versioned. |
| `ArchivedBy` | uuid ∅ FK → `Users` | |

### Configuration (not versioned)

These tables hold the universe's **structure** (F-110.1). They're created from a template or another universe's structure (A.12), and after creation only server admins edit them (F-111).

**`UniverseViews`** — the universe's tabs and the UI each one uses (F-110.6).

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `Key` | text | Template-local key, unique per universe; also the URL segment (`/universe/{id}/view/{key}`). |
| `Name` | text | Tab label ("Text Library"). |
| `Icon` | text ∅ | |
| `SortOrder` | int | Tab order. |
| `Kind` | int (enum) | `0 Tree`, `1 TabbedLists`, `2 List`. New kinds may be added. |
| `FilterReferenceTypeId` | uuid ∅ FK → `ReferenceTypes` | Optional "filter by referenced target" control (general form of F-23): lists only nodes with a live reference of this type to the selected targets. |
| `IsArchived` | bool | Hidden tab; nodes of its types stay intact. |

**`NodeTypes`**

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | Types are per universe. |
| `SystemKey` | text ∅ | Stable key for well-known types (TRWEdit3 Classic: `universe`, `series`, `book`, `chapter`, `scene`, `storyText`, `person`, `place`, `item`, `event`, `faction`, `concept`, `topic`, `planningDocument`); NULL for other types. Unique per universe when not NULL. Code may rely on `SystemKey`, never on names, and must cope with a universe that lacks any key except `universe` (other templates may omit them). |
| `IsSystem` | bool | System types (`universe` always; `storyText` and `planningDocument` when present) can be renamed and recolored but not archived. |
| `Name` | text | Singular display name ("Person"). |
| `PluralName` | text | "People". |
| `DefaultNewName` | text | Name given to new nodes ("New Person"). |
| `HasDocument` | bool | Nodes of this type carry rich-text content (`DocumentRevisions`). |
| `ViewId` | uuid ∅ FK → `UniverseViews` | The view where nodes of this type appear **at the top level** (as children of the universe root). NULL for types that only appear under other nodes (shown according to the child rule's `ChildDisplay`). Replaces the earlier fixed `Navigator` enum. |
| `SortOrder` | int | Order of types within their view (e.g. sub-tab order in a TabbedLists view, order of create buttons). |
| `ColorHex` | text | Type color (`#RRGGBB` or `#AARRGGBB`). |
| `Icon` | text ∅ | Icon name, UI-defined. |
| `DefaultTagShape`, `DefaultTagFill`, `DefaultTagStroke`, `DefaultTagBackground` | int (0–9) | Default tag for new nodes (A.7). |
| `ManuscriptRole` | int (enum) | `0 None`, `1 Manuscript` (the export root, e.g. Book), `2 Chapter` (new page + "Chapter N"), `3 Section` (separated by "#"), `4 Text` (contributes its document). |
| `IsArchived` | bool | Hidden from "create" menus; existing nodes still display. |

**`NodeTypeChildRules`** — which types may be children of which, and how many.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `ParentNodeTypeId` | uuid FK → `NodeTypes` | |
| `ChildNodeTypeId` | uuid FK → `NodeTypes` | Unique together with `ParentNodeTypeId`. |
| `MinChildren` | int | Default 0. |
| `MaxChildren` | int ∅ | NULL = unlimited. |
| `AutoCreate` | bool | Create `MinChildren` children automatically when the parent is created. |
| `ChildrenOrdering` | int (enum) | `0 Manual` (by `Sort`), `1 Alphabetical` (by `Name`, ignores `Sort`). |
| `ChildDisplay` | int (enum) | How children of this type appear under the parent: `0 Nested` (child nodes in a Tree view), `1 DocumentsPanel` (listed in the parent's documents panel), `2 EditButton` (a single document opened from the parent's "✏ Edit" button; requires `MaxChildren = 1` and a document-bearing child type), `3 Hidden`. `Nested` only has an effect in Tree views. |
| `CreateLabel` | text ∅ | Button text, e.g. "Create Chapter below"; UI default if NULL. |
| `ColorHex`, `Icon` | text ∅ | Optional appearance overrides for children in this context. |

**`ReferenceTypes`**

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `SystemKey` | text ∅ | `crossReference`, `appearsIn` for seeded types. |
| `Name` | text | |
| `ForwardLabel` | text | Shown on the source: "references", "appears in". |
| `ReverseLabel` | text | Shown on the target: "referenced by", "features". Always equal to `ForwardLabel` when `IsDirectional` is false. |
| `IsDirectional` | bool, default true | **False: reads the same from both ends** ("married to", "friend of"): one label, rules match either way round, a link is stored once with the lower node ID as `SourceNodeId` (so A–B and B–A are the same link), a node can't link to itself. Can't change once links of the type exist. |
| `IsTimed` | bool, default false | **True: the link lasts for a period** ("married 1955–1980"): each link has an optional start and end, and the same pair may be linked again for another period (a repeat needs a different start). False: always true ("child of"), one live link per pair, no dates. Can change to true any time; to false only while no live link exists. |
| `ColorHex`, `Icon` | text ∅ | Appearance. |
| `IsArchived` | bool | |

**`ReferenceTypeRules`** — allowed endpoints; a reference type with no rules allows any pair.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `ReferenceTypeId` | uuid FK → `ReferenceTypes` | |
| `SourceNodeTypeId` | uuid ∅ FK → `NodeTypes` | NULL = any type. |
| `TargetNodeTypeId` | uuid ∅ FK → `NodeTypes` | NULL = any type. |

### Versioned content

**`Nodes`** — immutable identity of every object, in one table for all types.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `NodeTypeId` | uuid FK → `NodeTypes` | Never changes. |
| `CreatedAt` | ts | Equals the first revision's `ValidFrom`. |
| `CreatedBy` | uuid FK → `Users` | |

**`NodeRevisions`** — metadata history.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `NodeId` | uuid FK → `Nodes` | |
| `UniverseId` | uuid FK → `Universes` | Copy of `Nodes.UniverseId` (never changes), so row-level security can filter without a join (A.11). |
| `ParentNodeId` | uuid ∅ FK → `Nodes` | NULL only for the universe root. Always a node ID, never a revision ID (R-02). |
| `Name` | text | |
| `Description` | text | |
| `TagShape`, `TagFill`, `TagStroke`, `TagBackground` | int (0–9) | A.7. |
| `Sort` | text | Fractional key among siblings (A.6). PostgreSQL: `COLLATE "C"`. |
| `IsDeleted` | bool | Tombstone revision (A.4). |
| `ValidFrom` | ts | |
| `ValidTo` | ts ∅ | |
| `EditedBy` | uuid FK → `Users` | |

**`DocumentRevisions`** — content history for nodes whose type `HasDocument`, independent of metadata revisions.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `NodeId` | uuid FK → `Nodes` | |
| `UniverseId` | uuid FK → `Universes` | Copy of `Nodes.UniverseId` (A.11). |
| `ContentHtml` | text | Sanitized HTML. |
| `PlainText` | text | Text extracted at save time; feeds FTS and exports. |
| `WordCount` | int | Computed at save time with the one shared algorithm (R-13). |
| `ValidFrom` | ts | |
| `ValidTo` | ts ∅ | |
| `EditedBy` | uuid FK → `Users` | |

**`DocumentVersionTags`** — user labels on a specific revision (F-47.2).

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `DocumentRevisionId` | uuid FK → `DocumentRevisions` | Pinning a revision is intended here. |
| `UniverseId` | uuid FK → `Universes` | Copy of the revision's universe (A.11). |
| `Text` | text | |
| `ValidFrom`, `ValidTo` | ts, ts ∅ | Relabeling closes the old label row; removing a label just closes it. |
| `EditedBy` | uuid FK → `Users` | |

**`NodeReferences`** — typed, snapshottable links. Each row is one lifetime of a link.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | Both endpoints must belong to this universe (A.11). |
| `SourceNodeId` | uuid FK → `Nodes` | For cross-references: the document-bearing node that references something. |
| `TargetNodeId` | uuid FK → `Nodes` | |
| `ReferenceTypeId` | uuid FK → `ReferenceTypes` | |
| `StartText`, `EndText` | text, default "" | Timed types only: when the link begins and ends **in the family's own history**, as **ISO 8601** text (`PartialDate`: `1955`, `1955-06`, `1955-06-12`, `1955-06-12T14`, `…T14:30` or `…T14:30:45`; no zone, because it is the clock where it happened; "" = unknown, or still going). Not `ValidFrom` / `ValidTo`, which are when the row was written. **Content columns** (A.13): written and read only through `IContentProtector`, "" stored as is. Changing them closes the row and writes a new one like any versioned row. |
| `ValidFrom` | ts | |
| `ValidTo` | ts ∅ | Set when the link is removed or an endpoint is deleted. |
| `CreatedBy` | uuid FK → `Users` | |
| `EndedBy` | uuid ∅ FK → `Users` | |

**`UniverseSettings`** (versioned key/value)

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `Key` | text | Known keys and defaults in A.9. |
| `Value` | text | Invariant-culture string. |
| `ValidFrom`, `ValidTo` | ts, ts ∅ | |
| `EditedBy` | uuid FK → `Users` | |

**`TagPalette`** (versioned)

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `Slot` | int (0–9) | |
| `ColorHex` | text | |
| `Label` | text ∅ | Optional meaning, e.g. "needs revision". |
| `ValidFrom`, `ValidTo` | ts, ts ∅ | |
| `EditedBy` | uuid FK → `Users` | |

### Not versioned

**`DocumentAutoSaves`** — one private draft per user per document.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `NodeId` | uuid FK → `Nodes` | Unique together with `UserId`. |
| `UniverseId` | uuid FK → `Universes` | Copy of `Nodes.UniverseId` (A.11). |
| `UserId` | uuid FK → `Users` | |
| `BaseDocumentRevisionId` | uuid FK → `DocumentRevisions` | Revision the draft started from; if it's no longer current, warn that someone saved since. |
| `ContentHtml` | text | Cleaned and sanitized by the same pipeline as a save (F-41.3) before it's stored: drafts are shown again on restore and, possibly, to admins (F-90), so they must never hold raw HTML. |
| `WordCount` | int | Counted from the cleaned HTML, like a save (R-13). |
| `SavedAt` | ts | |

**`UserPreferences`** — per user, outside any universe (not included in downloads).

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UserId` | uuid FK → `Users` | Unique together with `Key`. |
| `Key` | text | `LastUniverseId`, `TimeZone` (IANA), `UiTheme`, `BookFilter:{UniverseId}`, `LastView:{UniverseId}`, `LastSelection:{UniverseId}:{ViewKey}`, … Universe IDs in keys and values use the Guid `D` format (lowercase, with hyphens), so deleting a universe can find them. |
| `Value` | text | |
| `UpdatedAt` | ts | |

### Access control (server only)
None of these tables exist in the local apps' databases or in universe downloads (A.10). Rules: W-01–W-03.

**`Groups`**

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `Name` | text | Unique. |
| `Description` | text | |
| `CreatedAt` | ts | |
| `CreatedBy` | uuid FK → `Users` | |

**`GroupMemberships`** (versioned, so membership changes are audited)

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `GroupId` | uuid FK → `Groups` | |
| `UserId` | uuid FK → `Users` | |
| `Role` | int (enum) | `0 Member`, `1 GroupAdmin`. |
| `ValidFrom`, `ValidTo` | ts, ts ∅ | Leaving a group closes the row. |
| `EditedBy` | uuid FK → `Users` | |

**`UniverseGrants`** (versioned: the grant history is the access audit log, including admin self-grants, W-03.6)

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `UniverseId` | uuid FK → `Universes` | |
| `AudienceType` | int (enum) | `0 User`, `1 Group`, `2 Everyone`. |
| `AudienceId` | uuid ∅ | `Users.Id` or `Groups.Id`; NULL for Everyone. |
| `Role` | int (enum) | `0 None` (block; meaningful only for User grants), `1 Viewer`, `2 Editor`, `3 Manager`. Ownership is `Universes.OwnerUserId`, not a grant. |
| `IsAdminSelfGrant` | bool | Set when a server admin grants themselves access (W-03.6), so audits can find these. |
| `ValidFrom`, `ValidTo` | ts, ts ∅ | Changing or removing a grant closes the row. |
| `EditedBy` | uuid FK → `Users` | |

**`UniverseAccess`** — derived, **not versioned**: the effective role of every user for every universe they can reach, after applying the W-03.4 rule. Recomputed **in the same transaction** as any change to `Universes.OwnerUserId`, `UniverseGrants`, `GroupMemberships`, or the set of users. Read by the app's access service, EF Core query filters, and the RLS policies, so all three agree.

| Column | Type | Notes |
|---|---|---|
| `UserId` | uuid FK → `Users` | PK together with `UniverseId`. |
| `UniverseId` | uuid FK → `Universes` | |
| `Role` | int (enum) | `1 Viewer` … `3 Manager`, `4 Owner`. Users with no access (or `None`) have no row. |

**`Invites`**

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | |
| `TokenHash` | text | Hash of the single-use token in the link; the token itself is never stored. |
| `GroupAssignments` | text | JSON list of `{GroupId, Role}` applied on redemption (may be empty). |
| `ExpiresAt` | ts | |
| `CreatedAt` | ts | |
| `CreatedBy` | uuid FK → `Users` | |
| `UsedAt` | ts ∅ | |
| `UsedBy` | uuid ∅ FK → `Users` | |

**`StructureDesigns`** (PostgreSQL only, with the access tables; not versioned; W-14.12): `Id`, `UserId`, `AgentTokenId` ∅ (who saved it last), `Name`, `Description`, `Definition` (`UniverseStructure` JSON; structure, not content, so not under A.13), `DefinitionVersion`, `Version` (conflict check), `CreatedAt`, `UpdatedAt`, `UsedAt` ∅, `UniverseId` ∅ (no FK), `ShareHash` ∅ (unique), `ShareExpiresAt` ∅. RLS: the owner only, never the guest.

**`ServerSettings`** (versioned key/value, same shape as `UniverseSettings` without `UniverseId`). Known keys: `AllowEveryoneSharing` (`true`), `AllowExternalAutoProvisioning` (`false`, W-01.3).

Also server only: the ASP.NET Core Identity tables (accounts, passkeys, external logins, the server-admin role), with `Guid` keys equal to `Users.Id`.

### Templates (global, not part of any universe)

**`UniverseTemplates`** — exists on the server and in each local app's database; not included in universe downloads (A.10). Rules: F-110, F-111, A.12.

| Column | Type | Notes |
|---|---|---|
| `Id` | uuid PK | Built-in templates use fixed, well-known IDs so app updates can find and refresh them. |
| `Key` | text ∅ | Stable key for built-ins (`trwedit3Classic`, `blank`); NULL for admin-created templates. Unique when not NULL. |
| `Name` | text | |
| `Description` | text | |
| `IsBuiltIn` | bool | Read-only; refreshed from the app's embedded definitions on startup. Admins can duplicate but not edit them. |
| `IsArchived` | bool | Hidden from the create-universe list. |
| `Definition` | text (JSON) | A serialized `UniverseStructure` (A.12). |
| `DefinitionVersion` | int | Format version of `Definition`, so older definitions can be upgraded when the format changes. |
| `SourceUniverseId` | uuid ∅ | Universe this template was created from, if any; information only. |
| `CreatedAt`, `UpdatedAt` | ts | |
| `CreatedBy` | uuid ∅ FK → `Users` | NULL for built-ins. |

## A.3 Indexes and constraints

| Table | Index / constraint | Purpose |
|---|---|---|
| `NodeRevisions` | **unique `(NodeId)` WHERE `ValidTo IS NULL`** | Exactly one current revision per node; optimistic-concurrency guard (R-04). *EF:* `.HasIndex(x => x.NodeId).IsUnique().HasFilter(...)` (filter SQL is provider-specific). |
| `NodeRevisions` | `(NodeId, ValidFrom)` | As-of lookup of one node. |
| `NodeRevisions` | `(ParentNodeId, ValidTo)` | Current children; as-of children with a `ValidFrom` range filter. |
| `DocumentRevisions` | unique `(NodeId)` WHERE `ValidTo IS NULL`; `(NodeId, ValidFrom)` | Same pattern. |
| `NodeReferences` | `(SourceNodeId, TargetNodeId, ReferenceTypeId)` WHERE `ValidTo IS NULL` (**not unique**: timed types repeat, and the dates are protected content, so `ReferenceService` enforces "no live duplicate" under the universe lock); `(SourceNodeId, ValidTo)`; `(TargetNodeId, ValidTo)` | Fast duplicate check; fast outgoing links and backlinks. |
| `DocumentVersionTags` | unique `(DocumentRevisionId)` WHERE `ValidTo IS NULL` | One live label per revision. |
| `UniverseSettings` | unique `(UniverseId, Key)` WHERE `ValidTo IS NULL` | |
| `TagPalette` | unique `(UniverseId, Slot)` WHERE `ValidTo IS NULL` | |
| `Nodes` | `(UniverseId, NodeTypeId)` | Lists by type. |
| `NodeTypes` | unique `(UniverseId, SystemKey)` WHERE `SystemKey IS NOT NULL` | |
| `NodeTypeChildRules` | unique `(ParentNodeTypeId, ChildNodeTypeId)` | |
| `DocumentAutoSaves` | unique `(NodeId, UserId)` | |
| `UserPreferences` | unique `(UserId, Key)` | |
| `NodeRevisions`, `DocumentRevisions`, `NodeReferences`, `DocumentVersionTags`, `DocumentAutoSaves` | `(UniverseId)` (or `UniverseId` as the leading column of an existing index) | Row-level security filters (A.11). |
| `UniverseAccess` | PK `(UserId, UniverseId)` | One lookup per query for RLS and the access service. |
| `UniverseGrants` | unique `(UniverseId, AudienceType, AudienceId)` WHERE `ValidTo IS NULL` | At most one live grant per audience (PostgreSQL: `NULLS NOT DISTINCT`, or a sentinel, so only one Everyone grant can be live). |
| `GroupMemberships` | unique `(GroupId, UserId)` WHERE `ValidTo IS NULL`; `(UserId, ValidTo)` | One live membership; a user's groups. |
| `Groups` | unique `(Name)` | |
| `Invites` | unique `(TokenHash)` | Beyond A.2's columns: `Kind` (`Invite` or `PasswordReset`) and `TargetUserId` (the account a reset link is for). |
| `UniverseViews` | unique `(UniverseId, Key)` | |
| `NodeTypes` | `(ViewId)` | Types shown at the top level of a view. |
| `UniverseTemplates` | unique `(Key)` WHERE `Key IS NOT NULL` | |

Partial/filtered unique indexes are supported by SQLite, PostgreSQL, and SQL Server.

**Same-universe constraints.** RLS (A.11) filters on the `UniverseId` copies, so the database, not only the app, must keep them true. `Nodes`, `NodeTypes`, `ReferenceTypes`, `UniverseViews` and `DocumentRevisions` get an alternate key `(UniverseId, Id)`, and every reference into them from a universe-scoped row is a composite foreign key that includes `UniverseId`: a revision's node and parent, a node's type, a reference's two endpoints and type, a child rule's or reference rule's types, a view's filter type, a type's view, a version tag's and an autosave's revision. A row can then never point into another universe, and its `UniverseId` can't disagree with its node's.

## A.4 Write rules (one transaction, one `now`)

"Close" sets `ValidTo = now` on the current row. "Insert revision" copies the current row, applies the change, and sets `ValidFrom = now`, `ValidTo = NULL`. Tree-changing writes take the per-universe write lock first (A.1 "Concurrent writes").

**Text the database can't hold** (decided 2026-12-23): a NUL, which PostgreSQL refuses, and half of a surrogate pair (`StorableText`). Typed text with one is refused with a message on both providers, in `SaveChanges`, so every tracked write is covered; an `ExecuteUpdate` of typed text calls `DataException.EnsureStorable` itself. Documents and imports drop such characters instead, so they never block saving someone's work.

| Action | Rows written |
|---|---|
| **Create universe** | Take the chosen `UniverseStructure` (from a template, or copied from an existing universe, possibly modified in Advanced settings; F-110) and validate it (A.12). Insert `Universes` (`OwnerUserId` = creator, `CreatedFromTemplateId` / `CreatedFromUniverseId`); materialize the structure into `UniverseViews`, `NodeTypes`, `NodeTypeChildRules`, `ReferenceTypes`, `ReferenceTypeRules`, `TagPalette`, and `UniverseSettings` with fresh UUIDv7 IDs; insert the root `Nodes` + `NodeRevisions` (type `universe`). On the server: the chosen initial `UniverseGrants` (W-03.5) and the recomputed `UniverseAccess` rows. |
| *(all content rows)* | Every row inserted into `NodeRevisions`, `DocumentRevisions`, `NodeReferences`, `DocumentVersionTags`, and `DocumentAutoSaves` copies `UniverseId` from its node; a reference's two endpoints must be in the same universe. |
| **Create node** | Validate the child rule: the parent type allows the child type, and `MaxChildren` isn't exceeded (counting non-deleted children of that type at `now`). Insert `Nodes` + first `NodeRevisions` (`Name = DefaultNewName`, default tag, `Sort` after the last sibling). If the type `HasDocument`, insert an empty `DocumentRevisions` row. Then, for each child rule of the new type with `AutoCreate` and `MinChildren > 0`, create that many children recursively (e.g. Scene → Story Text). A given name must not be blank or longer than 200 characters. |
| **Edit metadata** (name, description, tag) | Optimistic check: the client sends the revision ID it edited; close it with `UPDATE … WHERE Id = @expected AND ValidTo IS NULL`. Zero rows affected → conflict error. Then insert the new revision. A changed name has the same limits as at creation; an unchanged one (imports aren't held to them) is left alone. |
| **Move / reorder** | Close + insert a revision for **the moved node only**, with the new `ParentNodeId` and/or `Sort` (A.6). Validate the child rule on the new parent and reject cycles (the new parent may not be the node itself or one of its descendants). |
| **Save document** | Optimistic check against the client's base `DocumentRevisions.Id`; close it; insert a new revision with sanitized HTML, `PlainText`, and `WordCount`. Delete that user's `DocumentAutoSaves` row. Update the search index (A.8). |
| **Autosave** | Upsert the user's `DocumentAutoSaves` row (only if the content changed). No revision. |
| **Delete node** | For the node **and every non-deleted descendant**: close the current revision and insert a tombstone revision (`IsDeleted = true`, other columns copied). Close every live `NodeReferences` row whose source or target is any of those nodes (`EndedBy` = user). Document revisions stay as they are, so the content remains readable in history. Reject the delete if it would leave a parent below a child rule's `MinChildren` (e.g. deleting a Story Text on its own). |
| **Add reference** | Validate `ReferenceTypeRules` (either way round for a two-way type), the dates (timed types only; valid, start not after end), and no live duplicate (same pair and type; for a timed type also the same start); a two-way link is put lower node ID first; insert `NodeReferences`. **Change dates**: close the row, insert a new one. |
| **Remove reference** | Close the live row (`ValidTo`, `EndedBy`). |
| **Label a revision** | Close the live label for that revision (if any) and insert the new one. |
| **Change setting / palette slot** | Close + insert. |
| **Undelete** *(W-10, optional)* | Close the tombstone and insert a revision with `IsDeleted = false`; references are *not* restored automatically. |
| **Change sharing** *(server)* | Requires `Manager` or higher on the universe, or server admin. Close the live `UniverseGrants` row for that audience (if any) and insert the new one; recompute `UniverseAccess` for the universe. An admin granting themselves access sets `IsAdminSelfGrant`. |
| **Edit universe structure** *(server admin; local user in local apps; F-111)* | Validate the resulting structure (A.12). Update the configuration rows in place (not versioned, Q-02); never delete a view, type, or reference type that anything uses: set `IsArchived` instead. |
| **Save structure as template** *(admin)* | Serialize the universe's configuration into a `UniverseStructure` and insert a `UniverseTemplates` row (`SourceUniverseId` set). Template-local keys come from `SystemKey`/`Key` where present, otherwise are generated. |
| **Transfer ownership** *(server)* | Owner or server admin. Update `Universes.OwnerUserId`; recompute `UniverseAccess`. |
| **Archive / unarchive universe** | Owner only. Set (or clear) `Universes.ArchivedAt` / `ArchivedBy`. Nothing else changes: an archived universe keeps its content, can still be opened, edited and downloaded, and is only left out of the universe list unless the user asks to see archived ones. |
| **Delete universe** | Server admins only; local apps treat their one local user as the admin of their own database. The one hard delete (Q-13): in one transaction, under the universe's write lock, delete every row with that `UniverseId` (children before parents, since every foreign key is `Restrict`), the `UserPreferences` rows that name it (`LastUniverseId`, `BookFilter:{id}`, `LastView:{id}`, `LastSelection:{id}:…`), then the `Universes` row. On the server also its `UniverseGrants` and `UniverseAccess` rows (Phase 6). **Not a secure erase:** PostgreSQL has no secure-delete feature; deleted rows stay in the data files until vacuum reuses the space, and in the WAL, replicas and backups. SQLite makes no promise either. Real erasure would come from F-112 (delete the universe's keys, "crypto-shredding"). |
| **Change group membership / add or disable a user** *(server)* | Close + insert `GroupMemberships` rows as needed; recompute `UniverseAccess` for that user. |

Derived data, not stored: the **delete log** (F-91) is every tombstone revision (time, node, type, `EditedBy`). The **historical library** (F-92) is every document-bearing node with its `DocumentRevisions` and `NodeRevisions`.

## A.5 Query patterns

Universe snapshot at `@t` (for "current", use `ValidTo IS NULL` instead of the `@t` predicate):

```sql
-- live nodes at @t
SELECT n.Id, n.NodeTypeId, r.*
FROM Nodes n
JOIN NodeRevisions r ON r.NodeId = n.Id
WHERE n.UniverseId = @u
  AND r.ValidFrom <= @t AND (r.ValidTo IS NULL OR r.ValidTo > @t)
  AND r.IsDeleted = 0;

-- subtree of @root at @t (adjacency list + recursive CTE; works on SQLite, PostgreSQL, SQL Server)
WITH RECURSIVE tree AS (
  SELECT r.NodeId, r.ParentNodeId, r.Name, r.Sort, 0 AS Depth
  FROM NodeRevisions r
  WHERE r.NodeId = @root
    AND r.ValidFrom <= @t AND (r.ValidTo IS NULL OR r.ValidTo > @t) AND r.IsDeleted = 0
  UNION ALL
  SELECT c.NodeId, c.ParentNodeId, c.Name, c.Sort, tree.Depth + 1
  FROM NodeRevisions c JOIN tree ON c.ParentNodeId = tree.NodeId
  WHERE c.ValidFrom <= @t AND (c.ValidTo IS NULL OR c.ValidTo > @t) AND c.IsDeleted = 0
)
SELECT * FROM tree ORDER BY Depth, Sort, NodeId;

-- references and document content at @t: the same validity predicate on NodeReferences / DocumentRevisions
```

- **Sibling order:** `ORDER BY Sort, NodeId` (the `NodeId` tie-break makes every client agree), or by `Name` when the child rule is `Alphabetical`. Alphabetical order is applied **in C# after loading**, not in SQL (A.13), using culture-aware comparison.
- **Edit timeline** (F-108.2, daily exports): the distinct `ValidFrom` values across `NodeRevisions`, `DocumentRevisions`, and `NodeReferences` for the universe (and the moment a reference ended, since removing a link writes no revision but changes a snapshot), grouped by the viewer's local day.
- **Statistics** (F-80): sums of `DocumentRevisions.WordCount` for revisions valid at `@t`, grouped by node type and subtree.
- *EF:* simple snapshots translate as plain LINQ with the validity predicate. The recursive CTE needs raw SQL (`FromSql`) or a per-level loop.

## A.6 Sort keys (fractional indexing)

- `Sort` is a string over the digit alphabet `0-9A-Za-z` (62 characters in ASCII order), compared **ordinally** (byte order). PostgreSQL columns need `COLLATE "C"`; SQLite's default `BINARY` collation already works; SQL Server needs a binary collation such as `Latin1_General_BIN2`.
- Use the published "fractional indexing" algorithm (David Greenspan, *Implementing Fractional Indexing*; reference implementation: the `fractional-indexing` npm package; .NET ports exist). It provides `KeyBetween(a, b)`, where `a`/`b` may be null (start/end), plus `NKeysBetween` for bulk inserts.
- Insert at the end: `KeyBetween(lastSibling, null)`. Insert at the start: `KeyBetween(null, firstSibling)`. Move between X and Y: `KeyBetween(X.Sort, Y.Sort)`.
- Equal keys (possible with offline edits and imports; on the server only if writes aren't serialized, A.1) are allowed; `NodeId` breaks ties. *(Built in Phase 4: `TreeQuery.Place`.)*
- No key fits strictly inside a group of equal keys. **Decided (2026-12-13, UI layout session): re-key the tied group.** When a place or move lands inside a group of equal keys, the tied siblings get fresh keys around the drop point (`NKeysBetween`) in the same transaction, each as a new revision, so the node lands exactly where the user asked. Ties come only from imports and offline edits, so this is rare. (Phase 2 placed the node after the whole group, so "before X" could land after X; Phase 4 changes that.)
- Rebalancing (rewriting long keys for all siblings) is an explicit maintenance action only.
- The same key generation must exist in the server and the local app (and in the browser client if it computes keys optimistically).

## A.7 Tags

A tag is four small integers, each 0–9:
- `TagFill`, `TagStroke`, `TagBackground` → colors from `TagPalette` slots.
- `TagShape` → `0` circle, `1` square, `2` diamond, `3` triangle up, `4` triangle down, `5` triangle right, `6` triangle left, `7` right triangle with the right angle at bottom-left, `8` right angle at bottom-right, `9` right angle at top-left.
- Display (from TRWEdit3): a 15×15 shape filled with the fill color and a 2px stroke in the stroke color, on a background of the background color. Rows and labels are tinted with a translucent version of the background color.
- Background slot `0` (white by default) effectively means "no highlight".

## A.8 Full-text search

A query drops a possessive "'s" before it's split into words, so "Arnold's" doesn't require a word "s". The index is unchanged.

One search abstraction with two implementations (R-12). Both index **every** `DocumentRevisions` row (revisions are immutable, so each is indexed once) and every `NodeRevisions` name/description.

| | SQLite (local) | PostgreSQL (server) |
|---|---|---|
| Documents | FTS5 table (`tokenize = 'unicode61'`) holding the **index text** of each `DocumentRevisions` row (see *The text pipeline* below); rows added in the same transaction as the revision | Column `SearchVector tsvector` (nullable) + GIN index, filled by the search abstraction in the same transaction as the revision (`to_tsvector('simple', )`) |
| Names/descriptions | FTS5 table over the index text of `NodeRevisions(Name, Description)` | Column `SearchVector tsvector` (nullable) on `NodeRevisions` (Name weight `A`, Description `B`) + GIN, filled the same way |
| Snippets/highlight | `snippet()`, `highlight()` | `ts_headline()` |
| Ranking | `bm25()` | `ts_rank_cd()` |

- **"Latest only" (default):** join to revisions with `ValidTo IS NULL` whose node's current revision isn't deleted.
- **"All versions":** no validity filter; group hits by node, show each matching revision's `ValidFrom`, and mark deleted nodes.
- Always filter by universe, and on the server to universes the user can read (W-03; RLS applies to search queries too, A.11).
- Start with English (Porter stemming, done in C#), matching TRWEdit3; a per-universe language is the `SearchLanguage` setting.
- **The app fills the index, on both providers, not the database** (no PostgreSQL `GENERATED` column). That way an encrypted universe (F-112) simply writes no index rows and is left out of search (F-112.5, A.13).

### As built (Phase 7, search index)

The table above is the plan; these are the decisions made while building it. ✅ built and tested on both providers. ⏳ not built yet.

- ✅ **Storage.** PostgreSQL: nullable shadow columns `SearchVector` (`tsvector`, GIN) on `DocumentRevisions` and `NodeRevisions`, as planned. SQLite: two **regular** FTS5 tables, `SearchDocuments(Body)` and `SearchNames(Name, Description)`, each with unindexed `RevisionId`, `NodeId` and `UniverseId` columns, created by hand in the `Search` migration (EF can't map virtual tables, so they aren't in the model) and recreated with the plain `unicode61` tokenizer by the `SearchIndexVersion` migration. They are *not* external-content tables as first planned: an external-content table finds its row by `rowid`, which SQLite may renumber (`VACUUM`) for a table whose key is a GUID, and a self-contained table has no such risk. The cost is storing the text twice.
- ✅ **Only revisions that change the text are indexed.** A move, re-key, delete, undelete or tag edit copies the name and description unchanged, so it writes no search row: deleting a 600-node subtree adds none (`NodeService.EditAsync` compares with the revision it replaces; the importer compares with the previous revision in the chain; the rebuild applies the same rule). "Latest" is then decided in C#: a name hit is current when its text equals the node's current revision's text, and the best hit per node is kept (`SearchService`). "All versions" shows each revision that changed the text, which is what a person means by a version. Every `DocumentRevisions` row is indexed, because each save is a text change.
- ✅ **Queued, then flushed just before commit** (`DataServiceBase.QueueSearch` / `FlushSearchAsync`). The write sites (create, edit, save document, universe create, import) queue what they add; one flush writes the rows after the whole write succeeded. This ordering is required, not tidy: a new universe's content is written *before* its owner's `UniverseAccess` row (the recompute is last, A.11), and row-level security would silently skip an `UPDATE` of `SearchVector` until that row exists. The PostgreSQL index write also checks that it updated every row it was given and throws if not, so a gap in the index can't hide.
- ✅ **IDs out of SQL, content in C# (A.13 rule 3).** The database matches and ranks and returns revision IDs only; `SearchService` loads the rows through `IContentProtector`, applies the type scope and the latest/deleted rules, and builds the excerpt in C# (`SearchExcerpt`). So the plan's `snippet()` / `ts_headline()` are *not* used: they would read a content column in SQL and couldn't work in an encrypted universe. The cost is loading the page's document text (at most `Take`, default 100, per list). The excerpt marks the typed words (and the word without a common ending, so "walked" marks "walking"); it can miss a stem it can't derive, and then shows the start of the text.
- ✅ **The text pipeline: one function for both providers (`SearchText`).** Neither database's own parser decides what a word is, because they disagreed (PostgreSQL's English configuration drops stop words such as "will", "just" and "own" so a character named Will couldn't be found, reads `cat/dog` and `Dr.Smith` as a path and a host name, and drops `<whispers>` as a tag, and had no way to find "walking" from "walki"). The app turns text into **words**: Unicode-decompose, drop accents (a typed or pasted combining accent is dropped like a precomposed one, so "résumé" finds "resume" however either was written), lower-case, and treat everything that isn't a letter or a digit as a space; a word is cut at 64 characters. The **index text** (`SearchText.IndexText`) is each word followed by its Porter stem when that differs (`PorterStemmer`, English, in C#; "walked" and "walking" are both indexed as "walk"), cut at 600,000 UTF-8 bytes on a whole word. SQLite indexes it with `unicode61` and PostgreSQL with `to_tsvector('simple', …)`, which only have to split on spaces: no stop words, no dictionary, nothing to differ. This is also what A.13 wants (derived values in C#, an encrypted universe can build its own index) and it makes **the set of results the same on both providers** for the same text; only the order of results differs (the providers rank differently).
- ✅ **One query grammar on both providers** (`SearchTerms`). The typed text goes through the same words function: at most 12 words; every word must match, in any order, as typed or by its stem ("walked" finds "walking"), and the last word also matches the start of a longer word as typed, so a result list fills in while someone types ("walki" finds "walking"). Nothing typed can reach FTS5 or `to_tsquery` syntax (only letters and digits survive, and the query is built from them: `("dragons" OR "dragon") AND ("walking"* OR "walk")` on SQLite, `('dragons' | 'dragon') & ('walking':* | 'walk')` on PostgreSQL). Phrases, "or", exclusion and field-specific search are ⏳.
- ✅ **Ranking and weights.** SQLite `bm25()` (name weighted 10 to description 1), PostgreSQL `ts_rank_cd` (name `A`, description `B`); ties are ordered by revision ID so reading on in pages never repeats or skips a match. Ranks differ between providers, so the *order* of results can too; the *set* of results does not, for the same text.
- ✅ **Limits.** Matches are read from the database in pages of 2,000, best first, and filtered in C# (the type scope, live nodes, latest text: structure the index can't judge) until `SearchService.MaxMatches` (2,000) qualify, the matches run out, or 20,000 have been read; so a few live matches are found even among thousands of old revisions with the same word (a name's old revisions are indexed too). `TotalDocuments` / `TotalNames` count what qualified; when reading stopped early the count is at least `MaxMatches`, which is what makes the page say the list was cut. A document's index text is cut at 600,000 UTF-8 bytes on a whole word, which keeps its `tsvector` (about as large as its text, even if no word repeats) under PostgreSQL's 1 MB limit; as a guard, PostgreSQL writes the index in a savepoint and a row it refuses (SQLSTATE 54000) is left without a search row instead of failing the user's save. The universe's own root name isn't a result.
- ✅ **Scope.** `SearchRequest.NodeTypeIds` limits hits to node types (the F-60.1 checkboxes; the page maps them from `SystemKey`s), `IncludeDocuments` / `IncludeNames` choose the tabs, `AllVersions` is F-60.5.
- ✅ **Access.** The Viewer role is required; on the server the queries run under row-level security as well (tested as a Viewer and as a stranger). `IUniverseCapabilities.FullTextSearch` denied returns no hits and the reason (`UnavailableReason`), and writes no index rows.
- ✅ **Existing data and rebuilding.** `Universes.SearchIndexVersion` is the version of the text pipeline a universe's index was written with (`SearchText.IndexVersion`; a new universe is created at the current one). At start-up, after the migrations, `DatabaseInitializer` runs `SearchIndexService.RebuildStaleAsync`: for every universe below the current version it empties the index and writes it again from the stored text (read through `IContentProtector`, applying the changed-text rule), in one transaction under the universe's write lock, as the schema owner so row-level security hides nothing. Change the words function, the stemmer or the index text and raise the version: the next start rebuilds. The `Search` migrations' own SQL backfill (the English configuration, no pipeline) is superseded by this. A universe that doesn't allow search ends up with no rows, as a save would leave it. F-112 builds its own index the same way.
- ✅ **Universe delete.** PostgreSQL's rows go with the revisions; SQLite's FTS rows are deleted by `ReunionDbContext.DeleteSearchRowsAsync`.
- ⏳ **English only** (the stemmer is Porter's English one), as TRWEdit3; the per-universe `SearchLanguage` setting isn't built. Chinese and Japanese text has no spaces, so a run of characters is one word and can only be found by the start of that run. ⏳ A button for "rebuild the index" (the rebuild exists, `SearchIndexService.RebuildAsync`, but only start-up calls it). ⏳ The excerpt marks the typed words in the original text, so a hit found through an accent ("cafe" for "café") or a stem it can't derive shows the start of the text without a mark.
- ⚠️ **Unverified: PostgreSQL may not use the GIN index under row-level security.** The Phase 7 review found that `ts_match_vq` isn't leakproof, so with the policies of A.11 on the planner may have to check the policy before the index condition. In the reviewer's 20,000-row mock a query took 0.07 ms as the table owner and 80 ms as `reunion_app`; that was a mock, and it has *not* been measured here on real data or with the real policies. If search is slow on a large server, this is the first place to look (a `SECURITY DEFINER` function that filters by universe, or a policy the planner can use, are the ways out). The assumption in R-12 that GIN keeps search fast on the server is therefore not yet shown. To do: an `EXPLAIN` test on a seeded PostgreSQL universe as `reunion_app`.
- ✅ **The search page (F-60.1–3, F-103).** A tool page at `universe/{id}/search`, opened from a **Search** button at the end of the top bar (the Tools menu joins it with the other tools). Its whole state is in the address, so a search can be bookmarked, opened in a tab and refreshed: `?q=` the text, `scope=` node type keys, `all=true`, `docs=false`, `names=false`; only what differs from the defaults is written (`SearchForm`). Typing runs the search a moment after the last key (`EditorTimings.SearchDelay`, 350 ms) and *replaces* the history entry, so Back still goes to the view you came from. A key in `scope` that names no type of this universe is ignored and the page says so.
  - **Scope checkboxes** come from the structure (`UniverseModel.SearchScope`): the node types grouped under the view that lists them (Classic: Text Library, Reference Topics, Scratchpad), in the structure's order. The universe root and the types that only ever appear as a planning document are not offered, because a planning document counts for its owner's type (a series' outline is found by checking *Series*); Story Text counts as itself. Structural, never name-based, so a universe with its own types gets its own checkboxes. The TRWEdit3 "General" group is therefore gone: the Documents and Names and Descriptions *tabs* already cover it.
  - **Where it sits (F-60.2).** Every hit shows its path above the excerpt, from the view that lists it down to its parent: "Text Library › Series Stormlight › Book Oathbringer › Chapter Prologue" for a scene, "Scratchpad" for a scratchpad topic, "Text Library › Series Stormlight" for the series' planning document (a document or Story Text ends at its owner; the hit itself is the title). Each step links to where it is listed. Built in C# (`UniverseModel.SearchPath`) from the live tree, so a *deleted* item, which isn't in it, shows no path, only its "Deleted" badge; ⏳ its last known place needs the parent kept with the hit (belongs with the delete log, F-91).
  - **Results.** Two lists in tabs with their counts, *Documents* and *Names and descriptions*, which move to the other tab when this one is empty and that one is not. A document hit shows its display name (e.g. "Series Stormlight - Outline"), an excerpt with the matches marked and the date that version was saved; the latest version of a live document opens as any document does (`DocumentLink`), an older one opens in the history viewer at that revision (read-only, F-60.5). A name hit shows the type, links to the node in its view (`UniverseModel.NodeUrl`) and shows the description around the match. Older versions and deleted items are badged ("Older version", "Deleted"); a deleted item has nothing to open. Excerpts are drawn as text with `<mark>`, never as markup. Lists show 100 and "Show more" adds 100; when a list was cut at 2,000 the page says only the best were kept.
  - **Tested:** `SearchFormTests` (the address, the request, the scope groups on Classic) and `SearchPageTests` (bUnit on a real SQLite database: both tabs, typing, the address, scope, older versions, deleted items, show more), and checked by hand in the web host on SQLite at desktop and phone width. ⏳ Not checked by hand against PostgreSQL with two users, and the page isn't tried in the MAUI and Linux hosts (it only uses what the other pages use).
- ✅ **Phase 7 is complete:** search (F-60), delete log and undelete (F-91, W-10), time-travel view (F-108), historical library (F-92), draft manager (F-90) and restore version (F-47.5) are all built.

## A.9 Built-in templates

Built-in templates ship with the app as embedded `UniverseStructure` definitions (A.12) and are written to `UniverseTemplates` on startup (`IsBuiltIn = true`). Two are built in.

### TRWEdit3 Classic (`trwedit3Classic`)
Reproduces TRWEdit3's layout; the `.trw3` importer always uses it (B.4).

**Views:**

| Key | Name | Kind | SortOrder | Top-level types | Filter |
|---|---|---|---|---|---|
| `textLibrary` | Text Library | Tree | 1 | series | — |
| `referenceTopics` | Reference Topics | TabbedLists | 2 | person, place, item, event, faction, concept | `appearsIn` (by Book, F-23) |
| `scratchpad` | Scratchpad | List | 3 | topic | — |

**Node types** (colors from TRWEdit3's defaults; default tag 0/0/0/0 for all):

| SystemKey | Name / Plural | DefaultNewName | HasDocument | View | SortOrder | ColorHex | ManuscriptRole | IsSystem |
|---|---|---|---|---|---|---|---|---|
| `universe` | Universe / Universes | (universe name) | no | — (root) | 0 | — | None | yes |
| `series` | Series / Series | New Series | no | textLibrary | 1 | `#FFBB6655` | None | no |
| `book` | Book / Books | New Book | no | — (nested) | 2 | `#FFCC8877` | Manuscript | no |
| `chapter` | Chapter / Chapters | New Chapter | no | — (nested) | 3 | `#FFEEAA99` | Chapter | no |
| `scene` | Scene / Scenes | New Scene | no | — (nested) | 4 | `#FFFFCCBB` | Section | no |
| `storyText` | Story Text / Story Texts | Story Text | **yes** | — (Edit button on its scene) | 5 | `#FFFFCCBB` | Text | yes |
| `person` | Person / People | New Person | no | referenceTopics | 1 | `#859900` | None | no |
| `place` | Place / Places | New Place | no | referenceTopics | 2 | `#2AA198` | None | no |
| `item` | Item / Items | New Item | no | referenceTopics | 3 | `#CB4B16` | None | no |
| `event` | Event / Events | New Event | no | referenceTopics | 4 | `#DC322F` | None | no |
| `faction` | Faction / Factions | New Faction | no | referenceTopics | 5 | `#B58900` | None | no |
| `concept` | Concept / Concepts | New Concept | no | referenceTopics | 6 | `#839496` | None | no |
| `topic` | Topic / Topics | New Topic | no | scratchpad | 1 | `#90EE90` | None | no |
| `planningDocument` | Planning Document / Planning Documents | New Document | **yes** | — (documents panel) | 1 | `#D2B48C` | None | yes |

TRWEdit3's tab order was People, Places, Items, Events, Factions, Concepts, which these `SortOrder` values reproduce. `New Topic` deliberately fixes TRWEdit3's "New Document" bug for topics.

**Child rules** (all `Manual` ordering):

| Parent | Child | Min | Max | AutoCreate | ChildDisplay | CreateLabel |
|---|---|---|---|---|---|---|
| universe | series | 0 | ∞ | no | Nested | Create Series below |
| series | book | 0 | ∞ | no | Nested | Create Book below |
| book | chapter | 0 | ∞ | no | Nested | Create Chapter below |
| chapter | scene | 0 | ∞ | no | Nested | Create Scene below |
| scene | storyText | **1** | **1** | **yes** | **EditButton** | — |
| universe | person, place, item, event, faction, concept (one rule each) | 0 | ∞ | no | Nested | Create New Person, … |
| universe | topic | 0 | ∞ | no | Nested | Create New Topic |
| series, book, chapter, scene, person, place, item, event, faction, concept, topic (one rule each) | planningDocument | 0 | ∞ | no | **DocumentsPanel** | Create New Planning Document |

No Topic → Topic rule: the Scratchpad stays flat, as in TRWEdit3.

**Reference types:**

| SystemKey | Name | ForwardLabel | ReverseLabel | Rules (source → target) |
|---|---|---|---|---|
| `crossReference` | Cross-reference | references | referenced by | storyText → any; planningDocument → any |
| `appearsIn` | Appears in | appears in | features | person, place, item, event, faction, concept → book |

**Tag palette** (slot: color): 0 `#FFFFFF`, 1 `#FF0000`, 2 `#FF9900`, 3 `#FFFF00`, 4 `#00CC00`, 5 `#0000FF`, 6 `#9900FF`, 7 `#FF00FF`, 8 `#777777`, 9 `#000000`.

**Universe settings:**

| Key | Default | Used by |
|---|---|---|
| `IsProtected` | `false` | F-05 production protection |
| `ManuscriptAuthorName` | `""` (prompt on first export) | F-17 title page |
| `WordsPerPage` | `350` | F-45, F-47, F-80 |
| `WordsPerMinute` | `357` | F-45 read time, F-80 |
| `TypicalBookLength` | `100000` | F-80 assumptions |
| `SearchLanguage` | `english` | A.8 |

Settings have types, checked by the settings service and by template validation: `IsProtected` is `true`/`false`; `WordsPerPage`, `WordsPerMinute` and `TypicalBookLength` are positive integers (invariant culture); `SearchLanguage` is one of the supported languages; `ManuscriptAuthorName` is any text. ⏳ Decide whether unknown keys are refused (Phase 2 accepts any key and any value).

### Blank (`blank`)
A starting point for building a structure in Advanced settings.
- **Views:** one Tree view, `main` ("Main").
- **Node types:** `universe` (root) and `planningDocument` (as above), plus nothing else; the creator adds types in Advanced settings.
- **Child rules:** universe → planningDocument (DocumentsPanel), so the universe itself can hold notes.
- **Reference types:** `crossReference` (planningDocument → any).
- **Tag palette and settings:** the same defaults as TRWEdit3 Classic.

### History and Politics (`history`)
For real-world history, or any world with people, factions, places and a chronology. Built from a seeded American Revolutionary War universe (101 people, 13 factions, 57 places, 179 campaigns and events); the template holds the structure only, never that content.
- **Views:** `main` ("Timeline", a Tree that filters by *Involved in*) and `peopleAndPlaces` (tabbed lists).
- **Node types:** `person` (period: lifespan), `faction` (period), `place` (no dates), `campaign` (period) and `event` (period), both in the Timeline; `biography` (a document, created automatically under each person behind an Edit button). Plus `universe` and `planningDocument` as everywhere.
- **Child rules:** the universe holds people, factions and places (alphabetical) and campaigns and events (by date); a campaign holds events; an event holds events (phases of a battle, steps of a treaty); every type holds planning documents.
- **Reference types:** *Member of*, *Leader of* (person → faction; directional, timed), *Allied with* and *Opposed to* (person–person and faction–faction; timed), *Involved in* and *Commanded* (person or faction → event or campaign), *Took place at* (event or campaign → place), *Based at* (person or faction → place; timed), *Led to* (event or campaign → event or campaign).
- **Tag palette and settings:** the same defaults as TRWEdit3 Classic.

## A.10 Download / upload format (W-13, W-08)

A universe download is a **single SQLite file using exactly this schema**. It contains one universe and everything that belongs to it: configuration, nodes, all revisions, references, settings, palette, version tags, and the users referenced by `EditedBy`/`CreatedBy` (as `Id` + `DisplayName` only). Autosaves, user preferences, `UniverseTemplates`, and all [access-control tables](#access-control-server-only) (groups, grants, invites, Identity data) are excluded. The universe's own structure (views, types, rules) is included, as with all its configuration. `Universes.OwnerUserId` is kept. The local app opens the file directly. Re-upload merge rules are deferred (W-13.4).

## A.11 Row-level security (PostgreSQL)

The server enforces W-03 in the database as a **backstop** behind the app's own access checks (Q-11). It catches app bugs: a missed EF filter, raw SQL (the recursive tree query in A.5 and full-text search in A.8 bypass EF's global filters), or a new code path without an access check. It does **not** protect against a compromised app server or root on the container, because the app tells the database who the user is. SQLite (local single-user apps) has no RLS and doesn't need it.

**Roles.**
- The database's owner (an ordinary login role, **not** a superuser, with `CREATEROLE` for the first migration) owns the schema and runs migrations. The server connects as it, and `SET ROLE reunion_app` on every connection except a migration's.
- `reunion_app` is a `NOLOGIN` role that the policies are written for: not a superuser, no `BYPASSRLS`, so they always apply to it. Tables use `ENABLE ROW LEVEL SECURITY` and **not** `FORCE` (the definer functions run as the owner and must see past the policies). The startup check (`PostgresRowSecurity.VerifyEnforcedAsync`) stops the server if the connection is a superuser, has `BYPASSRLS`, **is or acts as the role that owns the tables**, or if any table of the app lacks row-level security (a new table needs its policy).
- `reunion_app` is a role of the whole PostgreSQL server, not of one database, so the migration also does `REVOKE CONNECT ON DATABASE ... FROM PUBLIC`: another installation's owner (also a member of it) can't connect here and `SET ROLE` to it. Only the owner and the superuser connect. EXECUTE on the access functions is the role's alone, and it has no rights on the sign-in tables or the migration history (the Server project revokes those after migrating Identity).
- `SET ROLE` can be undone by any SQL that runs on the app's connection (`RESET ROLE`). The policies are a backstop against a missed check, not a sandbox for code that runs arbitrary SQL.

**Session identity.**
- An EF Core `DbConnectionInterceptor` runs `SELECT set_config('app.user_id', @userId, false), set_config('app.is_admin', @isAdmin, false)` every time a connection is opened. Blazor Server code uses a short-lived `DbContext` per operation (`IDbContextFactory`), so the values are always current.
- Policies read them with `current_setting('app.user_id', true)`. **If the setting is missing, it's NULL and every policy returns no rows**: forgetting to set it fails closed.
- Background jobs (import, exports, statistics) run under the requesting user's identity. Maintenance tasks that legitimately need everything (migrations, backups) connect as `reunion_owner`.

**Policies** (sketch; `uid` = `current_setting('app.user_id', true)::uuid`):

| Table(s) | Command | Policy |
|---|---|---|
| Content tables: `Nodes`, `NodeRevisions`, `DocumentRevisions`, `NodeReferences`, `DocumentVersionTags`, `UniverseSettings`, `TagPalette`, and the structure tables `UniverseViews`, `NodeTypes`, `NodeTypeChildRules` (via `NodeTypes`), `ReferenceTypes`, `ReferenceTypeRules` (via `ReferenceTypes`) | `SELECT` | `UniverseId IN (SELECT UniverseId FROM UniverseAccess WHERE UserId = uid)` |
| Content tables | `INSERT`, `UPDATE` | `WITH CHECK` / `USING`: the same lookup with `Role >= 2` (Editor) |
| `UniverseSettings`, `TagPalette` | `INSERT`, `UPDATE` | `Role >= 3` (Manager) |
| Structure tables | `INSERT` | The universe's Owner (`Role = 4`, needed while creating the universe) or admin |
| Structure tables | `UPDATE` | Admin only (F-111) |
| `UniverseTemplates` | `SELECT` / write | Every signed-in user can read; only admins write (built-ins are written by the startup refresh, which connects as `reunion_owner`) |
| `DocumentAutoSaves` | all | `UserId = uid` **and** the universe is readable |
| `Universes` | `SELECT` | readable via `UniverseAccess`, **or** `current_setting('app.is_admin', true) = 'true'`. Admins see every universe's row (metadata), but the content-table policies have no admin exception, so content stays hidden until an audited self-grant adds a `UniverseAccess` row (W-03.6). **Deleting a universe** (A.4) needs every row of it, which those policies hide from an admin without access, so it runs as a `SECURITY DEFINER` function owned by `reunion_owner` that checks `app.is_admin` itself. ⏳ The universe's *name* isn't in this row: it's on the root node's `NodeRevisions` (a content table, and encrypted under F-112), so this policy doesn't let admins see names (Q-12). |
| `UniverseGrants` | `SELECT` / write | readable universes, or admin; writes need `Role >= 3` or admin |
| `UniverseAccess` | `SELECT` | `UserId = uid`, or admin. Written only by the access-recompute step (same transaction as the change that caused it), implemented as a `SECURITY DEFINER` function owned by `reunion_owner`, because it must read other users' grants and memberships. The function checks that the caller may make the change that triggered it. |
| `Groups`, `GroupMemberships`, `Invites`, `ServerSettings`, Identity tables | as needed | Admin, group admins for their own groups, and each user's own rows |

**Why this shape.**
- **One source of truth:** `UniverseAccess` holds the result of the W-03.4 rule, so the app's access service, EF Core query filters, and the RLS policies all read the same table and can't disagree.
- **Fast:** each query does one indexed lookup in `UniverseAccess` (PostgreSQL turns the `IN (SELECT …)` into a semi-join); evaluating the full grant rules per row would be far slower. The denormalized `UniverseId` on content tables avoids joining through `Nodes`.
- **Portable model:** the EF model stays provider-neutral; the role setup, `ENABLE ROW LEVEL SECURITY`, and `CREATE POLICY` statements live only in the PostgreSQL migrations assembly (R-14).

**Admin-only structure reads** (F-111.1) are an app-level rule: normal users must be able to read their universe's structure rows, because the UI is built from them. The app simply doesn't offer structure screens to non-admins.

**Tests** (with `Testcontainers.PostgreSql`): a user without access gets zero rows from another user's private universe through EF *and* through raw SQL; a connection without `app.user_id` gets zero rows from every content table; a Viewer can't write; an admin sees universe metadata but no content until self-granting; revoking a grant or group membership removes access in the same transaction.

## A.12 Universe structures and templates

**`UniverseStructure`** is one C# model (in `Core`) for a universe's whole configuration (F-110.1). It's used for every structure operation: template → new universe, Advanced settings editing, copying another universe's structure, saving a universe as a template, admin structure editing, and the importer.

**Contents** (serialized as JSON in `UniverseTemplates.Definition`):
- `views[]`: `key`, `name`, `icon`, `sortOrder`, `kind`, `filterReferenceTypeKey`.
- `nodeTypes[]`: `key`, `systemKey`, `isSystem`, names, `hasDocument`, `viewKey`, `sortOrder`, appearance, default tag, `manuscriptRole`.
- `childRules[]`: `parentKey`, `childKey`, `min`, `max`, `autoCreate`, `ordering`, `childDisplay`, `createLabel`, appearance overrides.
- `referenceTypes[]` and `referenceRules[]`: `key`, `systemKey`, labels, appearance; rules by source/target type key (null = any).
- `tagPalette[10]` and `settings{}`: defaults copied into the new universe.
- Everything references other parts by **template-local keys**, never by database IDs. Creating a universe generates fresh UUIDv7 IDs and maps keys to them; saving a universe as a template maps IDs back to keys.

**Validation** (on every save of a template, before creating a universe, and on admin structure edits):
1. Exactly one node type with `systemKey = universe`; it has no view and is never a child.
2. Every key reference (view, type, reference type) resolves; keys are unique within their list.
3. Every node type is reachable: it has a view, or is the child in at least one rule.
4. `EditButton` rules have `max = 1` and a document-bearing child type; `min <= max`.
5. **No auto-create cycles:** following rules with `autoCreate` and `min > 0` from any type must never return to a type already on the path (otherwise creating a node would create children forever).
6. `Nested` rules under a type whose top-level view isn't a Tree are reported as warnings (they have no effect).
7. A view's `filterReferenceTypeKey` must name a reference type in the structure.

**Applying a structure to an existing universe** (admin edits, F-111) never deletes rows that history refers to: removed views, types, and reference types are archived (Q-02).

**Decided in Phase 8 planning (2026-12-15):**
- **Removing rules:** `NodeTypeChildRules` and `ReferenceTypeRules` get `IsArchived` (both providers' migrations). An archived rule blocks new placements, creates and references; nodes already placed keep its display, ordering and label, so views and "as of" reads don't change. Re-adding the same parent → child pair un-archives its row (the pair is unique). Rules are never deleted, so no delete policy is needed. `ToStructure` leaves archived rules out, like archived views and types.
- **Archiving a view or type that has live nodes** is allowed. The editor shows how many live nodes it affects and asks to confirm. The nodes stay intact and stay reachable through search, the delete log and "view as of a date"; unarchiving brings the tab back. Validation runs on the live (non-archived) structure, so an archive that leaves a live type unreachable is refused (`unreachable`). System types can't be archived.
- **Concurrent structure edits:** `Universes.StructureVersion` (int) is bumped by every structure edit. The editor loads with the version it saw and saves with it; a mismatch is refused ("someone else changed this, reload"). The save calls `LockAsync` right after beginning its transaction, and the check runs after the lock. Templates use `UpdatedAt` as the token. Tests cover two concurrent edits like `ConcurrencyTests`.

**Built-in definitions** live as embedded resources; on startup the app writes or refreshes the `IsBuiltIn` rows from them (connecting as `reunion_owner` on PostgreSQL). Changes to the definition format bump `DefinitionVersion`, and the app upgrades older stored definitions when reading them.

## A.13 Encryption readiness (for F-112)

Encrypted universes (F-112) are a later nice-to-have. These rules apply **from Phase 2 on** so they can be added without a rewrite. Each rule is cheap to follow now and expensive to retrofit.

**Rules for every phase:**
1. **One seam for content.** Every read and write of a *content column* goes through `IContentProtector` (interface in `Core`), called by the data services with the row's `UniverseId`. Until F-112 exists, the only implementation passes values through unchanged. Content columns are `NodeRevisions.Name` / `Description`, `DocumentRevisions.ContentHtml` / `PlainText`, `DocumentVersionTags.Text`, and `DocumentAutoSaves.ContentHtml`. UI code never reads content rows directly. ⏳ Other user-entered text isn't covered yet and would stay readable in an encrypted universe: `TagPalette.Label`, the `ManuscriptAuthorName` setting, and the structure's names and labels (`NodeTypes`, `UniverseViews`, `ReferenceTypes`, `NodeTypeChildRules.CreateLabel`). Decide before F-112 whether each is content.
2. **Encryption happens in services, not EF value converters.** Converters are synchronous and can't tell which universe's key to use.
3. **No SQL looks inside content columns.** No `ORDER BY Name`, `LIKE`, unique indexes, `CHECK` constraints, collations, or database functions over them:
   - Alphabetical lists sort in C# (A.5).
   - Type-ahead pickers (F-104) and search go through the search abstraction (A.8).
   - Raw SQL such as the recursive CTE in A.5 may *return* content columns, but the service passes them through `IContentProtector` before use.
4. **Derived values are computed in C# at save time** from plaintext and stored as plain numbers or index rows: word count (R-13), plain text, search index (A.8). An encrypted universe can then keep its statistics and skip the index.
5. **Content columns stay `text`.** Ciphertext would be stored as text in the same columns: a version prefix, then base64 (`enc:v1:{keyVersion}:…`). No column type changes are needed later.
6. **A per-session key ring.** The current-user abstraction (Phase 2) includes an `IUserKeyRing` scoped to the user's session (Blazor circuit). It's empty until F-112. Background jobs already run as the requesting user (A.11), so they would use that user's key ring.
7. **All grant changes go through one access service** (they already do, for the `UniverseAccess` recompute, A.11), so a later "wrap the universe key for the new user" step has one place to hook in.
8. **Never log content values.** That includes exceptions and EF's sensitive-data logging, which stays off outside development.
9. **One capability check for features encryption turns off.** `IUniverseCapabilities` (in `Core`) answers per universe whether it allows group grants, Everyone grants, admin self-grants, full-text search, downloads, and admin password-reset recovery (F-112.5). It returns "allowed" for everything until F-112 exists. Both the UI (to hide or disable with a reason) and the services (to reject) use it, so those features never test encryption themselves.

**Schema that F-112 would add** (not built now):
- `UserKeys`: `UserId`, `PublicKey`, `EncryptedPrivateKey`, `KdfAlgorithm`, `KdfParameters`, `CreatedAt`.
- `UniverseKeys`: `UniverseId`, `UserId`, `KeyVersion`, `WrappedKey`, `WrappedBy`, `CreatedAt`; one row per user with access per key version.
- `Universes.IsEncrypted` and `Universes.CurrentKeyVersion`.
- Each content row records which key version encrypted it inside its `enc:v1:{keyVersion}:` prefix, so no extra column is needed.
- Group and Everyone grants are rejected for encrypted universes by the access service (rule 9). PostgreSQL could also enforce it with a trigger on `UniverseGrants`.
- Downloads (A.10) are turned off for encrypted universes, so the file format doesn't change.

---

# Appendix B — Importing TRWEdit3 (`.trw3`) Files

Reference code in the TRWEdit repository: `TRWEdit.Database/CreationScripts.cs` (table definitions), `DatabaseCreator.cs` (version upgrades), `DatabaseObject.cs` (table names and enums), and `OldImplementation/*` (how rows were read and written). This appendix summarizes what an importer needs.

## B.1 Opening the file
- SQLite, optionally **SQLCipher-encrypted** (password entered at open; blank = unencrypted). A wrong password fails with SQLite error 26 (`SQLITE_NOTADB`).
- `dbInfo(keyName, keyValue)`: `version` (expect `3.1.4`; older files were upgraded in steps from 1.1 to 3.1.4, see `DatabaseCreator.cs`). The mere **presence** of a `beCareful` row means `IsProtected = true` (F-05).
- Accept both `.trw3` and `.trwedit` extensions. Open read-only from an isolated temporary copy.
- Timestamps were written from `DateTime.UtcNow` via Microsoft.Data.Sqlite (TEXT, `yyyy-MM-dd HH:mm:ss.FFFFFFF`); read them as UTC.

## B.2 Legacy row model
Every legacy table is append-only. `id` is the **row/revision** ID; `<table>Id` (e.g. `booksId`) is the **logical** ID, unique **only within that table** (IDs start at 0 in each table). A change inserts a new row with the same logical ID; `active = 0` marks deletion. The latest row per logical ID (highest `id`) is current. Parent FKs pin a parent *row* (`parent<table>Row`) plus the parent's logical ID; **resolve parents by logical ID**.

## B.3 Legacy tables → new model

| Legacy table | Columns of interest | Becomes |
|---|---|---|
| `series` | `seriesId`, `name`, `desc`, `tag`, `sort`, `editTime`, `active` | `series` nodes under the universe root |
| `books` | `booksId`, `seriesId` (parent), same columns | `book` nodes |
| `chapters` | `chaptersId`, `booksId` (parent) | `chapter` nodes |
| `scenes` | `scenesId`, `chaptersId` (parent) | `scene` nodes |
| `concepts` | `conceptsId`, `conceptType` | Node type by `conceptType`: `0` Concept, `1` Person, `2` Place, `3` Item, **`4` Faction, `5` Event** |
| `scratchpads` | `scratchpadsId` | `topic` nodes |
| `seriesDocMap`, `booksDocMap`, `chaptersDocMap`, `scenesDocMap`, `conceptsDocMap`, `scratchpadsDocMap` | `<table>Id` (owner), `documentsId`, `purpose`, `docName`, `sort`, `editTime`, `active` | One document-bearing node per `documentsId`: **`purpose = 0` (StoryText) → `storyText` node** under the scene; any other purpose (`1` SeriesPlans, `2` BookPlans, `3` ChapterPlans, `4` ScenePlans, `5` ScratchpadDoc, `6` ConceptPlans) → `planningDocument` node under the owner. The docMap rows' history (renames, deletions) becomes that node's `NodeRevisions` (`Name = docName`). |
| `documents` | `id` (revision), `documentsId` (logical), `editTime` | `DocumentRevisions` of the node mapped from `documentsId` |
| `document_search` (FTS5) | `rowid` = `documents.id`, `document` (HTML) | `ContentHtml` for that revision. The contents live **only** here. |
| `docVersionTags` | `documentsId` (**= `documents.id`, the revision row**), `text`, `editTime`, `active` | `DocumentVersionTags` on that revision; the latest row per revision wins |
| `docAutoSave` | — | **Not imported** (Q-04) |
| `crossReferences` | `documentsId` (source document, logical), then exactly one target: an object pair (`seriesRowID`/`seriesId`, `booksRowID`/`booksId`, `chaptersRowID`/`chaptersId`, `scenesRowID`/`scenesId`, `conceptsRowID`/`conceptsId`, `scratchpadsRowID`/`scratchpadsId`) or a document pair (`<table>DocMapId`/`<table>DocMapDocumentID`); `editTime`, `active` | `NodeReferences` of type `crossReference` from the source document's node to the target object's node, or to the target document's node. Each (source, target) pair's history becomes link lifetimes. |
| `conceptBookLink` | `conceptsId`, `booksId`, `editTime`, `active` | `NodeReferences` of type `appearsIn` (concept → book), with history |
| `appStyles` | `tag` (key) and `value`. Keys: `Concept`, `Person`, `Place`, `Item`, `Faction`, `Event`, `Series`, `Book`, `Chapter`, `Scene`, `InvalidConcept`, `TagCategory0`–`TagCategory9`, `Category{PlotElement,Concept,Scratchpad,PlotElementDoc,ConceptDoc,ScratchpadDoc}{Foreground,Background}` | Type keys → `NodeTypes.ColorHex`; `TagCategoryN` → `TagPalette` slot N; `Category…` keys are UI chrome (ignore, or use as reference-type appearance) |
| `dbInfo` | Key/value rows (`keyName`, `keyValue`): `version`, `beCareful` | `version` is checked (W-07.3); `beCareful = 1` → `UniverseSettings.IsProtected` |

## B.4 Algorithm
1. Create the universe from the built-in **TRWEdit3 Classic** template (A.9), named after the file. The importer relies on that template's `SystemKey`s (`series`, `person`, `storyText`, …), so it always uses the built-in definition, never an edited copy.
2. Build a map **`(legacy table, logical ID) → new node GUID`** for every object table and for every docMap `documentsId`.
3. For each logical object, read its rows **ordered by `id`**. Each row becomes a revision: `ValidFrom = editTime` (clamped so it always increases), `ValidTo` = the next row's `ValidFrom`, and the last row stays open. `active = 0` → tombstone (`IsDeleted = true`). Parent = the mapped node of the parent's logical ID (series → universe root; story text and planning documents → their owner).
4. Tags: decode the legacy int as `fill = tag % 10`, `stroke = (tag / 10) % 10`, `shape = (tag / 100) % 10`, `background = (tag / 1000) % 10`.
5. Sort: within each parent, order siblings by legacy `sort` (then `id`) and assign evenly spaced fractional keys (`NKeysBetween(null, null, n)`). Assign once from the final order and reuse each node's key in its historical revisions; TRWEdit3's past sibling orders aren't worth reconstructing.
6. Documents: for each `documentsId`, read its `documents` rows by `id`, join `document_search` for the HTML, normalize and sanitize the HTML (F-41.3), compute `PlainText` and `WordCount`, and write `DocumentRevisions` with the same validity scheme.
7. References: group `crossReferences` and `conceptBookLink` rows by (source, target) and replay their `active` flags in `id` order into link lifetimes.
8. Attribute every imported row to the importing user.
9. Write an import report: counts per type, skipped or unmappable rows, and total story word count before vs after.

**Known legacy quirks:** autosaves can exist for documents whose owner is inactive (ignored, since autosaves aren't imported); each scene should have exactly one StoryText docMap (report violations); logical IDs restart at 0 in each table, so never mix them across tables.

---

# Appendix C — Superseded ReunionEditor schema (for the record)

The `ReunionEditor.LocalDb` project (an Uno Platform solution, to be deleted) contained an early EF Core version of the node schema. TRWEdit's experimental "v4" layer (`TRWEdit.Database/EfCore/*`, `UsesV4Schema`) uses the same tables. It is **superseded by Appendix A** and listed here only so nothing is lost.

| Table | Columns |
|---|---|
| `DocumentNodes` | `Id` (row), `NodeId` (logical, allocated `MAX+1` per type), `NodeType` (int), `ParentRowId`, `ParentNodeId`, `Name`, `Desc`, `Tag`, `Sort`, `DocumentRowId`, `DocumentId`, `EditTime`, `Active` |
| `DocumentNodeType` | `Id`, `NodeName`, `SupportsDirectDocument` |
| `DocumentChildrenTypes` | `Id`, `NodeType`, `ChildNodeType` |
| `DocumentNodeReferences` | `Id`, `NodeArowId`, `NodeAid`, `NodeBrowId`, `NodeBid`, `EditTime`, `Active` |
| `Documents` (`NodeDocument`) | `Id` (revision), `DocumentsId` (logical), `EditTime`, `Document` |

The v4 layer's node-type numbers: `0` Universe (not stored), `1` Series, `2` Book, `3` Chapter, `4` Scene, `5` Concept, `6` Person, `7` Place, `8` Item, `9` Faction, `10` Event (`ReferenceConceptType + 5`), `11` Topic, `12` Document (planning and story text documents, as child nodes). Concept-book links were stored in `DocumentNodeReferences`; cross-references were never implemented. Real `.trw3` files use the v3 tables in Appendix B, so an importer for the v4 layout is only needed if such files turn up.
