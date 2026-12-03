[CmdletBinding()]
param(
    [string]$Root = '',
    [string]$Version = '',
    [string]$OptiArchive = '',
    [string]$OptiDir = '',
    [string]$MochiArchive = '',
    [string]$MochiLangArchive = '',
    [string]$MochiDir = '',
    [string]$OpenRrArchive = '',
    [string]$OpenRrDir = '',
    [string]$OpenSrArchive = '',
    [string]$OpenSrDir = '',
    [string]$CameraFiltersArchive = '',
    [string]$OptiPatcherFile = '',
    [string]$UpstreamDir = '',
    [switch]$RefreshOptiPatcher
)
$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
if (-not $Version) {
    $vf = Join-Path $Root 'VERSION'
    $Version = if (Test-Path -LiteralPath $vf) { ([IO.File]::ReadAllText($vf)).Trim() } else { '2.0.0' }
}
$name = "OptiScaler-NR-Win-$Version"
if (-not $OptiDir) {
    $localOptiDir = Join-Path (Split-Path $Root -Parent) 'chs-build\host-release'
    if (Test-Path -LiteralPath (Join-Path $localOptiDir 'OptiScaler.dll') -PathType Leaf) {
        $OptiDir = $localOptiDir
    }
}
& (Join-Path $PSScriptRoot 'PACKAGE_RELEASE.ps1') `
    -Version $Version `
    -Name $name `
    -OutDir 'dist' `
    -OptiArchive $OptiArchive `
    -OptiDir $OptiDir `
    -MochiArchive $MochiArchive `
    -MochiLangArchive $MochiLangArchive `
    -MochiDir $MochiDir `
    -OpenRrArchive $OpenRrArchive `
    -OpenRrDir $OpenRrDir `
    -OpenSrArchive $OpenSrArchive `
    -OpenSrDir $OpenSrDir `
    -CameraFiltersArchive $CameraFiltersArchive `
    -OptiPatcherFile $OptiPatcherFile `
    -UpstreamDir $UpstreamDir `
    -RefreshOptiPatcher:$RefreshOptiPatcher
