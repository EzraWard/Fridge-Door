#Requires -Version 5.1
<#
.SYNOPSIS
  Bump the package version, build Native AOT MSIX packages for x86, x64, and ARM64, bundle them, sign the bundle, and write App Installer assets.

.DESCRIPTION
  Reads packaging/release-config.json. Each release builds win-x86, win-x64, and win-arm64,
  combines the packages into WardFamilyCalendar.msixbundle, sets the bundle identity
  version to the package manifest version, and points the .appinstaller at that bundle.
  By default the script writes a local release folder. Pass -PublishGitHub to create a GitHub Release
  after the GitHub CLI is signed in. Publish beta builds as a normal release, not a prerelease:
  GitHub /releases/latest skips prereleases, and the .appinstaller URLs use that path.

.EXAMPLE
  .\scripts\Publish-Release.ps1
  .\scripts\Publish-Release.ps1 -NoBump
  .\scripts\Publish-Release.ps1 -PublishGitHub
#>
[CmdletBinding()]
param(
    [switch]$NoBump,
    [switch]$PublishGitHub,
    [string]$CertificateThumbprint = "",
    [string]$MsBuildPath = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
)

$ErrorActionPreference = "Stop"

function Get-BundleIdentityVersion([string]$bundlePath) {
    $extract = Join-Path $env:TEMP ("wfc-bundle-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $extract | Out-Null
    try {
        $zipPath = Join-Path $extract "bundle.zip"
        Copy-Item $bundlePath $zipPath
        $unpacked = Join-Path $extract "unpacked"
        Expand-Archive $zipPath $unpacked -Force
        $manifestPath = Join-Path $unpacked "AppxMetadata\AppxBundleManifest.xml"
        if (-not (Test-Path $manifestPath)) { throw "Bundle manifest missing from $bundlePath" }
        [xml]$bundleManifest = Get-Content $manifestPath
        $version = $bundleManifest.Bundle.Identity.Version
        if (-not $version) {
            $ns = New-Object System.Xml.XmlNamespaceManager $bundleManifest.NameTable
            $ns.AddNamespace("b", "http://schemas.microsoft.com/appx/2013/bundle")
            $version = $bundleManifest.SelectSingleNode("/b:Bundle/b:Identity", $ns).Version
        }
        if (-not $version) { throw "Could not read the bundle identity version from $bundlePath" }
        return $version
    } finally {
        if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$configPath = Join-Path $repoRoot "packaging\release-config.json"
$manifestPath = Join-Path $repoRoot "src\WardFamilyCalendar\Package.appxmanifest"
$projectPath = Join-Path $repoRoot "src\WardFamilyCalendar\WardFamilyCalendar.csproj"
$templatePath = Join-Path $repoRoot "packaging\WardFamilyCalendar.appinstaller.template"

if (-not (Test-Path $configPath)) { throw "Missing $configPath" }
$config = Get-Content $configPath -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($config.baseUrl)) {
    throw "packaging/release-config.json is missing baseUrl."
}

$platformByArch = @{
    "x86" = "x86"
    "x64" = "x64"
    "arm64" = "ARM64"
}
$architectures = @($config.architectures)
if ($architectures.Count -eq 0) {
    throw "packaging/release-config.json is missing architectures."
}

[xml]$manifest = Get-Content $manifestPath
$currentVersion = [Version]$manifest.Package.Identity.Version
if (-not $NoBump) {
    $nextVersion = "{0}.{1}.{2}.{3}" -f $currentVersion.Major, $currentVersion.Minor, $currentVersion.Build, ($currentVersion.Revision + 1)
    $manifest.Package.Identity.Version = $nextVersion
    $manifest.Save($manifestPath)
    Write-Host "Bumped package version $currentVersion -> $nextVersion"
} else {
    $nextVersion = $currentVersion.ToString()
}

$env:PATH = "C:\Program Files\dotnet;" + $env:PATH
$env:DOTNET_ROOT = "C:\Program Files\dotnet"
if (-not (Test-Path $MsBuildPath)) { throw "MSBuild not found at $MsBuildPath" }

$releaseDir = Join-Path $repoRoot "artifacts\release\$nextVersion"
$bundleInput = Join-Path $releaseDir "bundle-input"
if (Test-Path $bundleInput) { Remove-Item $bundleInput -Recurse -Force }
New-Item -ItemType Directory -Path $bundleInput -Force | Out-Null

foreach ($arch in $architectures) {
    $platform = $platformByArch[$arch.ToLowerInvariant()]
    if (-not $platform) { throw "Unsupported architecture '$arch'. Use x86, x64, or arm64." }

    Write-Host "Building Native AOT Release for $platform"
    & $MsBuildPath $projectPath /p:Configuration=Release /p:Platform=$platform /restore /v:m /nologo
    if ($LASTEXITCODE -ne 0) { throw "Release build failed for $platform with exit code $LASTEXITCODE" }

    $builtMsix = Get-ChildItem (Join-Path $repoRoot "src\WardFamilyCalendar\AppPackages") -Recurse -Filter "WardFamilyCalendar_${nextVersion}_${platform}.msix" |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if (-not $builtMsix) {
        $builtMsix = Get-ChildItem (Join-Path $repoRoot "src\WardFamilyCalendar\AppPackages") -Recurse -Filter "WardFamilyCalendar_${nextVersion}_$($arch.ToLowerInvariant()).msix" |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
    }
    if (-not $builtMsix) { throw "Could not find the Release MSIX for version $nextVersion platform $platform" }

    $packageDir = Join-Path $releaseDir "packages\$platform"
    if (Test-Path $packageDir) { Remove-Item $packageDir -Recurse -Force }
    New-Item -ItemType Directory -Path $packageDir -Force | Out-Null
    Copy-Item $builtMsix.FullName (Join-Path $packageDir $builtMsix.Name) -Force
    Copy-Item $builtMsix.FullName (Join-Path $bundleInput $builtMsix.Name) -Force
    Write-Host "Packaged $($builtMsix.Name)"
}

$cert = $null
if ($CertificateThumbprint) {
    $cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $CertificateThumbprint -and $_.HasPrivateKey } |
        Select-Object -First 1
}
if (-not $cert) {
    $cert = Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $config.publisher -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1
}
if (-not $cert) {
    throw "No signing certificate for $($config.publisher) with a private key was found. Run .\scripts\New-SigningCertificate.ps1 on this PC, then publish again. Every update must be signed with that same certificate."
}
if ($cert.Subject -ne $config.publisher) {
    throw "Signing certificate subject $($cert.Subject) does not match package Publisher $($config.publisher)."
}
if ($cert.NotAfter -lt (Get-Date).AddDays(30)) {
    Write-Warning "Signing certificate expires $($cert.NotAfter.ToString('yyyy-MM-dd')). Create a long-lived replacement with .\scripts\New-SigningCertificate.ps1 before that date, and trust the new .cer on the Surface."
}

$cerOut = Join-Path $releaseDir $config.certificateFileName
Export-Certificate -Cert $cert -FilePath $cerOut | Out-Null

$signTool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Recurse -Filter signtool.exe |
    Where-Object { $_.FullName -match "\\x64\\signtool.exe$" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1
if (-not $signTool) { throw "signtool.exe was not found" }

# MakeAppx requires every package in the bundle to be signed with the same certificate.
Get-ChildItem $bundleInput -Filter *.msix | ForEach-Object {
    & $signTool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $_.FullName
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $($_.Name)" }
}

$makeAppx = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Recurse -Filter makeappx.exe |
    Where-Object { $_.FullName -match "\\x64\\makeappx.exe$" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1
if (-not $makeAppx) { throw "makeappx.exe was not found" }

$bundleOut = Join-Path $releaseDir $config.bundleFileName
if (Test-Path $bundleOut) { Remove-Item $bundleOut -Force }
# Without /bv, MakeAppx stamps the bundle with the current date and time.
# App Installer then rejects the bundle because MainBundle Version does not match.
& $makeAppx.FullName bundle /d $bundleInput /p $bundleOut /bv $nextVersion /o
if ($LASTEXITCODE -ne 0) { throw "MakeAppx bundle failed with exit code $LASTEXITCODE" }

& $signTool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $bundleOut
if ($LASTEXITCODE -ne 0) { throw "signtool failed for the bundle" }
& $signTool.FullName verify /pa $bundleOut
if ($LASTEXITCODE -ne 0) {
    # A self-signed publisher is trusted only after the .cer is imported. Confirm the signature itself.
    $signature = Get-AuthenticodeSignature $bundleOut
    if ($signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        throw "signtool verify failed and the bundle signer does not match $($cert.Thumbprint)"
    }
    Write-Warning "signtool verify /pa did not trust the chain on this PC. Bundle is signed by $($cert.Thumbprint)."
}

$baseUrl = $config.baseUrl.TrimEnd("/")
$appInstaller = Get-Content $templatePath -Raw
$winuiPackage = Get-ChildItem (Join-Path $env:USERPROFILE ".nuget\packages\microsoft.ui.xaml") -Directory |
    Sort-Object { [Version]$_.Name } -Descending |
    Select-Object -First 1
if (-not $winuiPackage) { throw "Microsoft.UI.Xaml NuGet package was not restored." }
$winuiVersion = $null
foreach ($arch in @("x86", "x64", "arm64")) {
    $frameworkAppx = Join-Path $winuiPackage.FullName "tools\AppX\$arch\Release\Microsoft.UI.Xaml.2.8.appx"
    if (-not (Test-Path $frameworkAppx)) { throw "Missing WinUI framework package $frameworkAppx" }
    $frameworkOut = Join-Path $releaseDir "Microsoft.UI.Xaml.2.8.$arch.appx"
    Copy-Item $frameworkAppx $frameworkOut -Force
    if (-not $winuiVersion) {
        $frameworkExtract = Join-Path $env:TEMP ("wfc-winui-" + [guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Path $frameworkExtract | Out-Null
        try {
            Copy-Item $frameworkAppx (Join-Path $frameworkExtract "framework.zip")
            Expand-Archive (Join-Path $frameworkExtract "framework.zip") (Join-Path $frameworkExtract "unpacked") -Force
            [xml]$frameworkManifest = Get-Content (Join-Path $frameworkExtract "unpacked\AppxManifest.xml")
            $winuiVersion = $frameworkManifest.Package.Identity.Version
        } finally {
            if (Test-Path $frameworkExtract) { Remove-Item $frameworkExtract -Recurse -Force }
        }
    }
}
if (-not $winuiVersion) { throw "Could not read the Microsoft.UI.Xaml.2.8 package version." }

$appInstaller = $appInstaller.Replace("{{VERSION}}", $nextVersion)
$appInstaller = $appInstaller.Replace("{{BASE_URL}}", $baseUrl)
$appInstaller = $appInstaller.Replace("{{WINUI_VERSION}}", $winuiVersion)
$appInstaller = $appInstaller.Replace("https://github.com/EzraWard/Fridge-Door/releases/latest/download", $baseUrl)
$appInstaller = $appInstaller.Replace("{{APPINSTALLER_FILE}}", $config.appInstallerFileName)
$appInstaller = $appInstaller.Replace("{{PACKAGE_NAME}}", $config.packageName)
$appInstaller = $appInstaller.Replace("{{PUBLISHER}}", $config.publisher)
$appInstaller = $appInstaller.Replace("{{BUNDLE_FILE}}", $config.bundleFileName)
$appInstaller = $appInstaller.Replace("{{HOURS}}", [string]$config.hoursBetweenUpdateChecks)
$appInstallerOut = Join-Path $releaseDir $config.appInstallerFileName
[IO.File]::WriteAllText($appInstallerOut, $appInstaller)

$bundleVersion = Get-BundleIdentityVersion $bundleOut
[xml]$writtenInstaller = Get-Content $appInstallerOut
$installerVersion = $writtenInstaller.AppInstaller.MainBundle.Version
if (-not $installerVersion) {
    $installerNs = New-Object System.Xml.XmlNamespaceManager $writtenInstaller.NameTable
    $installerNs.AddNamespace("ai", "http://schemas.microsoft.com/appx/appinstaller/2021")
    $installerVersion = $writtenInstaller.SelectSingleNode("/ai:AppInstaller/ai:MainBundle", $installerNs).Version
}
if ($bundleVersion -ne $nextVersion -or $installerVersion -ne $nextVersion -or $bundleVersion -ne $installerVersion) {
    throw "Bundle identity version '$bundleVersion' and appinstaller MainBundle version '$installerVersion' must both equal package version '$nextVersion'."
}
Write-Host "Bundle identity version $bundleVersion matches the appinstaller."

Write-Host "Release assets:"
Get-ChildItem $releaseDir -File | Format-Table Name, Length -AutoSize

if ($PublishGitHub) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw "GitHub CLI (gh) is required for -PublishGitHub"
    }
    $tag = "v$nextVersion"
    gh release create $tag $bundleOut, $appInstallerOut, $cerOut --title "Fridge Door $nextVersion" --notes "Native AOT MSIX bundle $nextVersion with App Installer auto-update."
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed" }
}
