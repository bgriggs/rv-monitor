#!/usr/bin/env pwsh
#Requires -Version 7
<#
.SYNOPSIS
    Builds the dashboard and deploys it as a systemd service on the RV's Linux server.

.DESCRIPTION
    Builds the Angular app into the server's wwwroot, publishes a self-contained build, and uploads it beside the
    installed one while that keeps running. It then swaps the new build in with one script that runs under systemd on
    the server, so a dropped SSH connection or Ctrl+C can't leave the swap half done: it stops the service, moves the
    new build and unit into place, starts it, and checks it stays running. If it doesn't, the previous build and unit
    come back.

    The dashboard only reads the other systems and relays commands, so the seconds it is down affect nothing but the
    screen — freeze protection, the heater and the generator all carry on by themselves.

    The service listens on port 80 as a normal user, through AmbientCapabilities in the unit.

.PARAMETER ServerHost
    Hostname or IP address of the server (default: rv-server).

.PARAMETER ServerUser
    SSH username; the service runs as this user.

.PARAMETER ServerPassword
    SSH password. Prompted for when not given, so it doesn't end up in shell history.

.PARAMETER Runtime
    .NET RID: linux-x64 for the RV server, linux-arm64 for an arm64 box.

.PARAMETER SkipWebBuild
    Reuse whatever is already in the server project's wwwroot instead of rebuilding the Angular app.

.EXAMPLE
    .\deploy\deploy.ps1
    .\deploy\deploy.ps1 -ServerHost 192.168.10.190 -ServerUser bg
