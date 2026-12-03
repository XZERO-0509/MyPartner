<#
.SYNOPSIS
    Pulls the latest MyPartner updates from GitHub, rebuilds UI + .NET 9 Release, updates installation, and relaunches.
.DESCRIPTION
    Run .\update.cmd on any Windows laptop that cloned MyPartner via git. Local data (Agenda, Notes, Checklist,
    Settings, and Lyrics cache) is preserved across updates. If MyPartner was downloaded as a ZIP without git,
    guides the user to download the latest ZIP and run .\install.cmd.
#>
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$Portable,
    [switch]$NoLaunch,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$installScript = Join-Path $PSScriptRoot "Install-MyPartner.ps1"
$gitDir = Join-Path $repoRoot ".git"

Write-Host "=== MyPartner Updater ===" -ForegroundColor Cyan

if (-not (Test-Path -LiteralPath $gitDir)) {
    throw "No .git repository found in '$repoRoot' (looks like a GitHub ZIP download).`nTo update a ZIP install (your Agenda/Notes/Settings are kept safe in AppData):`n  1. Download the latest ZIP from https://github.com/XZERO-0509/MyPartner`n  2. Extract and overwrite this folder (or extract to a new folder)`n  3. Run .\install.cmd"
}

if ($null -eq (Get-Command -Name "git" -ErrorAction SilentlyContinue)) {
    throw "Git was not found in PATH. Install Git (`winget install Git.Git`) or download the latest ZIP from GitHub and run .\install.cmd."
}

# Stop running MyPartner.Host before pulling and rebuilding so binaries aren't locked.
$running = Get-Process -Name "MyPartner.Host" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping running MyPartner.Host..." -ForegroundColor Yellow
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 400
}

Write-Host "Fetching & pulling latest changes from origin/main..." -ForegroundColor Cyan
Push-Location $repoRoot
try {
    & git fetch origin main
    if ($LASTEXITCODE -ne 0) {
        throw "'git fetch origin main' failed with exit code $LASTEXITCODE. Check your internet connection."
    }

    & git pull --ff-only origin main
    if ($LASTEXITCODE -ne 0) {
        throw "'git pull --ff-only origin main' could not fast-forward (local edits or diverged branch detected).`nCheck 'git status', stash local changes with 'git stash' if needed, and run .\update.cmd again."
    }
}
finally {
    Pop-Location
}

Write-Host "Rebuilding & updating MyPartner installation..." -ForegroundColor Cyan
$forwardArgs = @{
    Portable = [bool]$Portable
    NoLaunch = [bool]$NoLaunch
    NoPause  = [bool]$NoPause
}
if (-not [string]::IsNullOrWhiteSpace($InstallDir)) {
    $forwardArgs.InstallDir = $InstallDir
}

& $installScript @forwardArgs

Write-Host "Note: All local data (Agenda, Notes, Checklist, Settings, and Lyrics cache) is preserved." -ForegroundColor Gray
