<#
.SYNOPSIS
    One-command prerequisite check, build, Sparse Package (or Portable) install, and launcher for MyPartner.
.DESCRIPTION
    Designed for fresh Windows 10 (19041+) and Windows 11 machines. Validates Node.js, .NET 9 SDK, and WebView2,
    builds the React UI before MyPartner.Host (so ui-dist is bundled), registers the Sparse Package when Developer Mode
    is enabled (moving out of OneDrive folders automatically if needed), or launches Portable mode as a fallback.
#>
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$Portable,
    [switch]$NoLaunch,
    [switch]$SkipBuild,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$uiDir = Join-Path $repoRoot "src\MyPartner.UI"
$hostProj = Join-Path $repoRoot "src\MyPartner.Host\MyPartner.Host.csproj"
$releaseOut = Join-Path $repoRoot "src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0"
$registerScript = Join-Path $PSScriptRoot "Register-SparsePackage.ps1"

function Test-CommandExists {
    param([string]$Name)
    return $null -ne (Get-Command -Name $Name -ErrorAction SilentlyContinue)
}

Write-Host "=== MyPartner Installer ===" -ForegroundColor Cyan

if (-not $SkipBuild) {
    # 1. Check Node.js & npm
    if (-not (Test-CommandExists "node") -or -not (Test-CommandExists "npm")) {
        throw "Node.js (v22 LTS recommended, v20+ supported) and npm were not found in PATH.`nInstall Node.js LTS via:  winget install OpenJS.NodeJS.LTS`nThen open a new terminal and run .\install.cmd again."
    }

    $nodeVersionRaw = (& node -v).Trim()
    if ($nodeVersionRaw -match '^v?(\d+)\.(\d+)') {
        $nodeMajor = [int]$Matches[1]
        $nodeMinor = [int]$Matches[2]
        if ($nodeMajor -lt 20) {
            throw "Node.js $nodeVersionRaw is too old. MyPartner UI requires Node.js 20+ (v22 LTS recommended). Update via:  winget install OpenJS.NodeJS.LTS"
        }
        if ($nodeMajor -eq 20 -or ($nodeMajor -eq 22 -and $nodeMinor -lt 12)) {
            Write-Warning "Detected Node.js $nodeVersionRaw. Building the app works cleanly, though running 'npm test' (Vitest 5) requires Node.js 22.12+."
        }
    }

    # 2. Check .NET 9+ SDK (Desktop Runtime alone cannot build from source)
    if (-not (Test-CommandExists "dotnet")) {
        throw ".NET 9 SDK was not found in PATH.`nInstall .NET 9 SDK via:  winget install Microsoft.DotNet.SDK.9`nThen open a new terminal and run .\install.cmd again."
    }

    $sdks = @(& dotnet --list-sdks 2>$null)
    $hasNet9OrNewerSdk = $false
    foreach ($line in $sdks) {
        if ($line -match '^(\d+)\.') {
            if ([int]$Matches[1] -ge 9) {
                $hasNet9OrNewerSdk = $true
                break
            }
        }
    }

    if (-not $hasNet9OrNewerSdk) {
        $sdkSummary = if ($sdks.Count -gt 0) { $sdks -join "; " } else { "none (only Runtime may be installed)" }
        throw ".NET 9 SDK is required to build MyPartner from source (detected SDKs: $sdkSummary). Note: .NET Desktop Runtime alone is not sufficient.`nInstall .NET 9 SDK via:  winget install Microsoft.DotNet.SDK.9"
    }
}

# 3. Check Microsoft Edge WebView2 Evergreen Runtime
$webViewKeys = @(
    "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
    "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
    "HKCU:\Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
)
$hasWebView2 = $false
foreach ($k in $webViewKeys) {
    if (Test-Path -LiteralPath $k) {
        $pv = (Get-ItemProperty -Path $k -Name "pv" -ErrorAction SilentlyContinue).pv
        if (-not [string]::IsNullOrWhiteSpace($pv)) {
            $hasWebView2 = $true
            break
        }
    }
}
if (-not $hasWebView2) {
    Write-Warning "Microsoft Edge WebView2 Evergreen Runtime was not detected in registry. Install it from https://developer.microsoft.com/en-us/microsoft-edge/webview2/ if MyPartner prompts at launch."
}

