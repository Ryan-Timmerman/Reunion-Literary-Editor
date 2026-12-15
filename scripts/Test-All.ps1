<#
.SYNOPSIS
    Builds the solution and runs every test on Windows, then runs the same Windows-built
    tests inside WSL (Ubuntu), the way Visual Studio's testenvironments.json does.
    The local stand-in for CI until the repository has a remote.
#>
param(
    [string]$Configuration = "Debug",
    [string]$Distribution = "Ubuntu-24.04",
    [switch]$AllowSkippedPostgres
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# The PostgreSQL tests are the ones that cover sharing, row-level security and the search index on the real server, so a run in which
# they were skipped (Docker not reachable) must not look like a pass. -AllowSkippedPostgres for a machine that really has no Docker.
if (-not $AllowSkippedPostgres) { $env:REUNION_REQUIRE_POSTGRES = "true" }

Write-Host "== Build" -ForegroundColor Cyan
dotnet build ReunionLiterary.slnx --configuration $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "== Tests on Windows" -ForegroundColor Cyan
dotnet test --solution ReunionLiterary.slnx --no-build --configuration $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "== Tests in WSL ($Distribution)" -ForegroundColor Cyan
$failed = $false
Get-ChildItem tests -Directory | ForEach-Object {
    $dll = Join-Path $_.FullName "bin\$Configuration\net11.0\$($_.Name).dll"
    if (-not (Test-Path $dll)) { return }
    $linuxPath = (wsl.exe -d $Distribution -- wslpath -a ($dll -replace '\\', '/')).Trim()
    Write-Host "-- $($_.Name)"
    # xUnit v3 test projects are executables: running the dll runs its tests.
    if ($AllowSkippedPostgres) { wsl.exe -d $Distribution -- dotnet $linuxPath }
    else { wsl.exe -d $Distribution -- env REUNION_REQUIRE_POSTGRES=true dotnet $linuxPath }
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}
if ($failed) { Write-Host "Tests failed in WSL." -ForegroundColor Red; exit 1 }
Write-Host "All tests passed on Windows and in WSL." -ForegroundColor Green
