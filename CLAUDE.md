# ReunionLiteraryEditor

A Blazor rewrite of TRWEdit3 (a WPF novel-planning and writing app): one shared Razor UI hosted as a
self-hosted multi-user web server (PostgreSQL) and as local MAUI Blazor Hybrid apps (SQLite) on
Windows, Android and Linux.

## Where decisions live
- `docs/WebFeatureList.md` is the source of truth: features (F-xx), web capabilities (W-xx), schema
  recommendations (R-xx), the tech stack, the implementation phases, and the schema spec (Appendix A).
  Read the relevant section before changing behavior, and record new decisions there.
- `docs/DevEnvironmentSetup.md`: setting up Windows, WSL, Android and the Linux VM.
- Phase 0 spike code is on the `spike/phase0` branch only. Never merge it.

## The developer
- Works in C# and has no JavaScript experience. Everything must be readable and debuggable in C#:
  Blazor and NuGet components; JavaScript only inside maintained components or as a few lines of interop.
- "No data leaves the network": no CDNs, telemetry, or outbound calls by default.

## Layout and build
- `ReunionLiterary.slnx`; projects in `src/`, tests in `tests/` (`<Project>.Tests`).
- .NET 11 (`global.json`). `Directory.Build.props`: nullable, warnings as errors, latest analyzers.
  Fix warnings; don't suppress them without a comment saying why.
- Central package management: versions only in `Directory.Packages.props`; `PackageReference` has no version.
- `ReunionLiterary.Core` has no EF Core or UI dependencies. It must stay trimming/AOT safe
  (`IsAotCompatible`): use source-generated JSON (`StructureJsonContext`), no reflection.
- Projects are added in the phase that fills them (Data in Phase 2, Importer in 3, UI and hosts in 4, Server in 6).
- Sort keys on ties: placing inside a group of equal keys re-keys the group (`TreeQuery.Place`, A.6).
- `ReunionLiterary.UI` is the shared Razor UI. View rules (what a view shows, create buttons, allowed moves) live in
  `UniverseModel` in C#; components only draw them. Hosts: `Host.Web` (Blazor Server; on PostgreSQL the real server with accounts, on SQLite one dev user and
  loopback only, it stops otherwise), `Host.Maui` (Windows, Android; needs the `maui-android` / `maui-windows`
  workloads), `Host.Linux` (GTK4, run from Windows builds in WSL). Local hosts call `AddReunionLocalApp`.
  `ReunionLiterary.Linux.slnf` is the solution without the MAUI project (Linux CI).
- Pages write through `UiWrites` (it pauses writes while an import holds SQLite's one writer and turns expected
  failures into messages); preference writes are best-effort (`TrySetPreferenceAsync`).
- Themes: colors in `reunion.css` come from per-theme variables (`--rl-*`), never fixed values; `MainLayout` draws the
  stylesheets (hosts' pages don't link them).
- Almost no JavaScript, to keep the code in C# where the developer can read and debug it: layout is CSS media queries (`RadzenMediaQuery` tells C# which layout shows); drag-drop is
  pointer events in C#; our interop is `history.back` and `UI/wwwroot/export.js` (two functions: a browser download and a rich clipboard copy, which can't be done without script;
  loaded on demand, so a missing script only loses exports). The rule is about readability, not a ban: if script is genuinely the best answer, ask first, then add a small maintained file. Keyboard shortcuts come from the
  `Toolbelt.Blazor.HotKeys2` NuGet package (its own script; always wrapped so a missing script only loses shortcuts).
- `ReunionLiterary.Server` is ASP.NET Identity (its own `ReunionIdentityDbContext`, migrations and history table, added with
  `dotnet ef migrations add <Name> --project src/ReunionLiterary.Server --context ReunionIdentityDbContext --output-dir Accounts/Migrations`),
  `AccountService`, the setup token and `WebCurrentUser`. Access tables (groups, grants, `UniverseAccess`, invites) are PostgreSQL-only
  (`AccessModel`); the server connects as the owner and runs as the `reunion_app` role so row-level security applies (A.11): never add
  `FORCE ROW LEVEL SECURITY`, never connect the app as a superuser (startup refuses) or as the owner without `SET ROLE reunion_app`. A new
  table needs its RLS policy in the same migration (startup refuses a table without one). Anything that changes group membership, a
  group's grants or the set of accounts takes `LockAudienceAsync` before any universe lock. Anything that raises an administrator's own
  access goes through the audited self-grant (W-03.6). Sharing and RLS tests run as the production setup (`server.AsAppRole`). A
  read-only universe is `UniverseModel.CanWrite`.
- Documents: every "open this document" control is a `DocumentLink`, which asks `IDocumentOpener` (web: a real
  `<a target="_blank">`, never `window.open`; local hosts: in place). Document pages save explicitly through
  `DocumentService` (optimistic check), keep a draft meanwhile, and are capped at `DocumentMetrics.MaxHtmlLength`.
- Exports and statistics: the manuscript (structure from `ManuscriptRole`, F-17.4 typography, plain text and HTML) is built in `Core.Manuscripts`; `ReunionLiterary.Export` only writes the `.docx`. Statistics and daily counts (`Core.Statistics`) add up stored word counts and replay history in C# (never count text, R-13). Files reach the user through `IFileSaver` (web: browser download; local apps: the Downloads folder) and `IRichClipboard`. Any CSV cell that is text goes through `Csv.Text` (it defuses spreadsheet formulas in names).
- `ReunionLiterary.Html` holds `DocumentHtmlCleaner`, the one HTML pipeline (F-41.3): every host registers it as
  `IHtmlCleaner`. `ReunionLiterary.Cli` is the `reunion` tool (`reunion import <file>`, Appendix B).
