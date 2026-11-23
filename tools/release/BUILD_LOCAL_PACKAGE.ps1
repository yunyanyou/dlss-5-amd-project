[CmdletBinding()]
param([string]$Root = '', [string]$Version = '')
$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
if (-not $Version) {
    $vf = Join-Path $Root 'VERSION'
    $Version = if (Test-Path -LiteralPath $vf) { ([IO.File]::ReadAllText($vf)).Trim() } else { '2.0.0' }
}
$name = "OptiScaler-NR-Win-$Version"
$optiDir = Join-Path (Split-Path $Root -Parent) 'chs-build\host-release'
$optiParam = @{}
if (Test-Path -LiteralPath (Join-Path $optiDir 'OptiScaler.dll') -PathType Leaf) {
    $optiParam['-OptiDir'] = $optiDir
}
& (Join-Path $PSScriptRoot 'PACKAGE_RELEASE.ps1') -Version $Version -Name $name -OutDir 'dist' @optiParam
