<#
.SYNOPSIS
  Stage and zip the standalone OptiScaler ASI Launcher package from pinned upstream releases
  (defined in tools/build/upstream-pins.json; reuses matching archives in dist/upstream/ or cache/downloads/):
    - Official unmodified OptiScaler release (fetched/verified by tools/build/fetch-optiscaler.ps1)
    - DLSSNR-AMD + CJK language pack (fetched/verified by tools/build/fetch-upstream.ps1)
    - OpenRR-ASI (fetched/verified by tools/build/fetch-upstream.ps1)
    - OptiPatcher.asi (resolved/refreshed by tools/build/fetch-upstream.ps1)
    - RedOtter.exe + Setup.ps1
#>
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$OutDir = 'dist',
    [string]$Name = '',
    [string]$OptiArchive = '',
    [string]$OptiDir = '',
    [string]$MochiArchive = '',
    [string]$MochiArchive32 = '',
    [string]$MochiLangArchive = '',
    [string]$MochiDir = '',
    [string]$OpenRrArchive = '',
    [string]$OpenRrDir = '',
    [string]$OpenSrArchive = '',
    [string]$OpenSrDir = '',
    [string]$CameraFiltersArchive = '',
    [string]$OptiPatcherFile = '',
    [string]$UpstreamDir = '',
    [switch]$RefreshOptiPatcher,
    [string]$SigningThumbprint = '',
    [switch]$LocalTest,
    [int]$Jobs = 0
)
$ErrorActionPreference = 'Stop'

if ($Jobs -le 0) {
    $envJobs = 0
    if ($env:JOBS -and [int]::TryParse($env:JOBS, [ref]$envJobs) -and $envJobs -gt 0) {
        $Jobs = $envJobs
    } else {
        $Jobs = [Math]::Max(1, [Environment]::ProcessorCount)
    }
}
if ($Jobs -gt 16) { $Jobs = 16 }

function Get-Sha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [IO.File]::OpenRead($path)
        try { return ([BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '') }
        finally { $fs.Dispose() }
    } finally { $sha.Dispose() }
}

function Find-SevenZip {
    $candidates = New-Object System.Collections.Generic.List[string]
    foreach ($cmdName in @('7z.exe', '7zz', '7z', '7za')) {
        $cmd = Get-Command $cmdName -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd -and $cmd.Source) { [void]$candidates.Add($cmd.Source) }
    }
    foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($pf) { [void]$candidates.Add((Join-Path (Join-Path $pf '7-Zip') '7z.exe')) }
    }
    return $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}

function Initialize-ParallelPackageTool {
    if ('OptiScaler.ParallelPackageTool' -as [type]) { return }
    Add-Type -ReferencedAssemblies @('System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.IO.Compression.ZipFile', 'System.Collections', 'System.Collections.Concurrent', 'System.Text.RegularExpressions', 'System.Threading.Tasks.Parallel', 'System.Security.Cryptography') -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OptiScaler {
    public static class ParallelPackageTool {
        public static void CopyDirectoryTree(string srcDir, string dstDir) {
            Directory.CreateDirectory(dstDir);
            string[] dirs = Directory.GetDirectories(srcDir, "*", SearchOption.AllDirectories);
            int prefixLen = srcDir.TrimEnd('\\', '/').Length + 1;
            for (int i = 0; i < dirs.Length; i++) {
                Directory.CreateDirectory(Path.Combine(dstDir, dirs[i].Substring(prefixLen)));
            }
            string[] files = Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++) {
                string dest = Path.Combine(dstDir, files[i].Substring(prefixLen));
                File.Copy(files[i], dest, true);
            }
        }

        public static KeyValuePair<string, string>[] HashFiles(string stageDir, string[] fullPaths, int maxParallel) {
            int prefixLen = stageDir.TrimEnd('\\', '/').Length + 1;
            var results = new KeyValuePair<string, string>[fullPaths.Length];
            var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallel) };
            Parallel.For(0, fullPaths.Length, opts,
                () => SHA256.Create(),
                (i, state, sha) => {
                    string full = fullPaths[i];
                    string rel = full.Substring(prefixLen).Replace('\\', '/');
                    using (var fs = File.OpenRead(full)) {
                        string digest = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                        results[i] = new KeyValuePair<string, string>(rel, digest);
                    }
                    return sha;
                },
                sha => { if (sha != null) sha.Dispose(); }
            );
            return results;
        }

        public static void VerifyZipEntries(string zipPath, Dictionary<string, string> expectedEntries, string forbiddenPattern, string[] requiredEntries, int maxParallel) {
            var forbidden = new Regex(forbiddenPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var toVerify = new List<Tuple<int, string, long>>();
            using (var archive = ZipFile.OpenRead(zipPath)) {
                var entries = archive.Entries;
                for (int i = 0; i < entries.Count; i++) {
                    var entry = entries[i];
                    string relative = entry.FullName.Replace('\\', '/');
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (relative.StartsWith("./", StringComparison.Ordinal) || relative.StartsWith("/", StringComparison.Ordinal)) {
                        throw new InvalidDataException("Invalid archive entry path prefix: " + relative);
                    }
                    if (forbidden.IsMatch(entry.Name) || !expectedEntries.ContainsKey(relative) || !seen.Add(relative)) {
                        throw new InvalidDataException("Unexpected, forbidden or duplicate archive entry: " + relative);
                    }
                    toVerify.Add(Tuple.Create(i, relative, entry.Length));
                }
            }
            for (int i = 0; i < requiredEntries.Length; i++) {
                if (!seen.Contains(requiredEntries[i])) {
                    throw new InvalidDataException("Package archive missing required component: " + requiredEntries[i]);
                }
            }
            foreach (string key in expectedEntries.Keys) {
                if (!seen.Contains(key)) {
                    throw new InvalidDataException("Package archive missing expected file: " + key);
                }
            }
            // Schedule largest entries first to avoid single-core tail at the end of verification.
            toVerify.Sort((a, b) => b.Item3.CompareTo(a.Item3));
            var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallel) };
            try {
                Parallel.ForEach(
                    Partitioner.Create(toVerify, EnumerablePartitionerOptions.NoBuffering),
                    opts,
                    () => Tuple.Create(ZipFile.OpenRead(zipPath), SHA256.Create()),
                    (item, state, local) => {
                        var entry = local.Item1.Entries[item.Item1];
                        using (var stream = entry.Open()) {
                            string actual = BitConverter.ToString(local.Item2.ComputeHash(stream)).Replace("-", "");
                            if (!string.Equals(actual, expectedEntries[item.Item2], StringComparison.OrdinalIgnoreCase)) {
                                throw new InvalidDataException("Archive checksum mismatch: " + item.Item2);
                            }
                        }
                        return local;
                    },
                    local => {
                        if (local != null) {
                            if (local.Item2 != null) local.Item2.Dispose();
                            if (local.Item1 != null) local.Item1.Dispose();
                        }
                    }
                );
            } catch (AggregateException aex) {
                throw aex.Flatten().InnerException ?? aex;
            }
        }
    }
}
'@
}

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Version) {
    $vf = Join-Path $root 'VERSION'
    if (Test-Path -LiteralPath $vf -PathType Leaf) {
        $Version = (Get-Content -LiteralPath $vf -Encoding UTF8 -TotalCount 1).Trim()
    }
    if (-not $Version) { $Version = '2.0.0' }
}
if (-not $Name) { $Name = "OptiScaler-NR-Windows-$Version" }

