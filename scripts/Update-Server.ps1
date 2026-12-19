<#
.SYNOPSIS
    Builds the server from this checkout and updates a Reunion install over SSH (deploy/update.sh does the work there).

.DESCRIPTION
    For trying uncommitted or untagged work on your own server: it builds what the release workflow builds (self-contained linux-x64),
    with a dev version, copies it and the deploy scripts to the server, and runs update.sh as root. update.sh backs up first, waits
    for /healthz/ready and goes back to the old program if the new one doesn't start. Migrations only go forward: if it fails after
    migrating, restore the backup it printed (docs/SelfHosting.md).

    The build folder in %TEMP% and the copy in the server's /tmp are removed afterwards, whether the update worked or not.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/Update-Server.ps1 -Server root@reunion.lan
    (-ExecutionPolicy Bypass because Windows refuses unsigned scripts by default.)
#>
param(
    # The container to update, as ssh takes it (user@host). The user must be root, or able to sudo without a password.
    [Parameter(Mandatory)] [string] $Server,
    # Defaults to 0.0.0-dev.<UTC time>, so every build is a new version to update.sh.
    [string] $Version = "0.0.0-dev.$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path ([IO.Path]::GetTempPath()) "reunion-update-$Version"
$tarball = "reunion-server-$Version-linux-x64.tar.gz"
$remote = "/tmp/reunion-update-$Version"
$remoteMade = $false

try {
    # A reused -Version must not publish on top of an older build's files.
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }

    Write-Host "== Building $Version"
    dotnet publish (Join-Path $root 'src/ReunionLiterary.Host.Web') -c Release -r linux-x64 --self-contained `
        "-p:Version=$Version" -o (Join-Path $out 'server')
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

    tar -C (Join-Path $out 'server') -czf (Join-Path $out $tarball) .
    if ($LASTEXITCODE -ne 0) { throw 'Packing failed.' }
    tar -C $root -czf (Join-Path $out 'deploy.tar.gz') deploy
    if ($LASTEXITCODE -ne 0) { throw 'Packing the deploy scripts failed.' }

    Write-Host "== Copying to $Server"
    ssh $Server "mkdir -p $remote"
    if ($LASTEXITCODE -ne 0) { throw "Can't reach $Server over ssh." }
    $remoteMade = $true
    scp (Join-Path $out $tarball) (Join-Path $out 'deploy.tar.gz') "${Server}:$remote/"
    if ($LASTEXITCODE -ne 0) { throw 'Copying failed.' }

    Write-Host "== Updating (backup, switch, health check)"
    # Scripts from Windows may have CRLF line ends; bash needs LF.
    $sudo = if ($Server -match '^root@') { '' } else { 'sudo ' }
    ssh $Server "cd $remote && tar -xzf deploy.tar.gz && sed -i 's/\r$//' deploy/*.sh && chmod +x deploy/*.sh && ${sudo}deploy/update.sh $remote/$tarball"
    if ($LASTEXITCODE -ne 0) { throw "The update failed (see above). The server is back on its old version unless it says otherwise." }
    Write-Host "== Done: $Server runs $Version"
}
finally {
    # Cleanup never hides the real error: its own failures are only reported.
    if ($remoteMade) {
        ssh $Server "rm -rf $remote"
        if ($LASTEXITCODE -ne 0) { Write-Warning "Couldn't remove $remote on $Server." }
    }
    if (Test-Path $out) {
        try { Remove-Item -Recurse -Force $out } catch { Write-Warning "Couldn't remove $out : $_" }
    }
}
