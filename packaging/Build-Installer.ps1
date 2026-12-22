param(
    [string]$Version = '',
    [switch]$SkipUiBuild,
    [switch]$SkipInstallerExe
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$manifestPath = Join-Path $PSScriptRoot 'AppxManifest.xml'
$distDir = Join-Path $repoRoot 'dist'
$publishDir = Join-Path $distDir 'publish-win-x64'
$portableZip = Join-Path $distDir 'MyPartner-Portable-x64.zip'
$checksumsPath = Join-Path $distDir 'SHA256SUMS.txt'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
    $rawVer = $manifest.Package.Identity.Version
    $parts = $rawVer.Split('.')
    $Version = if ($parts.Length -ge 3) { "$($parts[0]).$($parts[1]).$($parts[2])" } else { $rawVer }
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid Version '$Version'. Expected MAJOR.MINOR.PATCH (e.g. 2.6.0)."
}

Write-Host "=== MyPartner Release Builder v$Version ===" -ForegroundColor Cyan

if (-not $SkipUiBuild) {
    Write-Host "[1/4] Building React UI..." -ForegroundColor Yellow
    Push-Location (Join-Path $repoRoot 'src\MyPartner.UI')
    try {
        npm run build
        if ($LASTEXITCODE -ne 0) {
            throw "UI build failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

Write-Host "[2/4] Publishing self-contained win-x64 binary..." -ForegroundColor Yellow
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

dotnet publish (Join-Path $repoRoot 'src\MyPartner.Host\MyPartner.Host.csproj') `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:Version="$Version.0" `
    -p:AssemblyVersion="$Version.0" `
    -p:FileVersion="$Version.0" `
    -p:InformationalVersion="$Version" `
    -p:TreatWarningsAsErrors=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $publishDir 'AppxManifest.xml') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Register-HybridIdentity.ps1') -Destination (Join-Path $publishDir 'Register-HybridIdentity.ps1') -Force

Write-Host "[3/4] Creating portable ZIP..." -ForegroundColor Yellow
if (Test-Path -LiteralPath $portableZip) {
    Remove-Item -LiteralPath $portableZip -Force
}
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip -CompressionLevel Optimal

$setupExe = Join-Path $distDir 'MyPartner-Setup-x64.exe'
if (-not $SkipInstallerExe) {
    Write-Host "[4/4] Compiling Inno Setup installer (MyPartner-Setup-x64.exe)..." -ForegroundColor Yellow
    $isccCandidates = @(
        (Get-Command 'iscc' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }

    $iscc = $isccCandidates | Select-Object -First 1
    if (-not $iscc) {
        throw "Inno Setup 6 (ISCC.exe) was not found. Install JRSoftware.InnoSetup or pass -SkipInstallerExe."
    }

    if (Test-Path -LiteralPath $setupExe) {
        Remove-Item -LiteralPath $setupExe -Force
    }

    & $iscc "/DMyAppVersion=$Version" "/DPublishDir=$publishDir" "/DOutputDir=$distDir" (Join-Path $PSScriptRoot 'MyPartner.iss')
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC failed with exit code $LASTEXITCODE."
    }
}

$hashLines = @()
if (Test-Path -LiteralPath $setupExe) {
    $h = (Get-FileHash -LiteralPath $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashLines += "$h  MyPartner-Setup-x64.exe"
}
if (Test-Path -LiteralPath $portableZip) {
    $h = (Get-FileHash -LiteralPath $portableZip -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashLines += "$h  MyPartner-Portable-x64.zip"
}
$hashLines | Set-Content -LiteralPath $checksumsPath -Encoding UTF8

Write-Host ""
Write-Host "Artifacts ready in ${distDir}:" -ForegroundColor Green
Get-ChildItem -LiteralPath $distDir -File | Select-Object Name, Length | Format-Table -AutoSize
