# Writes the three winget manifest files for a finished Setup, in the folder layout of microsoft/winget-pkgs.
# Example: .\packaging\winget\new-manifest.ps1 -Version 3.8.0 -Setup dist\NitroController-3.8.0-Setup.exe
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string]$Version,
    [Parameter(Mandatory)] [string]$Setup,
    [string]$Url = "https://github.com/Baran-sys/Nitro-Controller/releases/download/v$Version/NitroController-$Version-Setup.exe",
    [string]$ReleaseDate = (Get-Date -Format 'yyyy-MM-dd'),
    [string]$Output = 'dist\winget'
)

$ErrorActionPreference = 'Stop'
$id = 'Baran-sys.NitroController'
$schema = '1.28.0'
$repo = 'https://github.com/Baran-sys/Nitro-Controller'
$hash = (Get-FileHash -LiteralPath $Setup -Algorithm SHA256).Hash

$installer = @"
PackageIdentifier: $id
PackageVersion: $Version
InstallerType: inno
Scope: machine
UpgradeBehavior: install
ElevationRequirement: elevatesSelf
ProductCode: '{8D6B5F7A-9C3E-4A21-A01E-77F5C1E90A4B}_is1'
ReleaseDate: $ReleaseDate
Installers:
- Architecture: x64
  InstallerUrl: $Url
  InstallerSha256: $hash
ManifestType: installer
ManifestVersion: $schema
"@

$locale = @"
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: Baran-sys
PublisherUrl: https://github.com/Baran-sys
PublisherSupportUrl: $repo/issues
PackageName: Nitro-Controller
PackageUrl: $repo
License: MIT
LicenseUrl: $repo/blob/main/LICENSE
ShortDescription: Open-source hardware control, fan curves, RGB lighting, and overlay for Acer Nitro and Predator laptops.
Tags:
- acer
- fan-control
- nitro
- predator
- rgb
ReleaseNotesUrl: $repo/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema
"@

$main = @"
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@

$folder = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) "$Output\manifests\b\Baran-sys\NitroController\$Version"))
New-Item -ItemType Directory -Force $folder | Out-Null
foreach ($file in @(@('.installer', 'installer', $installer), @('.locale.en-US', 'defaultLocale', $locale), @('', 'version', $main))) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$($file[1]).$schema.schema.json`n`n$($file[2])`n" -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText("$folder\$id$($file[0]).yaml", $text)
}
$folder