$stage = Join-Path $root (Join-Path $OutDir $Name)
$zip   = Join-Path $root (Join-Path $OutDir ($Name + '.zip'))

# 1. Fetch / verify official OptiScaler + upstream ASI payloads
$fetchScript = Join-Path $root 'tools/build/fetch-optiscaler.ps1'
$optiInfo = & $fetchScript -OptiArchive $OptiArchive -OptiDir $OptiDir -UpstreamDir $UpstreamDir
$optiReleaseDir = $optiInfo.ReleaseDir
$optiLicense    = $optiInfo.LicensePath

$fetchUpstreamScript = Join-Path $root 'tools/build/fetch-upstream.ps1'
$upstreamInfo = & $fetchUpstreamScript `
    -UpstreamDir $UpstreamDir `
    -MochiArchive $MochiArchive `
    -MochiArchive32 $MochiArchive32 `
    -MochiLangArchive $MochiLangArchive `
    -MochiDir $MochiDir `
    -OpenRrArchive $OpenRrArchive `
    -OpenRrDir $OpenRrDir `
    -OpenSrArchive $OpenSrArchive `
    -OpenSrDir $OpenSrDir `
    -CameraFiltersArchive $CameraFiltersArchive `
    -OptiPatcherFile $OptiPatcherFile `
    -RefreshOptiPatcher:$RefreshOptiPatcher

# 2. Verify ASI payloads exist
$asiPayload = $upstreamInfo.DlssnrDir
$reShade32Entries = @(
    'reshade/ReShade32.dll',
    'reshade/dlssnr_amd.addon32',
    'reshade/vk-override/implicit_layer/ReShade32.json',
    'dxvk/x86/d3d9.dll',
    'dxvk/x86/dxgi.dll',
    'vulkan/x86/vulkan-1.dll'
)
foreach ($required in @(
    'OptiScaler/plugins/dlssnr-amd.asi',
    'nr_present_probe.exe',
    'dlssnr-amd/aco/rdna3/d3d12_outer.nra',
    'ini/dlssnr-amd-optiscaler.ini',
    'ini/dlssnr-amd-optiscaler-renodx.ini',
    'ini/dlssnr-amd-standalone.ini',
    'ini/dlssnr-amd-addon.ini',
    'standalone/dxgi.dll',
    'standalone/vk-override/implicit_layer/dlssnr_standalone.json',
    'reshade/ReShade64.dll',
    'reshade/dlssnr_amd.addon64',
    'reshade/ReShade.ini',
    'reshade/ReShadePreset.ini',
    'reshade/ReShadePreset-d3d9.ini',
    'reshade/vk-override/implicit_layer/ReShade64.json',
    'reshade/reshade-shaders/Shaders/DLSS5_Feed.fx',
    'dxvk/d3d9.dll',
    'dxvk/dxgi.dll',
    'dxvk/LICENSE.txt',
    'dxvk/version.txt',
    'vulkan/vulkan-1.dll',
    'vulkan/Vulkan-Loader-LICENSE.txt',
    'model-tools/dlssnr_extract_model.exe',
    'model-tools/dlssnr-int4-weights.exe',
    'model-tools/CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin.sha256',
    'model-tools/CC_SMALL_FP8_OPTIMIZED_INT4.bin.sha256',
    'model-tools/CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin.sha256',
    'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta',
    'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256',
    'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta',
    'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256'
) + $reShade32Entries) {
    if (-not (Test-Path -LiteralPath (Join-Path $asiPayload $required) -PathType Leaf)) {
        throw "dlssnr-amd payload incomplete: $required"
    }
}
$hasRdna4V2 = Test-Path -LiteralPath (Join-Path $asiPayload 'dlssnr-amd/aco/rdna4/d3d12_outer.nra') -PathType Leaf
$hasRdna4V1 = Test-Path -LiteralPath (Join-Path $asiPayload 'dlssnr-amd/aco/d3d12_outer.nra') -PathType Leaf
if (-not ($hasRdna4V2 -xor $hasRdna4V1)) {
    if ($hasRdna4V2 -and $hasRdna4V1) {
        throw 'dlssnr-amd payload mixes layoutSchema 1 (dlssnr-amd/aco/d3d12_outer.nra) and layoutSchema 2 (dlssnr-amd/aco/rdna4/d3d12_outer.nra).'
    }
    throw 'dlssnr-amd payload incomplete: missing dlssnr-amd/aco/rdna4/d3d12_outer.nra (or legacy dlssnr-amd/aco/d3d12_outer.nra)'
}
$rdna4OuterRel = if ($hasRdna4V2) { 'dlssnr-amd/aco/rdna4/d3d12_outer.nra' } else { 'dlssnr-amd/aco/d3d12_outer.nra' }
if (Test-Path -LiteralPath (Join-Path $asiPayload 'dlssnr-amd/shaders/d3d12')) {
    throw 'dlssnr-amd payload still contains retired dlssnr-amd/shaders/d3d12 directory.'
}
$retiredHlsl = Get-ChildItem -LiteralPath (Join-Path $asiPayload 'dlssnr-amd/shaders') -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in '.hlsl', '.hlsli' } | Select-Object -First 1
if ($retiredHlsl) {
    throw "dlssnr-amd payload still contains retired HLSL shader: $($retiredHlsl.FullName)"
}
$openRrPayload = $upstreamInfo.OpenRrDir
$openRrAsiV2Src = $null
foreach ($cand in @('OptiScaler/plugins/OtterRR.asi', 'OtterRR.asi', 'plugins/OtterRR.asi')) {
    $p = Join-Path $openRrPayload $cand
    if (Test-Path -LiteralPath $p -PathType Leaf) { $openRrAsiV2Src = $p; break }
}
$openRrAsiV1Src = $null
foreach ($cand in @('OptiScaler/plugins/openrr-amd.asi', 'openrr-amd.asi', 'OptiScaler/plugins/openrr.asi', 'plugins/openrr-amd.asi', 'plugins/openrr.asi')) {
    $p = Join-Path $openRrPayload $cand
    if (Test-Path -LiteralPath $p -PathType Leaf) { $openRrAsiV1Src = $p; break }
}
$hasOpenRrV2 = [bool]$openRrAsiV2Src
$hasOpenRrV1 = [bool]$openRrAsiV1Src
if (-not ($hasOpenRrV2 -xor $hasOpenRrV1)) {
    if ($hasOpenRrV2 -and $hasOpenRrV1) {
        throw 'openrr payload mixes layoutSchema 2 (OtterRR.asi) and legacy layoutSchema 1 (openrr-amd.asi).'
    }
    throw 'openrr payload missing OptiScaler/plugins/OtterRR.asi (or legacy openrr-amd.asi).'
}
$openRrAsiSrc   = if ($hasOpenRrV2) { $openRrAsiV2Src } else { $openRrAsiV1Src }
$openRrAsiName  = if ($hasOpenRrV2) { 'OtterRR.asi' } else { 'openrr-amd.asi' }
$openRrDirName  = if ($hasOpenRrV2) { 'OtterRR' } else { 'openrr-amd' }
$openRrIniName  = if ($hasOpenRrV2) { 'OtterRR.ini' } else { 'openrr-amd.ini' }
$openRrLicRel   = if ($hasOpenRrV2) { 'Licenses/OtterRR_LICENSE.txt' } else { 'Licenses/OpenRR_LICENSE.txt' }
$openRrThirdRel = if ($hasOpenRrV2) { 'Licenses/OtterRR_THIRD_PARTY.md' } else { 'Licenses/OpenRR_THIRD_PARTY.md' }
$reqOpenRrDirs = @(
    "$openRrDirName/shaders",
    "$openRrDirName/shaders-gfx11",
    "$openRrDirName/aco/gfx1201/openrr-d3d12-v1",
    "$openRrDirName/aco/gfx1200/openrr-d3d12-v1",
    "$openRrDirName/lang/fonts"
)
if ($hasOpenRrV2) {
    $reqOpenRrDirs += @("$openRrDirName/patches", "$openRrDirName/tools")
}
foreach ($reqOpenRrDir in $reqOpenRrDirs) {
    if (-not (Test-Path -LiteralPath (Join-Path $openRrPayload $reqOpenRrDir) -PathType Container)) {
        throw "openrr payload missing $reqOpenRrDir."
    }
}
$reqOpenRrFiles = @(
    "$openRrDirName/aco/gfx1201/openrr-d3d12-v1/manifest.msgpack",
    "$openRrDirName/aco/gfx1200/openrr-d3d12-v1/manifest.msgpack",
    "$openRrDirName/lang/zh-CN.txt",
    "$openRrDirName/lang/fonts/NotoSansCJKsc-Regular.ttf"
)
if ($hasOpenRrV2) {
    $reqOpenRrFiles += "$openRrDirName/tools/otterrr-cap-check.exe"
}
foreach ($reqOpenRrFile in $reqOpenRrFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $openRrPayload $reqOpenRrFile) -PathType Leaf)) {
        throw "openrr payload missing $reqOpenRrFile."
    }
}
$optiPatcherAsiSrc = $upstreamInfo.OptiPatcherAsi
if (-not $optiPatcherAsiSrc -or -not (Test-Path -LiteralPath $optiPatcherAsiSrc -PathType Leaf)) {
    throw 'optipatcher payload missing OptiScaler/plugins/OptiPatcher.asi.'
}
$rtxRemixMcPayload = $upstreamInfo.RtxRemixMcDir
if (-not $rtxRemixMcPayload -or -not (Test-Path -LiteralPath (Join-Path $rtxRemixMcPayload 'rtx-remix-mc/remixbridge.dll') -PathType Leaf)) {
    throw 'rtx-remix-mc payload missing rtx-remix-mc/remixbridge.dll.'
}
$openSrPayload = $upstreamInfo.OpenSrDir
$openSrAsiSrc = $null
foreach ($cand in @('OptiScaler/plugins/opensr-amd.asi', 'opensr-amd.asi', 'plugins/opensr-amd.asi')) {
    $p = Join-Path $openSrPayload $cand
    if (Test-Path -LiteralPath $p -PathType Leaf) { $openSrAsiSrc = $p; break }
}
if (-not $openSrAsiSrc) {
    throw 'opensr payload missing OptiScaler/plugins/opensr-amd.asi.'
}
foreach ($reqOpenSrDir in @('opensr-amd/shaders', 'opensr-amd/shaders-gfx11', 'opensr-amd/lang')) {
    if (-not (Test-Path -LiteralPath (Join-Path $openSrPayload $reqOpenSrDir) -PathType Container)) {
        throw "opensr payload missing $reqOpenSrDir."
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $openSrPayload 'opensr-amd/lang/zh-CN.txt') -PathType Leaf)) {
    throw 'opensr payload missing opensr-amd/lang/zh-CN.txt.'
}
$cameraFiltersPayload = $upstreamInfo.CameraFiltersDir
$cameraFiltersAsiSrc = if ($cameraFiltersPayload) { Join-Path $cameraFiltersPayload 'OptiScaler/plugins/CameraFilters.asi' } else { '' }
if (-not $cameraFiltersAsiSrc -or -not (Test-Path -LiteralPath $cameraFiltersAsiSrc -PathType Leaf)) {
    throw 'cameraFilters payload missing OptiScaler/plugins/CameraFilters.asi.'
}

