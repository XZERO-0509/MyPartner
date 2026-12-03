<#
.SYNOPSIS
    Registers the MyPartner Sparse Package with ExternalLocation pointing to the built MyPartner.Host output.
.DESCRIPTION
    Grants Windows Package Identity (MyPartner.Desktop) to MyPartner.Host.exe for UserNotificationListener
    and StartupTask on Windows 10 (19041+) and Windows 11.
#>
[CmdletBinding()]
param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [string]$ManifestPath,
    [string]$ExternalLocation,
    [string]$PackagePath,
    [switch]$Unregister
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $ManifestPath = Join-Path $scriptDir "AppxManifest.xml"
}

# PowerShell 7+ (pwsh) requires importing the Appx module via Windows PowerShell compatibility mode.
if ($PSVersionTable.PSEdition -eq "Core") {
    Import-Module Appx -UseWindowsPowerShell -WarningAction SilentlyContinue
}

if ($Unregister) {
    $existing = Get-AppxPackage -Name "MyPartner.Desktop" -ErrorAction SilentlyContinue
    if ($existing) {
        $existing | Remove-AppxPackage
        Write-Host "Unregistered MyPartner.Desktop sparse package." -ForegroundColor Yellow
    } else {
        Write-Host "MyPartner.Desktop is not currently registered."
    }
    exit 0
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ExternalLocation)) {
    $ExternalLocation = Join-Path $repoRoot "src\MyPartner.Host\bin\$Configuration\net9.0-windows10.0.19041.0"
}

if (-not (Test-Path -LiteralPath $ExternalLocation)) {
    throw "ExternalLocation '$ExternalLocation' does not exist. Build the React UI and MyPartner.Host ($Configuration) first, or run .\install.cmd."
}

$resolvedExternalLocation = (Resolve-Path -LiteralPath $ExternalLocation).Path
$hostExe = Join-Path $resolvedExternalLocation "MyPartner.Host.exe"
if (-not (Test-Path -LiteralPath $hostExe)) {
    throw "MyPartner.Host.exe was not found in ExternalLocation '$resolvedExternalLocation'. Build MyPartner.Host ($Configuration) first."
}

$uiEntry = Join-Path $resolvedExternalLocation "ui-dist\island.html"
if (-not (Test-Path -LiteralPath $uiEntry)) {
    throw "Compiled React UI ('ui-dist\island.html') was not found in '$resolvedExternalLocation'. Run 'npm --prefix src\MyPartner.UI run build' BEFORE 'dotnet build', or run .\install.cmd."
}

if ([string]::IsNullOrWhiteSpace($PackagePath)) {
    $devUnlockKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"
    $devModeValue = $null
    if (Test-Path -LiteralPath $devUnlockKey) {
        $devModeValue = (Get-ItemProperty -Path $devUnlockKey -Name "AllowDevelopmentWithoutDevLicense" -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense
    }

    if ($devModeValue -ne 1) {
        throw "Windows Developer Mode is OFF (registration would fail with 0x80073CFF). Turn ON Settings -> Privacy & security -> For developers -> Developer Mode (or Win+I -> Use developer features), then retry — OR launch '$hostExe' directly in Portable mode."
    }
}

if ($resolvedExternalLocation -match '\\OneDrive(?:\\|$|-)') {
    Write-Warning "ExternalLocation '$resolvedExternalLocation' is inside a OneDrive-synced folder. If Windows rejects Sparse Package registration, pass -ExternalLocation 'C:\Apps\MyPartner' or run .\install.cmd."
}

$existingPkg = Get-AppxPackage -Name "MyPartner.Desktop" -ErrorAction SilentlyContinue
if ($existingPkg) {
    $existingPkg | Remove-AppxPackage
}

# Ensure Windows Start Menu / Search AppContainer host (ALL APPLICATION PACKAGES, S-1-15-2-1)
# can read AppxManifest.xml, Assets, and ExternalLocation without granting access to sibling folders such as .certs.
$resolvedManifestPath = (Resolve-Path -LiteralPath $ManifestPath).Path
$manifestDir = Split-Path -Parent $resolvedManifestPath
& icacls $resolvedManifestPath /grant "*S-1-15-2-1:(R)" /C /Q | Out-Null
$manifestAssetsDir = Join-Path $manifestDir "Assets"
if (Test-Path -LiteralPath $manifestAssetsDir) {
    & icacls $manifestAssetsDir /grant "*S-1-15-2-1:(OI)(CI)(RX)" /T /C /Q | Out-Null
}
& icacls $resolvedExternalLocation /grant "*S-1-15-2-1:(OI)(CI)(RX)" /T /C /Q | Out-Null
$externalAssetsDir = Join-Path $resolvedExternalLocation "Assets"
if (Test-Path -LiteralPath $externalAssetsDir) {
    & icacls $externalAssetsDir /grant "*S-1-15-2-1:(OI)(CI)(RX)" /T /C /Q | Out-Null
}

if (-not [string]::IsNullOrWhiteSpace($PackagePath)) {
    $resolvedPkg = (Resolve-Path -LiteralPath $PackagePath).Path
    Add-AppxPackage -Path $resolvedPkg -ExternalLocation $resolvedExternalLocation
    Write-Host "Registered signed sparse package '$resolvedPkg' -> '$resolvedExternalLocation'." -ForegroundColor Green
} else {
    Add-AppxPackage -Register $resolvedManifestPath -ExternalLocation $resolvedExternalLocation
    Write-Host "Registered sparse manifest '$resolvedManifestPath' -> '$resolvedExternalLocation'." -ForegroundColor Green
}
