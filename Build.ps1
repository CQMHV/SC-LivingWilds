# SPDX-License-Identifier: AGPL-3.0-only

param(
    [string]$SurvivalcraftDir = $env:SURVIVALCRAFT_DIR,
    [string]$DotNet = 'dotnet',
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$manifest = Join-Path $PSScriptRoot 'modinfo.json'
$metadata = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if ($metadata.Version -notmatch '\A(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\z') {
    throw 'Set a major.minor.patch Version in modinfo.json.'
}
if (!$SurvivalcraftDir) {
    throw 'Pass -SurvivalcraftDir or set SURVIVALCRAFT_DIR to the game installation directory.'
}
if (!$OutputPath) {
    $OutputPath = Join-Path $PSScriptRoot "bin/LivingWilds-$($metadata.Version).netmod"
}

$gameDirectory = (Resolve-Path -LiteralPath $SurvivalcraftDir).Path
$project = Join-Path $PSScriptRoot 'LivingWilds.csproj'
& $DotNet build $project -c Release -nologo "-p:SurvivalcraftDir=$gameDirectory"
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

$archivePath = [IO.Path]::GetFullPath($OutputPath)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archivePath)) | Out-Null
$archive = [IO.Compression.ZipArchive]::new(
    [IO.File]::Create($archivePath), [IO.Compression.ZipArchiveMode]::Create
)
try {
    $assembly = Join-Path $PSScriptRoot 'bin/Release/net10.0/LivingWilds.dll'
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $assembly, 'LivingWilds.dll') | Out-Null
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $manifest, 'modinfo.json') | Out-Null
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'LICENSE'), 'LICENSE') | Out-Null
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $archive, (Join-Path $PSScriptRoot 'licenses/Harmony-MIT.txt'), 'licenses/Harmony-MIT.txt'
    ) | Out-Null
}
finally {
    $archive.Dispose()
}
$archivePath
