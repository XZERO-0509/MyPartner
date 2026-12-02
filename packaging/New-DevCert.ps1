<#
.SYNOPSIS
    Generates a local self-signed code-signing certificate for MyPartner Sparse Package sideloading.
.DESCRIPTION
    Creates a local development certificate matching packaging\AppxManifest.xml ("CN=MyPartner Dev")
    and exports gitignored .cer and .pfx files outside tracked source. Never commit .cer or .pfx files.
#>
[CmdletBinding()]
param(
    [string]$Subject = "CN=MyPartner Dev",
    [string]$OutputDir = (Join-Path $PSScriptRoot ".certs"),
    [SecureString]$Password,
    [switch]$TrustForCurrentUser
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

if (-not $Password) {
    $Password = Read-Host -Prompt "Enter a password to protect the local dev .pfx file" -AsSecureString
}

$cert = New-SelfSignedCertificate `
    -Type Custom `
    -Subject $Subject `
    -KeyUsage DigitalSignature `
    -FriendlyName "MyPartner Local Dev Code Signing" `
    -CertStoreLocation "Cert:\CurrentUser\My" `
    -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")

$cerPath = Join-Path $OutputDir "MyPartner.Dev.cer"
$pfxPath = Join-Path $OutputDir "MyPartner.Dev.pfx"

Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $Password -Force | Out-Null

if ($TrustForCurrentUser) {
    Import-Certificate -FilePath $cerPath -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
}

Write-Host "Generated dev certificate:" -ForegroundColor Green
Write-Host "  Thumbprint : $($cert.Thumbprint)"
Write-Host "  CER        : $cerPath"
Write-Host "  PFX        : $pfxPath"
Write-Host ""
Write-Host "To trust locally for sideloading (elevated PowerShell):"
Write-Host "  Import-Certificate -FilePath `"$cerPath`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
