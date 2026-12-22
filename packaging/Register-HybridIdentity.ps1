param(
    [Parameter(Mandatory = $true)]
    [string]$InstallDir,
    [switch]$Unregister
)

$ErrorActionPreference = 'SilentlyContinue'

try {
    $packageName = 'MyPartner.Desktop'
    if ($Unregister) {
        Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue | Out-Null
        exit 0
    }

    $manifestPath = Join-Path $InstallDir 'AppxManifest.xml'
    if (-not (Test-Path -LiteralPath $manifestPath)) {
        exit 0
    }

    $resolvedDir = (Resolve-Path -LiteralPath $InstallDir).Path
    # Best-effort external-location registration so Windows Notification Listener works when permitted.
    # Never fail standalone .exe installation on restricted PCs where Developer Mode/sideloading is disabled.
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue | Out-Null
    Add-AppxPackage -Register $manifestPath -ExternalLocation $resolvedDir -ErrorAction Stop | Out-Null
}
catch {
    # Silent fallback: standalone .exe runs all features except cross-app toast listener.
}

exit 0
