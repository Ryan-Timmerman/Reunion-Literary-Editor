# reunion-loadtest

Fills a universe with the satire "Let the Assistant Do That" (about 750,000 words) through the server's MCP
endpoint, with simulated users browsing and editing meanwhile, and writes a timing report.

Before running: create a universe from **TRWEdit3 Classic**, turn agent access on, approve the universe,
create an agent token (Editor), and set the server's agent calls per minute high (9000).

```powershell
$env:REUNION_MCP_TOKEN = "rla_..."
```

```powershell
.\reunion-loadtest.exe --url https://your-test-server
```

- `--help` lists the options (`--concurrency`, `--readers`, `--universe`, `--load-only`, `--dry-run`).
- Running again resumes. Progress is in `loadtest-<universe>-<seed>.journal`; delete it only with the universe.
- Item dates and links can't be set through MCP yet (W-14), so years are part of event names.

Build the executable:

```powershell
dotnet publish src/ReunionLiterary.LoadTest -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/loadtest
```
