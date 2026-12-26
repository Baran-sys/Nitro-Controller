param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Output = "dist",
    [bool]$SelfContained = $true
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $scriptDir
Set-Location $root

$outputPath = if ([System.IO.Path]::IsPathRooted($Output)) { $Output } else { Join-Path $root $Output }
$outputPath = [System.IO.Path]::GetFullPath($outputPath)
$rootPrefix = [System.IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
if (-not $outputPath.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Publish output must be a subdirectory of the repository."
}
# Only clean dedicated artifact directories, never source or the repository root.
$relativeOutput = $outputPath.Substring($rootPrefix.Length)
if (($relativeOutput -split '[\\/]')[0] -notin @('dist', 'publish')) {
    throw "Publish output must be under dist or publish."
}
$ancestor = $outputPath
while ($ancestor.Length -ge $rootPrefix.Length) {
    if ((Test-Path -LiteralPath $ancestor) -and
        ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
        throw "Publish output cannot traverse a symbolic link or junction."
    }
    $ancestor = Split-Path -Parent $ancestor
}

if (Test-Path -LiteralPath $outputPath) {
    $locked = @()
    Get-ChildItem -LiteralPath $outputPath -Force | ForEach-Object {
        try {
            Remove-Item -LiteralPath $_.FullName -Recurse -Force
        }
        catch {
            $locked += $_.Name
        }
    }
    if ($locked -contains "NitroController.exe") {
        throw "Could not replace NitroController.exe in '$outputPath'. Close the running app and publish again."
    }
    if ($locked.Count -gt 0) {
        Write-Host "Left locked files in place: $($locked -join ', ')"
    }
}

New-Item -ItemType Directory -Path $outputPath -Force | Out-Null

$selfContainedFlag = if ($SelfContained) { "true" } else { "false" }
$compressArg = if ($SelfContained) { "-p:EnableCompressionInSingleFile=true" } else { "-p:EnableCompressionInSingleFile=false" }

dotnet publish NitroController.Frontend\NitroController.Frontend.csproj `
    -c $Configuration `
    -r $Runtime `
    --self-contained $selfContainedFlag `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:IncludeAllContentForSelfExtract=true `
    $compressArg `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outputPath

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$publishedExe = Join-Path $outputPath "NitroController.Frontend.exe"
$releaseExe = Join-Path $outputPath "NitroController.exe"
if (Test-Path -LiteralPath $publishedExe) {
    Move-Item -LiteralPath $publishedExe -Destination $releaseExe -Force
}
if (-not (Test-Path -LiteralPath $releaseExe -PathType Leaf)) {
    throw "Publish did not produce NitroController.exe."
}

$pdb = Join-Path $outputPath "NitroController.pdb"
if (Test-Path -LiteralPath $pdb) {
    Remove-Item -LiteralPath $pdb -Force
}
$frontendPdb = Join-Path $outputPath "NitroController.Frontend.pdb"
if (Test-Path -LiteralPath $frontendPdb) {
    Remove-Item -LiteralPath $frontendPdb -Force
}

$sys = Join-Path $outputPath "NitroController.sys"
if (Test-Path -LiteralPath $sys) {
    try {
        Remove-Item -LiteralPath $sys -Force
    }
    catch {
        Write-Host "NitroController.sys is locked. Close Nitro-Controller so it is not left next to the exe."
    }
}

$hash = (Get-FileHash -LiteralPath $releaseExe -Algorithm SHA256).Hash.ToLowerInvariant()
$shaLine = "$hash  NitroController.exe"
Set-Content -LiteralPath (Join-Path $outputPath "NitroController.exe.sha256") -Value $shaLine -Encoding ASCII
Set-Content -LiteralPath (Join-Path $outputPath "SHA256SUMS") -Value $shaLine -Encoding ASCII

Write-Host "Published (SHA-256: $hash):"
Get-ChildItem -LiteralPath $outputPath -Force | Select-Object Name, Length, LastWriteTime
