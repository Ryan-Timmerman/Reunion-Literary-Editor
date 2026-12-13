<#
.SYNOPSIS
    Builds the solution and runs every test on Windows, then runs the same Windows-built
    tests inside WSL (Ubuntu), the way Visual Studio's testenvironments.json does.
    The local stand-in for CI until the repository has a remote.
#>
param(
    [string]$Configuration = "Debug",
    [string]$Distribution = "Ubuntu-24.04"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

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
    wsl.exe -d $Distribution -- dotnet $linuxPath
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}
if ($failed) { Write-Host "Tests failed in WSL." -ForegroundColor Red; exit 1 }
Write-Host "All tests passed on Windows and in WSL." -ForegroundColor Green
