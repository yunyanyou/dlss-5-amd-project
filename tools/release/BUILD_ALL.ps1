# tools/release/BUILD_ALL.ps1
[CmdletBinding()]
param(
    [switch]$SkipCompile,
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$chsBuildDir = Join-Path (Split-Path $projectRoot -Parent) 'chs-build'
$optiChsDir = Join-Path $chsBuildDir 'OptiScaler_chs'
$hostReleaseDir = Join-Path $chsBuildDir 'host-release'

if (-not $SkipCompile) {
    Write-Host "[BUILD_ALL] 1/3 正在编译汉化版 OptiScaler.dll..." -ForegroundColor Cyan
    $pyScript = @"
import subprocess, sys
cmd = ['C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/MSBuild.exe', 'OptiScaler.sln', '-p:Configuration=Release', '-p:Platform=x64', '-m', '-v:m', '-clp:ErrorsOnly;Summary']
r = subprocess.run(cmd, cwd=r'$optiChsDir', capture_output=True, text=True)
if r.returncode != 0:
    print(r.stdout)
    print(r.stderr, file=sys.stderr)
    sys.exit(r.returncode)
"@
    $tmpPy = Join-Path $chsBuildDir 'tmp_build.py'
    Set-Content -Path $tmpPy -Value $pyScript -Encoding utf8
    try {
        & python $tmpPy
        if ($LASTEXITCODE -ne 0) {
            throw "MSBuild 编译失败，退出码: $LASTEXITCODE"
        }
    } finally {
        if (Test-Path $tmpPy) { Remove-Item $tmpPy -Force }
    }

    $compiledDll = Join-Path $optiChsDir 'x64\Release\a\OptiScaler.dll'
    if (-not (Test-Path -LiteralPath $compiledDll)) {
        throw "未找到编译生成的 DLL: $compiledDll"
    }

    Write-Host "[BUILD_ALL] 2/3 正在同步最新编译的 OptiScaler.dll 到 host-release..." -ForegroundColor Cyan
    if (-not (Test-Path -LiteralPath $hostReleaseDir)) {
        New-Item -ItemType Directory -Path $hostReleaseDir -Force | Out-Null
    }
    Copy-Item -LiteralPath $compiledDll -Destination (Join-Path $hostReleaseDir 'OptiScaler.dll') -Force
} else {
    Write-Host "[BUILD_ALL] 跳过编译，使用现有 host-release 中的 OptiScaler.dll" -ForegroundColor Yellow
}

Write-Host "[BUILD_ALL] 3/3 正在执行主工程打包 (BUILD_LOCAL_PACKAGE.ps1)..." -ForegroundColor Cyan
$buildPkgScript = Join-Path $PSScriptRoot 'BUILD_LOCAL_PACKAGE.ps1'
$params = @{}
if ($Version) { $params['-Version'] = $Version }

& $buildPkgScript @params
Write-Host "[BUILD_ALL] 全部打包完成！" -ForegroundColor Green
