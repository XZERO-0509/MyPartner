param(
    [string]$InstallDir = "",
    [switch]$RemoveData,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path.TrimEnd('\', '/')
$registerScript = Join-Path $PSScriptRoot "Register-SparsePackage.ps1"

function Test-SafeDeleteTarget {
    param(
        [Parameter(Mandatory = $true)][string]$CandidatePath,
        [Parameter(Mandatory = $true)][string]$RepoRootPath
    )

    if ([string]::IsNullOrWhiteSpace($CandidatePath)) {
        return $false
    }

    try {
        $resolved = (Resolve-Path -LiteralPath $CandidatePath -ErrorAction Stop).Path.TrimEnd('\', '/')
    }
    catch {
        return $false
    }

    $root = [System.IO.Path]::GetPathRoot($resolved).TrimEnd('\', '/')
    if ([string]::Equals($resolved, $root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $false
    }

    $protectedRoots = @(
        $env:SystemRoot,
        $env:ProgramFiles,
        ${env:ProgramFiles(x86)},
        $env:USERPROFILE,
        $env:LOCALAPPDATA,
        $env:APPDATA
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.TrimEnd('\', '/') }

    foreach ($protected in $protectedRoots) {
        if ([string]::Equals($resolved, $protected, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $false
        }
    }

    $repoWithSep = "$RepoRootPath\"
    $resolvedWithSep = "$resolved\"
    if ([string]::Equals($resolved, $RepoRootPath, [System.StringComparison]::OrdinalIgnoreCase) -or
        $resolvedWithSep.StartsWith($repoWithSep, [System.StringComparison]::OrdinalIgnoreCase) -or
        $repoWithSep.StartsWith($resolvedWithSep, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $false
    }

    $hostExe = Join-Path $resolved "MyPartner.Host.exe"
    return (Test-Path -LiteralPath $hostExe)
}

Write-Host "[MyPartner Uninstaller] Stopping running MyPartner.Host processes..."
Get-Process -Name "MyPartner.Host" -ErrorAction SilentlyContinue | ForEach-Object {
    try {
        $_.CloseMainWindow() | Out-Null
    }
    catch {
    }
}
Start-Sleep -Milliseconds 400
Get-Process -Name "MyPartner.Host" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

if (Test-Path -LiteralPath $registerScript) {
    Write-Host "[MyPartner Uninstaller] Unregistering MyPartner.Desktop sparse package..."
    & $registerScript -Unregister
}
else {
    Write-Warning "Register-SparsePackage.ps1 not found at $registerScript; attempting direct Appx removal."
    if ($PSVersionTable.PSEdition -eq "Core") {
        Import-Module Appx -UseWindowsPowerShell -ErrorAction SilentlyContinue
    }
    Get-AppxPackage -Name "MyPartner.Desktop" -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
}

$stagedDir = Join-Path $env:LOCALAPPDATA "MyPartnerApp"
if (Test-Path -LiteralPath $stagedDir) {
    if (Test-SafeDeleteTarget -CandidatePath $stagedDir -RepoRootPath $repoRoot) {
        Write-Host "[MyPartner Uninstaller] Removing staged install directory: $stagedDir"
        Remove-Item -LiteralPath $stagedDir -Recurse -Force
    }
    else {
        Write-Warning "Skipped removing '$stagedDir' because safety validation did not confirm a staged MyPartner install."
    }
}

if (-not [string]::IsNullOrWhiteSpace($InstallDir)) {
    if (Test-SafeDeleteTarget -CandidatePath $InstallDir -RepoRootPath $repoRoot) {
        Write-Host "[MyPartner Uninstaller] Removing install directory: $InstallDir"
        Remove-Item -LiteralPath $InstallDir -Recurse -Force
    }
    else {
        Write-Warning "Skipped removing '-InstallDir $InstallDir' (must exist outside the repository root and contain MyPartner.Host.exe)."
    }
}

if ($RemoveData) {
    $unpackagedDataDir = Join-Path $env:LOCALAPPDATA "MyPartner"
    if (Test-Path -LiteralPath $unpackagedDataDir) {
        Write-Host "[MyPartner Uninstaller] Removing local data directory: $unpackagedDataDir"
        Remove-Item -LiteralPath $unpackagedDataDir -Recurse -Force
    }
    Write-Host "[MyPartner Uninstaller] Note: Windows automatically removes packaged LocalState data when MyPartner.Desktop is unregistered."
}

Write-Host "[MyPartner Uninstaller] Uninstall complete. Your repository source files were not modified."
