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
    [string]$ManifestPath = (Join-Path $PSScriptRoot "AppxManifest.xml"),
    [string]$ExternalLocation,
    [string]$PackagePath,
    [switch]$Unregister
)

$ErrorActionPreference = "Stop"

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

$resolvedExternalLocation = (Resolve-Path -LiteralPath $ExternalLocation).Path
$hostExe = Join-Path $resolvedExternalLocation "MyPartner.Host.exe"
if (-not (Test-Path -LiteralPath $hostExe)) {
    throw "MyPartner.Host.exe was not found in ExternalLocation '$resolvedExternalLocation'. Build MyPartner.Host ($Configuration) first."
}

$existingPkg = Get-AppxPackage -Name "MyPartner.Desktop" -ErrorAction SilentlyContinue
if ($existingPkg) {
    $existingPkg | Remove-AppxPackage
}

# Ensure Windows Start Menu / Search AppContainer host (ALL APPLICATION PACKAGES, S-1-15-2-1)
# can read packaging assets and ExternalLocation outputs under user profile folders.
$manifestDir = Split-Path -Parent (Resolve-Path -LiteralPath $ManifestPath).Path
& icacls $manifestDir /grant "*S-1-15-2-1:(OI)(CI)(RX)" /T /C /Q | Out-Null
$externalAssetsDir = Join-Path $resolvedExternalLocation "Assets"
if (Test-Path -LiteralPath $externalAssetsDir) {
    & icacls $externalAssetsDir /grant "*S-1-15-2-1:(OI)(CI)(RX)" /T /C /Q | Out-Null
}

if (-not [string]::IsNullOrWhiteSpace($PackagePath)) {
    $resolvedPkg = (Resolve-Path -LiteralPath $PackagePath).Path
    Add-AppxPackage -Path $resolvedPkg -ExternalLocation $resolvedExternalLocation
    Write-Host "Registered signed sparse package '$resolvedPkg' -> '$resolvedExternalLocation'." -ForegroundColor Green
} else {
    $resolvedManifest = (Resolve-Path -LiteralPath $ManifestPath).Path
    Add-AppxPackage -Register $resolvedManifest -ExternalLocation $resolvedExternalLocation
    Write-Host "Registered sparse manifest '$resolvedManifest' -> '$resolvedExternalLocation'." -ForegroundColor Green
}