# 4. Stop running MyPartner.Host if any so output binaries aren't locked
$running = Get-Process -Name "MyPartner.Host" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping running MyPartner.Host..." -ForegroundColor Yellow
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 400
}

if (-not $SkipBuild) {
    Write-Host "[1/3] Installing & building React UI..." -ForegroundColor Cyan
    Push-Location $uiDir
    try {
        & npm ci
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "'npm ci' returned exit code $LASTEXITCODE; retrying with 'npm install'..."
            & npm install
            if ($LASTEXITCODE -ne 0) {
                throw "npm install failed with exit code $LASTEXITCODE."
            }
        }

        & npm run build
        if ($LASTEXITCODE -ne 0) {
            throw "UI build ('npm run build') failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    $uiDistIsland = Join-Path $repoRoot "src\MyPartner.Host\ui-dist\island.html"
    if (-not (Test-Path -LiteralPath $uiDistIsland)) {
        throw "Expected compiled UI file '$uiDistIsland' was not produced."
    }

    Write-Host "[2/3] Building .NET 9 Release desktop host..." -ForegroundColor Cyan
    & dotnet build $hostProj -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $releaseOut "MyPartner.Host.exe"))) {
    throw "Release build output not found at '$releaseOut'. Run without -SkipBuild first."
}

# 5. Choose target installation folder (avoid OneDrive sync folders for Sparse Package registration)
$targetDir = $releaseOut
if (-not [string]::IsNullOrWhiteSpace($InstallDir)) {
    $targetDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDir)
} elseif ($repoRoot -match '\\OneDrive(?:\\|$|-)') {
    $targetDir = Join-Path $env:LOCALAPPDATA "MyPartnerApp"
    Write-Host "Detected OneDrive repo path; staging binaries in '$targetDir' for reliable Windows AppX registration." -ForegroundColor Yellow
}

if (-not [string]::Equals($targetDir.TrimEnd('\'), $releaseOut.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    Copy-Item -Path (Join-Path $releaseOut "*") -Destination $targetDir -Recurse -Force
}

# 6. Persist install-info.json so Settings / Tray shortcuts always know the repo location for 1-click updates.
$devUnlockKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"
$devModeOn = $false
if (Test-Path -LiteralPath $devUnlockKey) {
    $devVal = (Get-ItemProperty -Path $devUnlockKey -Name "AllowDevelopmentWithoutDevLicense" -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense
    $devModeOn = ($devVal -eq 1)
}

$installMode = if (-not $Portable -and $devModeOn) { "sparse" } else { "portable" }
$installInfo = [ordered]@{
    repoRoot   = $repoRoot
    installDir = $targetDir
    mode       = $installMode
} | ConvertTo-Json -Depth 2
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $targetDir "install-info.json"), $installInfo, $utf8NoBom)

# 7. Register Sparse Package (when Developer Mode is enabled) or fall back cleanly to Portable launch
Write-Host "[3/3] Finalizing installation..." -ForegroundColor Cyan
if (-not $Portable -and $devModeOn) {
    & $registerScript -ExternalLocation $targetDir
    if (-not $NoLaunch) {
        $pkg = Get-AppxPackage -Name "MyPartner.Desktop" -ErrorAction SilentlyContinue
        if ($pkg -and $pkg.PackageFamilyName) {
            Start-Process explorer.exe "shell:AppsFolder\$($pkg.PackageFamilyName)!MyPartnerHost"
            Write-Host "MyPartner installed and launched! Check the top of your screen or System Tray." -ForegroundColor Green
        } else {
            Start-Process (Join-Path $targetDir "MyPartner.Host.exe")
            Write-Host "MyPartner installed and launched." -ForegroundColor Green
        }
    } else {
        Write-Host "MyPartner Sparse Package registered at '$targetDir'." -ForegroundColor Green
    }
} else {
    if (-not $Portable -and -not $devModeOn) {
        Write-Warning "Windows Developer Mode is OFF — launching in Portable mode (Start Menu, Startup, and Notification Bridge require Developer Mode ON -> run '.\install.cmd -SkipBuild')."
    } else {
        Write-Host "Portable mode selected -> '$targetDir\MyPartner.Host.exe'." -ForegroundColor Green
    }

    if (-not $NoLaunch) {
        Start-Process (Join-Path $targetDir "MyPartner.Host.exe")
        Write-Host "MyPartner launched in Portable mode! Check the top of your screen or System Tray." -ForegroundColor Green
    }
}