# 3. Prepare clean staging directory
if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stage, (Join-Path $stage 'OptiScaler'), (Join-Path $stage 'Licenses') | Out-Null

# 4. Copy unmodified official OptiScaler release files
Copy-Item -LiteralPath (Join-Path $optiReleaseDir 'OptiScaler.dll') -Destination (Join-Path $stage 'OptiScaler.dll') -Force
Copy-Item -LiteralPath (Join-Path $optiReleaseDir 'OptiScaler.ini') -Destination (Join-Path $stage 'OptiScaler.ini') -Force
Get-ChildItem -LiteralPath (Join-Path $optiReleaseDir 'OptiScaler') | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $stage 'OptiScaler') -Recurse -Force
}
# CHS host extras: the Chinese menu font (loaded as font/wqy-microhei.ttc next to the DLL)
# and its fakenvapi defaults.
$chsFont = Join-Path $optiReleaseDir 'font'
if (Test-Path -LiteralPath $chsFont -PathType Container) {
    Copy-Item -LiteralPath $chsFont (Join-Path $stage 'font') -Recurse -Force
}
$chsfakenvapi = Join-Path $optiReleaseDir 'fakenvapi.ini'
if (Test-Path -LiteralPath $chsfakenvapi -PathType Leaf) {
    Copy-Item -LiteralPath $chsfakenvapi (Join-Path $stage 'fakenvapi.ini') -Force
}
if (Test-Path -LiteralPath (Join-Path $optiReleaseDir 'Licenses') -PathType Container) {
    Get-ChildItem -LiteralPath (Join-Path $optiReleaseDir 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force
}
Copy-Item -LiteralPath $optiLicense -Destination (Join-Path $stage 'Licenses/OptiScaler_LICENSE.txt') -Force

$pinsManifest = Get-Content -LiteralPath (Join-Path $root 'tools/build/upstream-pins.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$optiCommit = if ([string]$pinsManifest.optiscaler.licenseUrl -match 'OptiScaler/([0-9a-fA-F]{7,40})/LICENSE') { $Matches[1] } else { '' }
$optiSourceText = @(
    'Component: OptiScaler'
    'License: GNU General Public License v3.0 (see Licenses/OptiScaler_LICENSE.txt)'
    'Upstream Repository: https://github.com/optiscaler/OptiScaler'
    "Bundled Pinned Version: $($pinsManifest.optiscaler.version)"
    $(if ($optiCommit) { "Pinned Commit: $optiCommit" } else { 'Pinned Commit: (see tools/build/upstream-pins.json)' })
    "Archive URL: $($pinsManifest.optiscaler.archiveUrl)"
    "Archive SHA-256: $($pinsManifest.optiscaler.archiveSha256)"
    ''
    'Notice: Unmodified official OptiScaler binaries are distributed as an'
    'independent aggregate strictly under GPL-3.0 with no additional restrictions'
    'imposed by this project. Default OptiScaler.ini keys (LoadAsiPlugins=true,'
    'LogToFile=true, LogLevel=2, FGShortcutKey=-1) are set during packaging.'
) -join "`r`n"
[IO.File]::WriteAllText((Join-Path $stage 'Licenses/OptiScaler_SOURCE.txt'), ($optiSourceText + "`r`n"), [Text.UTF8Encoding]::new($false))

# Update OptiScaler.ini in-place. AzurPromilia keeps [FrameGen] at auto so its branch defaults (Dx11Upscaler=FSR31, FGEnabled=false) take effect.
$iniPath = Join-Path $stage 'OptiScaler.ini'
$wanted = [ordered]@{
    'Plugins|LoadAsiPlugins' = 'true'
    'Log|LogToFile'          = 'true'
    'Log|LogLevel'           = '2'
    'Menu|FGShortcutKey'     = '-1'
    'Menu|TTFFontPath'       = 'font\wqy-microhei.ttc'
    'Menu|AccentColorR'      = '0.50'
    'Menu|AccentColorG'      = '0.07'
    'Menu|AccentColorB'      = '0.17'
    'Sharpness|OverrideSharpness' = 'true'
    'Sharpness|Sharpness'    = '0.6'
    'Menu|ShowFps'           = 'false'
}
if ($Name -match 'AzurPromilia') {
    $wanted['XeFG|InterpolationCount'] = '3'
    $wanted['XeFG|XeFGNativeBuffers']  = '8'
} else {
    $wanted['FrameGen|Enabled']          = 'true'
    $wanted['FrameGen|FGInput']          = 'dlssg'
    $wanted['FrameGen|FGOutput']         = 'xefg'
    $wanted['XeFG|InterpolationCount']   = 'auto'
}
$raw = [IO.File]::ReadAllText($iniPath)
$newline = if ($raw.Contains("`r`n")) { "`r`n" } else { "`n" }
$lines = $raw -split [regex]::Escape($newline)
$section = $null; $seen = @{}
$outLines = [Collections.Generic.List[string]]::new()
for ($i = 0; $i -lt $lines.Length; $i++) {
    $line = $lines[$i]
    if ($line -match '^\s*\[([^\]]+)\]') {
        if ($section -eq 'XeFG' -and $wanted.Contains('XeFG|XeFGNativeBuffers') -and -not $seen.ContainsKey('XeFG|XeFGNativeBuffers')) {
            $outLines.Add("XeFGNativeBuffers=$($wanted['XeFG|XeFGNativeBuffers'])")
            $seen['XeFG|XeFGNativeBuffers'] = 1
        }
        $section = $Matches[1]
        $outLines.Add($line)
        continue
    }
    if ($section -and $line -match '^\s*([A-Za-z0-9_]+)\s*=') {
        $key = "$section|$($Matches[1])"
        if ($wanted.Contains($key) -and -not $seen.ContainsKey($key)) {
            $line = "$($Matches[1])=$($wanted[$key])"
            $seen[$key] = 1
        }
    }
    $outLines.Add($line)
}
if ($section -eq 'XeFG' -and $wanted.Contains('XeFG|XeFGNativeBuffers') -and -not $seen.ContainsKey('XeFG|XeFGNativeBuffers')) {
    $outLines.Add("XeFGNativeBuffers=$($wanted['XeFG|XeFGNativeBuffers'])")
}
[IO.File]::WriteAllText($iniPath, ($outLines -join $newline), [Text.UTF8Encoding]::new($false))

# 5. Stage OptiScaler/plugins/ and OptiPatcher.asi
$optiPluginDst = Join-Path $stage 'OptiScaler/plugins'
New-Item -ItemType Directory -Path $optiPluginDst -Force | Out-Null
$pluginReadme = @(
    'RedOtter (previously OptiScalerNR) - ASI Plugins Directory'
    '====================================='
    'Place custom .asi plugins (for example MFGUnlocker.asi or XeFGUnlock.asi) in this folder.'
) -join "`r`n"
[IO.File]::WriteAllText((Join-Path $optiPluginDst 'OptScaler-NR-plugins-README.txt'), ($pluginReadme + "`r`n"), [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath $optiPatcherAsiSrc -Destination (Join-Path $optiPluginDst 'OptiPatcher.asi') -Force
$optiPatcherSha = Get-Sha256 (Join-Path $optiPluginDst 'OptiPatcher.asi')
$optiPatcherSourceText = @(
    'Component: OptiPatcher (OptiPatcher.asi)'
    'License: GNU General Public License v3.0 (full text in Licenses/OptiScaler_LICENSE.txt)'
    'Upstream Repository / Corresponding Source: https://github.com/optiscaler/OptiPatcher'
    "Download URL: $($pinsManifest.optipatcher.url)"
    "Staged File SHA-256: $($optiPatcherSha.ToLowerInvariant())"
    ''
    'Notice: Unmodified OptiPatcher.asi is distributed as an independent aggregate'
    'strictly under GPL-3.0 with no additional restrictions imposed by this project.'
) -join "`r`n"
[IO.File]::WriteAllText((Join-Path $stage 'Licenses/OptiPatcher_SOURCE.txt'), ($optiPatcherSourceText + "`r`n"), [Text.UTF8Encoding]::new($false))

# 6. Stage ASI 1: dlssnr-amd.asi + resources
Initialize-ParallelPackageTool
$mzAssets = Join-Path $stage 'dlssnr-amd'
New-Item -ItemType Directory -Force $mzAssets, (Join-Path $stage 'model-tools'), (Join-Path $stage 'CC_SMALL_FP8_OPTIMIZED'), (Join-Path $stage 'CC_SILVER_AARDWOLD_OPTIMIZED') | Out-Null
[OptiScaler.ParallelPackageTool]::CopyDirectoryTree((Join-Path $asiPayload 'dlssnr-amd'), $mzAssets)
Copy-Item -LiteralPath (Join-Path $asiPayload 'OptiScaler/plugins/dlssnr-amd.asi') -Destination (Join-Path $optiPluginDst 'dlssnr-amd.asi') -Force
Copy-Item -LiteralPath (Join-Path $asiPayload 'nr_present_probe.exe') -Destination $mzAssets -Force
Copy-Item -LiteralPath (Join-Path $asiPayload 'ini/dlssnr-amd-optiscaler.ini') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $asiPayload 'ini/dlssnr-amd-optiscaler-renodx.ini') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $asiPayload 'ini/dlssnr-amd-standalone.ini') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $asiPayload 'ini/dlssnr-amd-addon.ini') -Destination $stage -Force
# Fork default: Chinese NR menu + RenoDX/Layer1/Red-theme preset
$nrLayer1Tail = @'
[Layer1]
Enabled = 1
Processing = RenoDX
Placement = before
NRIntensity = 1.00
NRStyle = 2
NRLocalTone = 0.25
NRLocalStructure = 1.00
NRSkinStructure = -1.00
NRAutoMask = 0
NRSkinIndependent = 1
NRPassesMode = fast
NRFastMethod = 0
NRFastExtrapolationPasses = 3.00
NRFastExtrapolationHaloLimit = 0
NRFastExtrapolationFine = 0.00
NRFastFeedbackPasses = 3.00
NRFastFeedbackHaloLimit = 0
NRFastFeedbackFine = 1.00
NRFastHybridPasses = 3.00
NRFastHybridHaloLimit = 0
NRFastHybridFine = 1.00
NRFastEditStrength = 2.00
NRFastInterleavedPasses = 3
NRFastInterleavedPreset = 1
NRPasses = 1
NRUnlockPasses = 0
NRChainedHistory = 1
NRNoiseEveryFrame = 1
NRPass2Transfer = 1.00
NRPass2Color = 1.00
NRPass2Intensity = 1.00
NRPass2FollowPass1 = 1
NRPass2Style = 0
NRPass2LocalTone = 1.00
NRPass2Structure = 1.00
NRPass2Skin = -1.00
NRPass2AutoMask = 0
NRPass3Transfer = 1.00
NRPass3Color = 1.00
NRPass3Intensity = 1.00
NRPass3FollowPass1 = 1
NRPass3Style = 0
NRPass3LocalTone = 1.00
NRPass3Structure = 1.00
NRPass3Skin = -1.00
NRPass3AutoMask = 0
NRPass4Transfer = 1.00
NRPass4Color = 1.00
NRPass4Intensity = 1.00
NRPass4FollowPass1 = 1
NRPass4Style = 0
NRPass4LocalTone = 1.00
NRPass4Structure = 1.00
NRPass4Skin = -1.00
NRPass4AutoMask = 0
NRColorStrength = 1.00
NRTransferStrength = 1.00
NRChromaClamp = 1.00
NRTransferMode = 0
NRStyleHighlightGuard = 0.00
NRDetailStability = 0
NRResolutionScale = 1.00
NRFollowInputRes = 0
NRLookUpsample = 0
NRLookMode = 1
NRLookStrength = 1.00
NRLookBrighten = 1.00
NRLookDarken = 1.00
NRLookColour = 0.25
NRLookHue = 1.00
NRLookShadows = 1.00
NRLookMidtones = 1.00
NRLookHighlights = 0.75
NRLookMaxBrighten = 0.00
NRLookMaxDarken = 0.00
NRLookMaxColour = 0.00
NRLookTone = 1.00
NRLookDetail = 1.00
NRLookDetailRadius = 1.00
NRLookHalo = 0.00
NRLookHaloBrightSide = 0.00
NRLookStabilize = 0
NRLookStabilizeMs = 60
NRLookStabilizeDetail = 0
NRSdrBlackRestore = 0
NRDisplayPedestal = 0
NRCodecMode = 2
NRNeuralFloorGuard = 1
NRSourceEncoding = 0
NRLinearUnitNits = 0.0
NRProxyAnchor = 4.00
NRPaperWhiteScale = 2.5375
NRDiffuseWhiteNits = 203.0
NRPQCalibration = 1.000
NRFeedMode = 0
NRPresentEncoding = 0
NRPresentWhiteNits = 0.0
NRPresentWhiteSource = 0
NRNormGovernor = 2
NRNormCutAware = 1
NRNormAttackStops = 4.00
NRNormReleaseStops = 0.50
NRNormSlewStops = 0.020
NRPresentGuides = 0
NRDepthMode = 0
NRMVecScaleX = 1.000
NRMVecScaleY = 1.000
NRPresentFrames = 0
NRPresentFgSource = 0
'@
foreach ($nrIniName in @('dlssnr-amd-optiscaler.ini', 'dlssnr-amd-optiscaler-renodx.ini', 'dlssnr-amd-standalone.ini', 'dlssnr-amd-addon.ini')) {
    $nrIniPath = Join-Path $stage $nrIniName
    if (Test-Path -LiteralPath $nrIniPath -PathType Leaf) {
        $nrRaw = [IO.File]::ReadAllText($nrIniPath)
        if ($nrRaw -match '(?m)^\s*;?\s*Language\s*=') {
            $nrRaw = [regex]::Replace($nrRaw, '(?m)^(\s*);?\s*Language\s*=.*$', '$1Language = zh-CN', 1)
        }
        $nrRaw = [regex]::Replace($nrRaw, '(?ms)(\[RenoDX\][^\[]*?\bEnabled\s*=\s*)0', '${1}1')
        if ($nrRaw -match '(?m)^\[NRControl\]') {
            if ($nrRaw -match '(?ms)\[NRControl\][^\[]*?\bTheme\s*=') {
                $nrRaw = [regex]::Replace($nrRaw, '(?ms)(\[NRControl\][^\[]*?\bTheme\s*=\s*)[^\r\n]*', '${1}6', 1)
            } else {
                $nrRaw = [regex]::Replace($nrRaw, '(?m)^(\[NRControl\])', "`$1`r`nTheme = 6", 1)
            }
        } else {
            $nrRaw = $nrRaw.TrimEnd() + "`r`n`r`n[NRControl]`r`nTheme = 6`r`n"
        }
        if ($nrRaw -notmatch '(?m)^\[Layer1\]') {
            $nrRaw = $nrRaw.TrimEnd() + "`r`n`r`n" + $nrLayer1Tail.TrimStart() + "`r`n"
        }
        [IO.File]::WriteAllText($nrIniPath, $nrRaw, [Text.UTF8Encoding]::new($false))
    }
}
foreach ($routeDirName in @('standalone', 'reshade', 'dxvk', 'vulkan')) {
    $routeSrc = Join-Path $asiPayload $routeDirName
    if (Test-Path -LiteralPath $routeSrc -PathType Container) {
        $routeDst = Join-Path $stage $routeDirName
        New-Item -ItemType Directory -Force $routeDst | Out-Null
        Get-ChildItem -LiteralPath $routeSrc | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $routeDst -Recurse -Force
        }
    }
}
foreach ($deltaDirName in @('CC_SMALL_FP8_OPTIMIZED', 'CC_SILVER_AARDWOLD_OPTIMIZED')) {
    $deltaSrc = Join-Path $asiPayload $deltaDirName
    if (Test-Path -LiteralPath $deltaSrc -PathType Container) {
        Get-ChildItem -LiteralPath $deltaSrc -File | Copy-Item -Destination (Join-Path $stage $deltaDirName) -Force
    }
}
Get-ChildItem -LiteralPath (Join-Path $asiPayload 'model-tools') -File | Copy-Item -Destination (Join-Path $stage 'model-tools') -Force
Get-ChildItem -LiteralPath (Join-Path $asiPayload 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force
$ownedSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$ownedPinSrc = Join-Path $root 'tools/install/mochizuki-owned.txt'
if (Test-Path -LiteralPath $ownedPinSrc -PathType Leaf) {
    foreach ($line in [IO.File]::ReadAllLines($ownedPinSrc)) {
        $rel = $line.Trim().Replace('\', '/')
        if ($rel.Length -eq 0 -or $rel.StartsWith('#')) { continue }
        [void]$ownedSet.Add($rel)
    }
}
$dlssnrResSrc = Join-Path $asiPayload 'dlssnr-amd'
$dlssnrPrefixLen = [IO.Path]::GetFullPath($dlssnrResSrc).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar).Length + 1
Get-ChildItem -LiteralPath $dlssnrResSrc -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($dlssnrPrefixLen).Replace('\', '/')
    [void]$ownedSet.Add($rel)
}
$ownedSorted = [string[]]@($ownedSet)
[Array]::Sort($ownedSorted, [StringComparer]::Ordinal)
[IO.File]::WriteAllText((Join-Path $stage 'mochizuki-owned.txt'), (($ownedSorted -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
$bundledVersionsJson = (@{
    dlssnr = [string]$pinsManifest.dlssnr.version
    openrr = [string]$pinsManifest.openrr.version
    opensr = [string]$pinsManifest.opensr.version
    cameraFilters = [string]$pinsManifest.cameraFilters.version
    rtxRemixMc = [string]$pinsManifest.rtxRemixMc.version
} | ConvertTo-Json -Compress) + "`n"
[IO.File]::WriteAllText((Join-Path $stage 'bundled-versions.json'), $bundledVersionsJson, [Text.UTF8Encoding]::new($false))

@'
@echo off
setlocal
set "SOURCE=%~1"
if not defined SOURCE set "SOURCE=%~dp0nvngx_dlssnr.dll"
if not exist "%SOURCE%" (
  echo Put nvngx_dlssnr.dll 310.9.16 or 310.8.0 beside this file, or pass its path.
  pause
  exit /b 1
)
"%~dp0model-tools\dlssnr_extract_model.exe" "%SOURCE%" "%~dp0dlssnr-amd"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" echo Model extraction failed ^(exit code %RC%^).
echo Base models only: Setup generates CC_SMALL_FP8_OPTIMIZED from CC_SMALL_FP8 and CC_SILVER_AARDWOLD_OPTIMIZED from CC_SILVER_AARDWOLD.
pause
exit /b %RC%
'@ | Set-Content -LiteralPath (Join-Path $stage 'Mochizuki-Model.bat') -Encoding ASCII

# 7. Stage ASI 2: OtterRR.asi + OtterRR/{shaders,shaders-gfx11,aco,lang,patches,tools} (or legacy openrr-amd)
Copy-Item -LiteralPath $openRrAsiSrc -Destination (Join-Path $optiPluginDst $openRrAsiName) -Force
$openRrIniSrc = $null
foreach ($cand in @($openRrIniName, "OptiScaler/$openRrIniName")) {
    $p = Join-Path $openRrPayload $cand
    if (Test-Path -LiteralPath $p -PathType Leaf) { $openRrIniSrc = $p; break }
}
if ($openRrIniSrc) {
    $rrIni = Join-Path $stage $openRrIniName
    Copy-Item -LiteralPath $openRrIniSrc -Destination $rrIni -Force
    # Fork default: Chinese RR menu (the package ships the CJK lang pack)
    $rrRaw = [IO.File]::ReadAllText($rrIni)
    if ($rrRaw -match '(?m)^\s*;?\s*Language\s*=') {
        $rrRaw = [regex]::Replace($rrRaw, '(?m)^(\s*);?\s*Language\s*=.*$', '$1Language = zh-CN', 1)
    } else {
        $rrRaw = [regex]::Replace($rrRaw, '\[(OtterRR|OpenRR)\]', "[$1]`r`nLanguage = zh-CN", 1)
    }
    if ($rrRaw -match '(?m)^\s*;?\s*Theme\s*=') {
        $rrRaw = [regex]::Replace($rrRaw, '(?m)^(\s*);?\s*Theme\s*=.*$', '$1Theme = 4', 1)
    } else {
        $rrRaw = [regex]::Replace($rrRaw, '\[(OtterRR|OpenRR)\]', "[$1]`r`nTheme = 4", 1)
    }
    [IO.File]::WriteAllText($rrIni, $rrRaw, [Text.UTF8Encoding]::new($false))
}
$openRrAssetsDst = Join-Path $stage $openRrDirName
$openRrAssetsSrc = Join-Path $openRrPayload $openRrDirName
[OptiScaler.ParallelPackageTool]::CopyDirectoryTree($openRrAssetsSrc, $openRrAssetsDst)
# Deduplicate CJK font (~13 MB saved): keep dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf as the
# single canonical copy in the package; install.ps1 and install.sh copy it into OtterRR/lang/fonts/
# (or legacy openrr-amd/lang/fonts/) at install time (even for OtterRR-only installs).
$sharedCjkFont = Join-Path $stage 'dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf'
$dupOpenRrFont = Join-Path $openRrAssetsDst 'lang/fonts/NotoSansCJKsc-Regular.ttf'
if ((Test-Path -LiteralPath $sharedCjkFont -PathType Leaf) -and (Test-Path -LiteralPath $dupOpenRrFont -PathType Leaf)) {
    Remove-Item -LiteralPath $dupOpenRrFont -Force
}
Get-ChildItem -LiteralPath (Join-Path $openRrPayload 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force

# 7b. Stage RTX Remix for Minecraft AMD patch (remixbridge.dll + licenses; no OptiScaler.ini)
$rtxMcStageDir = Join-Path $stage 'rtx-remix-mc'
New-Item -ItemType Directory -Force $rtxMcStageDir | Out-Null
Copy-Item -LiteralPath (Join-Path $rtxRemixMcPayload 'rtx-remix-mc/remixbridge.dll') -Destination (Join-Path $rtxMcStageDir 'remixbridge.dll') -Force
Get-ChildItem -LiteralPath (Join-Path $rtxRemixMcPayload 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force

# 7c. Stage ASI 3: opensr-amd.asi + opensr-amd/{shaders,shaders-gfx11,lang} + licenses
Copy-Item -LiteralPath $openSrAsiSrc -Destination (Join-Path $optiPluginDst 'opensr-amd.asi') -Force
$openSrAssetsDst = Join-Path $stage 'opensr-amd'
$openSrAssetsSrc = Join-Path $openSrPayload 'opensr-amd'
[OptiScaler.ParallelPackageTool]::CopyDirectoryTree($openSrAssetsSrc, $openSrAssetsDst)
$dupOpenSrFont = Join-Path $openSrAssetsDst 'lang/fonts/NotoSansCJKsc-Regular.ttf'
if ((Test-Path -LiteralPath $sharedCjkFont -PathType Leaf) -and (Test-Path -LiteralPath $dupOpenSrFont -PathType Leaf)) {
    Remove-Item -LiteralPath $dupOpenSrFont -Force
}
Get-ChildItem -LiteralPath (Join-Path $openSrPayload 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force

# 7d. Stage ASI 4: CameraFilters.asi + licenses
$cameraFiltersAsiDst = Join-Path $optiPluginDst 'CameraFilters.asi'
Copy-Item -LiteralPath $cameraFiltersAsiSrc -Destination $cameraFiltersAsiDst -Force
# Allow relative [Menu] TTFFontPath (e.g. font\wqy-microhei.ttc) when game CWD differs from OptiScaler.ini dir
$cfBytes = [IO.File]::ReadAllBytes($cameraFiltersAsiDst)
$cfSigOff200 = 0x1a272
$cfSigOff312 = 0x23e0e
if ($cfBytes.Length -gt ($cfSigOff312 + 17) -and
    $cfBytes[$cfSigOff312] -eq 0xff -and $cfBytes[$cfSigOff312 + 1] -eq 0x15 -and
    $cfBytes[$cfSigOff312 + 6] -eq 0x83 -and $cfBytes[$cfSigOff312 + 7] -eq 0xf8 -and $cfBytes[$cfSigOff312 + 8] -eq 0xff -and
    $cfBytes[$cfSigOff312 + 9] -eq 0x48 -and $cfBytes[$cfSigOff312 + 10] -eq 0x8b -and $cfBytes[$cfSigOff312 + 11] -eq 0x4c -and $cfBytes[$cfSigOff312 + 12] -eq 0x24 -and $cfBytes[$cfSigOff312 + 13] -eq 0x70 -and
    $cfBytes[$cfSigOff312 + 14] -eq 0x0f -and $cfBytes[$cfSigOff312 + 15] -eq 0x95 -and $cfBytes[$cfSigOff312 + 16] -eq 0xc3) {
    $cfBytes[$cfSigOff312 + 14] = 0xb3
    $cfBytes[$cfSigOff312 + 15] = 0x01
    $cfBytes[$cfSigOff312 + 16] = 0x90
    [IO.File]::WriteAllBytes($cameraFiltersAsiDst, $cfBytes)
    Write-Host 'Patched CameraFilters.asi (3.1.2) OptiFontReady() to accept relative TTFFontPath.' -ForegroundColor Green
} elseif ($cfBytes.Length -gt ($cfSigOff200 + 13) -and
    $cfBytes[$cfSigOff200] -eq 0xff -and $cfBytes[$cfSigOff200 + 1] -eq 0x15 -and
    $cfBytes[$cfSigOff200 + 6] -eq 0x83 -and $cfBytes[$cfSigOff200 + 7] -eq 0xc0 -and $cfBytes[$cfSigOff200 + 8] -eq 0x01 -and
    $cfBytes[$cfSigOff200 + 9] -eq 0x40 -and $cfBytes[$cfSigOff200 + 10] -eq 0x0f -and $cfBytes[$cfSigOff200 + 11] -eq 0x95 -and $cfBytes[$cfSigOff200 + 12] -eq 0xc6) {
    $cfBytes[$cfSigOff200 + 9]  = 0x40
    $cfBytes[$cfSigOff200 + 10] = 0xb6
    $cfBytes[$cfSigOff200 + 11] = 0x01
    $cfBytes[$cfSigOff200 + 12] = 0x90
    [IO.File]::WriteAllBytes($cameraFiltersAsiDst, $cfBytes)
    Write-Host 'Patched CameraFilters.asi (2.0.0) OptiFontReady() to accept relative TTFFontPath.' -ForegroundColor Green
}
Get-ChildItem -LiteralPath (Join-Path $cameraFiltersPayload 'Licenses') -File | Copy-Item -Destination (Join-Path $stage 'Licenses') -Force

# 8. Build & stage Launcher + Installer scripts
& (Join-Path $root 'tools/build/build-launcher.ps1') -OutDir (Join-Path $root 'exports/launcher') -Version $Version
$launcherExe = Join-Path $root 'exports/launcher/RedOtter.exe'
if (-not (Test-Path -LiteralPath $launcherExe -PathType Leaf)) { throw 'Launcher EXE was not produced' }
$expectedVersion = ($Version.Trim() -replace '^[vV]+', '')
$exeProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($launcherExe).ProductVersion
$actualExeVersion = if ($null -ne $exeProductVersion) { ($exeProductVersion.Trim() -replace '^[vV]+', '') } else { '' }
if ([string]::IsNullOrWhiteSpace($actualExeVersion) -or $actualExeVersion -ne $expectedVersion) {
    throw "Compiled RedOtter.exe ProductVersion '$exeProductVersion' does not match package version '$expectedVersion'."
}
Copy-Item -LiteralPath $launcherExe -Destination (Join-Path $stage 'RedOtter.exe') -Force
foreach ($pair in @(
    @('tools/install/install.ps1', 'Setup.ps1'),
    @('tools/install/uninstall.ps1', 'Uninstall_OptiScaler_NR.ps1'),
    @('tools/install/launcher-worker.ps1', 'launcher-worker.ps1'),
    @('tools/install/install-capabilities.ps1', 'install-capabilities.ps1'),
    @('tools/install/library-scan.ps1', 'library-scan.ps1'),
    @('tools/install/proxy-probe.ps1', 'proxy-probe.ps1'),
    @('tools/install/xess-compat.ps1', 'xess-compat.ps1')
)) {
    $srcPs1 = Join-Path $root $pair[0]
    $dstPs1 = Join-Path $stage $pair[1]
    $psContent = [IO.File]::ReadAllText($srcPs1, [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText($dstPs1, $psContent, [Text.UTF8Encoding]::new($true))
}
$installShSrc = Join-Path $root 'tools/install/install.sh'
$installShContent = [IO.File]::ReadAllText($installShSrc, [Text.Encoding]::UTF8).Replace("`r`n", "`n")
[IO.File]::WriteAllText((Join-Path $stage 'install.sh'), $installShContent, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $root 'assets/compatibility/proxy-profiles.json') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $root 'assets/compatibility/launcher-overrides.json') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $root 'assets/compatibility/README.md') -Destination (Join-Path $stage 'Licenses/OptiScaler-wiki-profiles.md') -Force
# Proxy-switch & XeSS repair panel: standalone exe placed beside the game dir (no .bat needed).
& (Join-Path $root 'tools/build/build-panel.ps1') -OutDir (Join-Path $root 'exports/panel')
$panelExe = Join-Path $root 'exports/panel/Optiscaler代理切换.exe'
if (-not (Test-Path -LiteralPath $panelExe -PathType Leaf)) { throw 'Panel EXE was not produced' }
Copy-Item -LiteralPath $panelExe -Destination (Join-Path $stage 'Optiscaler代理切换.exe') -Force
Copy-Item -LiteralPath (Join-Path $root 'LICENSE'), (Join-Path $root 'NOTICE') -Destination $stage -Force
foreach ($doc in @('README.md', 'README.en.md', 'README.es.md')) {
    $p = Join-Path $root $doc
    if (Test-Path -LiteralPath $p -PathType Leaf) { Copy-Item -LiteralPath $p -Destination $stage -Force }
}
if (Test-Path -LiteralPath (Join-Path $root 'docs/legacy-readme') -PathType Container) {
    $legacyReadmeDst = Join-Path $stage 'docs/legacy-readme'
    New-Item -ItemType Directory -Force -Path $legacyReadmeDst | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $root 'docs/legacy-readme') -File | Copy-Item -Destination $legacyReadmeDst -Force
}
[IO.File]::WriteAllText((Join-Path $stage 'VERSION'), ($expectedVersion + "`n"), [Text.UTF8Encoding]::new($false))

(@'
@echo off
setlocal
title RedOtter @VERSION@ - Uninstall
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0Uninstall_OptiScaler_NR.ps1" -NoPause
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0Uninstall_OptiScaler_NR.ps1" -GameDir "%~1" -NoPause
)
set "EC=%ERRORLEVEL%"
if not "%EC%"=="0" echo Uninstall failed ^(exit code %EC%^). See the error above.
pause
exit /b %EC%
'@).Replace('@VERSION@', $Version) | Set-Content -LiteralPath (Join-Path $stage 'Uninstall_OptiScaler_NR.bat') -Encoding ASCII

if ($LocalTest) {
    [IO.File]::WriteAllText((Join-Path $stage 'LOCAL-TEST.txt'),
        "Local test package $Version.`n",
        [Text.UTF8Encoding]::new($false))
}

# 9. Forbidden proprietary/model file gate
$forbidden = '(?i)^(nvngx.*\.dll|dlssnr_amd_pass.*\.dll|dlssnr_on_amd_weights\.bin|dlssnr(?:-int4|-small)?\.bin|CC_(?:SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_INT4|SMALL_FP8_OPTIMIZED_INT4_SINK|SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|version\.dll|dlssnr_on_amd_setup\.exe)$'
$badAll = Get-ChildItem -LiteralPath $stage -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -match $forbidden }
if ($badAll) {
    throw "Refusing to package proprietary/user-supplied file: $(($badAll | ForEach-Object { $_.FullName.Substring($stage.Length+1) }) -join ', ')"
}

# 10. Sign unstamped PE files (skips 0-byte placeholder openrr.asi automatically)
. (Join-Path $PSScriptRoot 'package-signing.ps1')
Invoke-PackageSigning -Stage $stage -Thumbprint $SigningThumbprint

# 11. Generate SHA256SUMS.txt & ZIP (parallel hashing + multi-threaded 7z Deflate with Compress-Archive fallback)
Initialize-ParallelPackageTool
$stageFiles = @(Get-ChildItem -LiteralPath $stage -Recurse -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Sort-Object FullName |
    ForEach-Object { $_.FullName })
$hashedPairs = [OptiScaler.ParallelPackageTool]::HashFiles($stage, [string[]]$stageFiles, $Jobs)
$expectedEntries = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::OrdinalIgnoreCase)
$hashes = New-Object 'System.Collections.Generic.List[string]' ($hashedPairs.Length)
foreach ($pair in $hashedPairs) {
    $expectedEntries[$pair.Key] = $pair.Value
    [void]$hashes.Add(('{0} *{1}' -f $pair.Value, $pair.Key))
}
[IO.File]::WriteAllText((Join-Path $stage 'SHA256SUMS.txt'), (($hashes -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
$expectedEntries['SHA256SUMS.txt'] = Get-Sha256 (Join-Path $stage 'SHA256SUMS.txt')

New-Item -ItemType Directory -Force -Path (Join-Path $root $OutDir) | Out-Null
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
$requiredZipEntries = [string[]]@('OptiScaler.dll', 'OptiScaler.ini', 'font/wqy-microhei.ttc', 'Setup.ps1', 'install.sh', 'RedOtter.exe', 'Optiscaler代理切换.exe', 'launcher-worker.ps1', 'proxy-probe.ps1', 'library-scan.ps1', 'install-capabilities.ps1', 'xess-compat.ps1', 'proxy-profiles.json', 'launcher-overrides.json', 'OptiScaler/plugins/dlssnr-amd.asi', "OptiScaler/plugins/$openRrAsiName", 'OptiScaler/plugins/opensr-amd.asi', 'OptiScaler/plugins/CameraFilters.asi', 'rtx-remix-mc/remixbridge.dll', 'Licenses/OptiScaler_LICENSE.txt', 'Licenses/OptiScaler_SOURCE.txt', 'Licenses/OptiPatcher_SOURCE.txt', $openRrLicRel, $openRrThirdRel, 'Licenses/OpenSR_LICENSE.txt', 'Licenses/OpenSR_THIRD_PARTY.md', 'Licenses/CameraFilters_LICENSE.txt', 'Licenses/RTX-Remix-Minecraft-AMD-Patch_LICENSE.txt', 'Licenses/RTX-Remix-Minecraft-AMD-Patch_NOTICE.txt', 'Licenses/NVIDIA-rtx-remix-minecraft-Apache-2.0.txt', "$openRrDirName/aco/gfx1201/openrr-d3d12-v1/manifest.msgpack", "$openRrDirName/aco/gfx1200/openrr-d3d12-v1/manifest.msgpack", "$openRrDirName/lang/zh-CN.txt", 'opensr-amd/lang/zh-CN.txt', 'dlssnr-amd/nr_present_probe.exe', $rdna4OuterRel, 'dlssnr-amd/aco/rdna3/d3d12_outer.nra', 'dlssnr-amd/lang/zh-CN.txt', 'dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf', 'model-tools/dlssnr_extract_model.exe', 'CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta', 'CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta', 'dlssnr-amd-optiscaler.ini', 'dlssnr-amd-optiscaler-renodx.ini', 'dlssnr-amd-standalone.ini', 'dlssnr-amd-addon.ini', 'standalone/dxgi.dll', 'standalone/vk-override/implicit_layer/dlssnr_standalone.json', 'reshade/ReShade64.dll', 'reshade/dlssnr_amd.addon64', 'reshade/ReShade32.dll', 'reshade/dlssnr_amd.addon32', 'reshade/ReShade.ini', 'reshade/ReShadePreset.ini', 'reshade/ReShadePreset-d3d9.ini', 'reshade/vk-override/implicit_layer/ReShade64.json', 'reshade/vk-override/implicit_layer/ReShade32.json', 'reshade/reshade-shaders/Shaders/DLSS5_Feed.fx', 'dxvk/d3d9.dll', 'dxvk/dxgi.dll', 'dxvk/x86/d3d9.dll', 'dxvk/x86/dxgi.dll', 'vulkan/vulkan-1.dll', 'vulkan/x86/vulkan-1.dll', 'mochizuki-owned.txt')
try {
    $sevenZip = Find-SevenZip
    if ($sevenZip) {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $sevenZip
        $psi.WorkingDirectory = $stage
        $psi.Arguments = ('a -tzip -mm=Deflate -mx=6 -mmt={0} -bd -y -- "{1}" *' -f $Jobs, $zip)
        $psi.UseShellExecute = $false
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $proc = [System.Diagnostics.Process]::Start($psi)
        try {
            $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
            $stderrTask = $proc.StandardError.ReadToEndAsync()
            $proc.WaitForExit()
            $zErr = $stderrTask.Result
            $zOut = $stdoutTask.Result
            if ($proc.ExitCode -ne 0) {
                throw ("7z zip creation failed (exit {0}): {1} {2}" -f $proc.ExitCode, $zErr, $zOut)
            }
        } finally {
            $proc.Dispose()
        }
    } else {
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal -Force
    }
    [OptiScaler.ParallelPackageTool]::VerifyZipEntries($zip, $expectedEntries, $forbidden, $requiredZipEntries, $Jobs)
} catch {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    throw "Package archive validation failed; zip removed: $($_.Exception.Message)"
}

Write-Host "Product: $Version" -ForegroundColor Green
Write-Host "Staged:  $stage" -ForegroundColor Green
Write-Host "Zip:     $zip" -ForegroundColor Green

# 12. Build compact launcher-only self-update zip from the ALREADY signed & BOM-normalized $stage.
# Keep the archive filename and EXE entry name (OptiScalerNRLauncher.exe) compatible with older
# v2.x launchers' strict allowlist; the payload binary is RedOtter.exe, which auto-migrates
# legacy OptiScalerNRLauncher.exe installs to RedOtter.exe on first start.
$launcherUpdateZip = Join-Path $root "$OutDir/OptiScalerNR-Launcher-Update-Windows.zip"
if (Test-Path -LiteralPath $launcherUpdateZip) { Remove-Item -LiteralPath $launcherUpdateZip -Force }
$launcherUpdateMap = [ordered]@{
    'OptiScalerNRLauncher.exe'  = 'RedOtter.exe'
    'Setup.ps1'                 = 'Setup.ps1'
    'Uninstall_OptiScaler_NR.ps1' = 'Uninstall_OptiScaler_NR.ps1'
    'launcher-worker.ps1'       = 'launcher-worker.ps1'
    'install-capabilities.ps1'  = 'install-capabilities.ps1'
    'library-scan.ps1'          = 'library-scan.ps1'
    'proxy-probe.ps1'           = 'proxy-probe.ps1'
    'xess-compat.ps1'           = 'xess-compat.ps1'
    'proxy-profiles.json'       = 'proxy-profiles.json'
    'launcher-overrides.json'   = 'launcher-overrides.json'
    'VERSION'                   = 'VERSION'
}
$launcherUpdateEntries = [string[]]@($launcherUpdateMap.Keys)
$launcherExpected = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($entryName in $launcherUpdateEntries) {
    $stageRel = $launcherUpdateMap[$entryName]
    $srcPath = Join-Path $stage $stageRel
    if (-not (Test-Path -LiteralPath $srcPath -PathType Leaf)) {
        throw "Launcher update entry missing from stage: $stageRel"
    }
    $launcherExpected[$entryName] = $expectedEntries[$stageRel]
}
try {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $lArchive = [IO.Compression.ZipFile]::Open($launcherUpdateZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entryName in $launcherUpdateEntries) {
            $stageRel = $launcherUpdateMap[$entryName]
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($lArchive, (Join-Path $stage $stageRel), $entryName, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally {
        $lArchive.Dispose()
    }
    [OptiScaler.ParallelPackageTool]::VerifyZipEntries($launcherUpdateZip, $launcherExpected, $forbidden, $launcherUpdateEntries, $Jobs)
    Write-Host "LauncherUpdateZip: $launcherUpdateZip" -ForegroundColor Green
} catch {
    if (Test-Path -LiteralPath $launcherUpdateZip) { Remove-Item -LiteralPath $launcherUpdateZip -Force }
    throw "Launcher update archive validation failed; zip removed: $($_.Exception.Message)"
}
