#Requires -Version 5.1
<#
.SYNOPSIS
  Create a replacement Fridge Door signing certificate after the current one expires.

.DESCRIPTION
  Current releases are signed with the existing Elementary packaging certificate.
  Use this script only when that certificate is near expiry and a replacement is needed.
  Creates a self-signed code-signing certificate whose subject matches the
  package Publisher, CN=16499A74-7239-425D-8D4D-A75684AF24BE. The key is RSA 3072 or larger, the signature
  hash is SHA256, and the certificate has the code-signing EKU. Exports the public
  .cer for the Surface.
  Optionally exports a password-protected .pfx. Keep the .pfx and its password
  outside this repository. Never commit them.

  Every App Installer update must keep the package Publisher
  CN=16499A74-7239-425D-8D4D-A75684AF24BE. After a replacement certificate is created,
  trust the new FridgeDoor.cer on the Surface before installing a package signed with it.

.EXAMPLE
  .\scripts\New-SigningCertificate.ps1
  .\scripts\New-SigningCertificate.ps1 -PfxPath "$env:USERPROFILE\FridgeDoor-signing.pfx"
#>
[CmdletBinding()]
param(
    [string]$CerPath = "",
    [string]$PfxPath = "",
    [int]$Years = 10,
    [ValidateSet(3072, 4096)]
    [int]$KeyLength = 3072,
    [string]$Subject = "CN=16499A74-7239-425D-8D4D-A75684AF24BE"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

if (-not $CerPath) {
    $CerPath = Join-Path $repoRoot "FridgeDoor.cer"
}

function Test-InsideRepo([string]$path) {
    if (-not $path) { return $false }
    $full = [System.IO.Path]::GetFullPath($path)
    $root = [System.IO.Path]::GetFullPath($repoRoot).TrimEnd('\') + '\'
    return $full.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)
}

if ($PfxPath -and (Test-InsideRepo $PfxPath)) {
    throw "Refusing to write a .pfx inside the repository. Choose a path outside $repoRoot."
}

$existing = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object {
        $_.Subject -eq $Subject -and
        $_.HasPrivateKey -and
        $_.NotAfter -gt (Get-Date).AddYears(2) -and
        $_.PublicKey.Key.KeySize -ge 3072
    } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if ($existing) {
    Write-Host "A signing certificate for $Subject already lasts until $($existing.NotAfter.ToString('yyyy-MM-dd'))."
    Write-Host "Thumbprint $($existing.Thumbprint)"
    $cert = $existing
} else {
    $cert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject $Subject `
        -KeyAlgorithm RSA `
        -KeyLength $KeyLength `
        -HashAlgorithm SHA256 `
        -KeyUsage DigitalSignature `
        -FriendlyName "Fridge Door signing" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotAfter (Get-Date).AddYears($Years) `
        -KeyExportPolicy Exportable `
        -TextExtension @(
            "2.5.29.37={text}1.3.6.1.5.5.7.3.3",
            "2.5.29.19={text}"
        )
    Write-Host "Created $($cert.Subject), valid until $($cert.NotAfter.ToString('yyyy-MM-dd'))."
    Write-Host "Thumbprint $($cert.Thumbprint)"
}

$cerDir = Split-Path -Parent ([System.IO.Path]::GetFullPath($CerPath))
if ($cerDir -and -not (Test-Path $cerDir)) {
    New-Item -ItemType Directory -Path $cerDir | Out-Null
}
Export-Certificate -Cert $cert -FilePath $CerPath | Out-Null
Write-Host "Wrote public certificate $CerPath"
Write-Host "Copy that .cer to the Surface and trust it once:"
Write-Host "  Import-Certificate -FilePath .\FridgeDoor.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople"

if ($PfxPath) {
    $password = Read-Host "Password for the .pfx backup" -AsSecureString
    $pfxDir = Split-Path -Parent ([System.IO.Path]::GetFullPath($PfxPath))
    if ($pfxDir -and -not (Test-Path $pfxDir)) {
        New-Item -ItemType Directory -Path $pfxDir | Out-Null
    }
    Export-PfxCertificate -Cert $cert -FilePath $PfxPath -Password $password | Out-Null
    Write-Host "Wrote private-key backup $PfxPath"
    Write-Host "Store the .pfx and its password offline. Do not commit either one."
} else {
    Write-Host "No .pfx was written. Re-run with -PfxPath pointing outside the repo if you want a backup of the private key."
}