- SQLite comes from `SQLite3MC.PCLRaw.bundle` (with `Microsoft.EntityFrameworkCore.Sqlite.Core`) everywhere; don't
  add `Microsoft.EntityFrameworkCore.Sqlite` or another SQLitePCLRaw bundle, they conflict in one process.
- Data: `ReunionLiterary.Data` is provider-neutral; `ReunionLiterary.Data.Sqlite` / `.Postgres` each hold a
  `DbContext` subclass and their own migrations. After any model change, add a migration to **both**:
  `dotnet tool restore`, then `dotnet ef migrations add <Name> --project src/ReunionLiterary.Data.Sqlite`
  (and `.Postgres`). `ProviderTests.Migrations_match_the_model_R14` fails if one is missing.
  EF can't scaffold some parts, which the `Initial` migrations hold by hand: SQLite's two FTS5 search tables, and on PostgreSQL the
  row-level security, roles and functions (`RowLevelSecuritySql`). Keep them when recreating a migration; a later change to them is a hand-written migration.

## Tests
- xUnit v3 on Microsoft.Testing.Platform (opted in through `global.json`). Run all: `dotnet test --solution ReunionLiterary.slnx`.
- `scripts/Test-All.ps1` builds, runs the tests on Windows, then runs the same build in WSL (Ubuntu).
  Run it before committing. CI (`.github/workflows/ci.yml`) does Windows and Linux.
- Test names use underscores. Tests that pin spec behavior cite the spec section (A.6, R-13, ...).
- Data tests are abstract classes with nested `Sqlite` and `Postgres` subclasses, so each test runs on both.
  PostgreSQL comes from Testcontainers (Docker Desktop); `REUNION_TEST_POSTGRES` can name a server
  instead, or `none` to skip. Without Docker they're skipped unless `REUNION_REQUIRE_POSTGRES=true` (CI Linux).

## Rules that are easy to break
- **Time:** UTC everywhere, truncated to microseconds (`UtcTime.Now(TimeProvider)`); never `DateTime.Now`
  or `DateTime.UtcNow` directly. Use `UtcTime.NextValidFrom` for revision chains.
- **IDs:** UUIDv7 from `Ids.New(TimeProvider)`, generated by the app, never by the database.
- **Sort keys:** `SortKey.Between` only; compare with `SortKey.Comparer` (ordinal). Never culture-compare keys.
- **Word counts:** only `WordCounter` (one algorithm everywhere, R-13).
- **Structures:** universe configuration goes through `UniverseStructure` and `StructureValidator` (A.12).
  Code may rely on `SystemKey`, never on display names.
- **Content and encryption readiness (A.13):** derived values (word count, plain text, search) are computed
  in C#, never in SQL over content columns. Content columns (`Name`, `Description`, `ContentHtml`,
  `PlainText`, label `Text`, draft `ContentHtml`) are written and read only through `IContentProtector`
  in the services; raw SQL returns IDs, not content.
- **Data services:** one short-lived context and one transaction per operation, every write at one `now`
  (`WriteTime`), and an `IUniverseAccess` check before touching a universe. Versioned rows are closed and
  re-inserted, never updated in place. A write that checks the tree before changing it calls `LockAsync`
  right after beginning its transaction (A.1 "Concurrent writes"). Long ID lists go through `IdChunks`
  (SQLite allows 32,766 parameters). There's no default `IHtmlCleaner`: hosts must register one.
- **Search index (A.8):** any write that adds a `DocumentRevision`, or a `NodeRevision` whose name or description changed,
  calls `QueueSearch` (with the plaintext, before `Protect`) and then `FlushSearchAsync` as the last step before
  `CommitAsync`, after any `AccessIndex` recompute (RLS blocks the index update until the owner's access row exists).
  Moves, deletes and undeletes copy the text and queue nothing. Search SQL returns revision IDs only; `SearchService`
  loads content and cuts excerpts in C#. A new write site without a search test is a search that silently misses things.
- **Imports:** history at original times is written only through `ImportService` (one transaction, final state
  checked); importers build a `HistoryImport` and never write rows themselves. Import reports and warnings name
  keys and legacy IDs, never content. `REUNION_TEST_TRW3` (+ `_PASSWORD`) opts in to the real-file test.
- Never commit real documents or `.trw3` files.
- **Editing files:** use the Edit tool, not Perl (`perl -0pi` and the like). Perl's quoting fights Razor's braces, and its multi-line replacements silently fail on CRLF files (seen in the Phase 5 and 7 sessions).

## Communication
- Keep responses and summaries short. Use bullet points. Give results, failures, and next steps only. Don't restate the work you did step by step. Assume my usage limit is tight.

## Testing
- 'Done' means the full test suite passes on BOTH Windows and WSL (SQLite and PostgreSQL).
- Known flaky tests: the history-page UI tests can fail under full-suite load. Rerun them alone before treating a failure as real.
- After browser or preview testing, stop every dev or preview server you started before finishing. Leftover servers lock files and force rebuilds.

## Adversarial Reviews
- Reviews are READ-ONLY unless I say otherwise. Never modify my checkout.
- Reproduce findings with throwaway tests in a scratch copy of the repo (temp dir).
- Output a ranked report (High/Medium/Low) with file:line for each finding and whether it was reproduced. Save it to the shared notes folder.
- Record any decisions I make in the change list. Don't implement fixes until I ask.

## Shell & Git gotchas
- Avoid Perl one-liners on .razor files because '@' clashes with Razor syntax. Use the Edit tool instead.
- For git merge commit messages, use `-m` or `-F <file>`, never stdin.
- Record design decisions in docs/WebFeatureList.md. Mark deferred features as 'Deferred' and list which features they conflict with.