#>
[CmdletBinding()]
param(
    [string]$ServerHost     = 'rv-server',
    [string]$ServerUser     = 'bg',
    [securestring]$ServerPassword,
    [string]$Runtime        = 'linux-x64',
    [string]$ServiceName    = 'rv-monitor',
    [string]$DeployDir      = "/home/$ServerUser/rv-monitor",
    [switch]$SkipWebBuild
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path $PSScriptRoot -Parent
$DeployParent = (Split-Path $DeployDir -Parent).Replace('\', '/')
$DeployLeaf = Split-Path $DeployDir -Leaf
$Executable = 'RvMonitor.Server'

if (-not $ServerPassword) { $ServerPassword = Read-Host "SSH password for $ServerUser@$ServerHost" -AsSecureString }
$credential = [pscredential]::new($ServerUser, $ServerPassword)

# ── 1. Ensure Posh-SSH ────────────────────────────────────────────────────────
if (-not (Get-Module -ListAvailable Posh-SSH)) {
    Write-Host '→ Installing Posh-SSH…' -ForegroundColor Yellow
    Install-Module Posh-SSH -Scope CurrentUser -Force
}
Import-Module Posh-SSH -Force

# ── 2. Build the UI into the server's wwwroot ─────────────────────────────────
if (-not $SkipWebBuild) {
    Write-Host '→ Building the Angular app…' -ForegroundColor Cyan
    Push-Location (Join-Path $RepoRoot 'web')
    try {
        if (-not (Test-Path 'node_modules')) { npm ci }
        npx ng build
        if ($LASTEXITCODE -ne 0) { throw "ng build failed (exit $LASTEXITCODE)" }
    }
    finally { Pop-Location }
}

# ── 3. Publish, and prepare the unit and swap script ──────────────────────────
# Named <deploy folder>.new, so SCP creates the staging folder beside the installed build
$PublishDir = Join-Path $RepoRoot 'publish' "$DeployLeaf.new"
if (Test-Path $PublishDir) { [System.IO.Directory]::Delete($PublishDir, $true) }

Write-Host "→ Publishing for $Runtime…" -ForegroundColor Cyan
dotnet publish (Join-Path $RepoRoot 'src' 'RvMonitor.Server' 'RvMonitor.Server.csproj') `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

# Files for the server get Unix line endings, whatever Git checked out
function Write-UnixFile ([string]$Path, [string]$Content) {
    [System.IO.File]::WriteAllText($Path, $Content.Replace("`r`n", "`n"))
}

$UnitPath = Join-Path $RepoRoot 'publish' "$ServiceName.service"
Write-UnixFile $UnitPath ((Get-Content (Join-Path $PSScriptRoot 'rv-monitor.service') -Raw).
    Replace('User=bg', "User=$ServerUser").
    Replace('/home/bg/rv-monitor', $DeployDir))

$SwapPath = Join-Path $RepoRoot 'publish' "$ServiceName-swap.sh"
Write-UnixFile $SwapPath ((Get-Content (Join-Path $PSScriptRoot 'swap.sh') -Raw).
    Replace('@SERVICE@', $ServiceName).
    Replace('@DIR@', $DeployDir).
    Replace('@EXE@', $Executable))

# ── 4. Open SSH session ───────────────────────────────────────────────────────
Write-Host "→ Connecting to $ServerUser@$ServerHost…" -ForegroundColor Cyan
$session = New-SSHSession -ComputerName $ServerHost -Credential $credential -AcceptKey -Force

function Invoke-Server ([string]$Command, [switch]$Sudo, [int]$TimeOut = 60) {
    $cmd = $Sudo ? "sudo -n bash -c '$Command'" : $Command
    return Invoke-SSHCommand -SSHSession $session -Command $cmd -TimeOut $TimeOut
}

function Invoke-ServerChecked ([string]$Command, [string]$What, [switch]$Sudo, [int]$TimeOut = 60) {
    $r = Invoke-Server $Command -Sudo:$Sudo -TimeOut $TimeOut
    if ($r.ExitStatus -ne 0) { throw "Could not $What (exit $($r.ExitStatus)): $($r.Error)" }
}

function Send-ToServer ([string]$Path, [string]$Destination) {
    Set-SCPItem -ComputerName $ServerHost -Credential $credential -AcceptKey -Path $Path -Destination $Destination
}

try {
    # ── 5. Packages ───────────────────────────────────────────────────────────
    # ICU, which .NET needs for time zones — the dashboard shows everything in Mountain Time — and which a
    # server install may leave out. The package is named for its version (libicu72, libicu78, …), so the
    # newest one apt offers is the one to install.
    Write-Host '→ Ensuring ICU…' -ForegroundColor Cyan
    Invoke-ServerChecked 'ls /usr/lib/*/libicuuc.so.* >/dev/null 2>&1 || { for attempt in 1 2 3; do apt-get update && break; sleep 20; done; DEBIAN_FRONTEND=noninteractive apt-get -o DPkg::Lock::Timeout=300 install -y $(apt-cache search --names-only "^libicu[0-9]+$" | awk "{print \$1}" | sort -V | tail -1); }' 'install ICU' -Sudo -TimeOut 900

    # ── 6. Stage the new build ────────────────────────────────────────────────
    Write-Host '→ Uploading the new build beside the running one…' -ForegroundColor Cyan
    # SCP writes into the staging folder but won't create it, so it's made before the upload
    Invoke-ServerChecked "rm -rf $DeployDir.new && mkdir -p $DeployDir.new" 'prepare the staging folder'
    Send-ToServer $PublishDir $DeployParent
    Send-ToServer $UnitPath '/tmp'
    Send-ToServer $SwapPath '/tmp'

    # ── 7. Swap it in ─────────────────────────────────────────────────────────
    # Under systemd, so the swap and any rollback finish even if this connection drops
    Write-Host '→ Swapping in the new build…' -ForegroundColor Cyan
    $swapUnit = "$ServiceName-deploy-$(Get-Date -Format 'yyyyMMddHHmmss')"
    $swap = Invoke-Server "systemd-run --unit=$swapUnit --collect --wait --property=Type=oneshot /bin/bash /tmp/$ServiceName-swap.sh" -Sudo -TimeOut 180
    $log = Invoke-Server "journalctl -u $swapUnit --no-pager -o cat" -Sudo
    Write-Host ($log.Output -join "`n")
    if ($swap.ExitStatus -ne 0) { throw "The new build didn't take over, so the previous one was restored (see the log above)" }

    # ── 8. Show status ────────────────────────────────────────────────────────
    $status = Invoke-Server "systemctl status $ServiceName --no-pager"
    Write-Host ($status.Output -join "`n")

    Write-Host "`n✔ Deployment complete!" -ForegroundColor Green
    Write-Host "  Dashboard  : http://$ServerHost/"
    Write-Host "  Watch logs : ssh $ServerUser@$ServerHost 'journalctl -u $ServiceName -f'"
    Write-Host "  Stop       : ssh $ServerUser@$ServerHost 'sudo systemctl stop $ServiceName'"
}
finally {
    Remove-SSHSession -SessionId $session.SessionId | Out-Null
}
