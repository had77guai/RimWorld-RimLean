param(
    [string]$RimWorldDir = $env:RIMWORLD_DIR,
    [string]$HarmonyDll = $env:HARMONY_DLL,
    [string]$Out = (Join-Path $PSScriptRoot 'RimLean17.dll'),
    [string]$Csc = $env:CSC_PATH
)
$ErrorActionPreference = 'Stop'
if (-not $RimWorldDir) { throw '请用 -RimWorldDir 或环境变量 RIMWORLD_DIR 指定 RimWorld 安装目录（含 Assembly-CSharp.dll 与 UnityStubs.dll）' }
if (-not $HarmonyDll) { throw '请用 -HarmonyDll 或环境变量 HARMONY_DLL 指定 1.7 版 0Harmony.dll 的完整路径' }
if (-not (Test-Path -LiteralPath $RimWorldDir)) { throw "RimWorldDir 不存在: $RimWorldDir" }
if (-not (Test-Path -LiteralPath $HarmonyDll)) { throw "HarmonyDll 不存在: $HarmonyDll" }
if (-not $Csc) {
    $cands = @(
        'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe',
        'C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe',
        'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
    )
    foreach ($c in $cands) { if (Test-Path -LiteralPath $c) { $Csc = $c; break } }
    if (-not $Csc) { $cmd = Get-Command csc.exe -ErrorAction SilentlyContinue; if ($cmd) { $Csc = $cmd.Source } }
}
if (-not $Csc -or -not (Test-Path -LiteralPath $Csc)) { throw '找不到 Roslyn csc.exe：请用 -Csc 或环境变量 CSC_PATH 指定' }
$tpl = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'build-17.rsp.template') -Raw -Encoding UTF8
$appConfig = Join-Path $PSScriptRoot 'build-17.appconfig'
$rsp = $tpl.Replace('@RIMWORLD_DIR@', $RimWorldDir.TrimEnd('\')).Replace('@HARMONY_DLL@', $HarmonyDll).Replace('@APPCONFIG@', $appConfig).Replace('@OUT@', $Out)
$rspPath = Join-Path ([System.IO.Path]::GetTempPath()) ('rimlean17-build-' + [guid]::NewGuid().ToString('N') + '.rsp')
try {
    Set-Content -LiteralPath $rspPath -Value $rsp -Encoding UTF8
    $outDir = Split-Path -Parent $Out
    if ($outDir -and -not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
    Push-Location -LiteralPath $PSScriptRoot
    try { $log = & $Csc ('@' + $rspPath) 2>&1 | Out-String } finally { Pop-Location }
    Write-Output $log
    $errs = ([regex]::Matches($log, 'error CS')).Count
    $warns = ([regex]::Matches($log, 'warning CS')).Count
    if ($LASTEXITCODE -ne 0 -or $errs -gt 0 -or $warns -gt 0 -or -not (Test-Path -LiteralPath $Out)) {
        throw ("构建失败: exit=$LASTEXITCODE errors=$errs warnings=$warns out_exists=" + (Test-Path -LiteralPath $Out))
    }
    $fi = Get-Item -LiteralPath $Out
    Write-Output ("RIMLEAN17_BUILD_OK errors=0 warnings=0 bytes=" + $fi.Length + " out=" + $fi.FullName)
} finally {
    if (Test-Path -LiteralPath $rspPath) { Remove-Item -LiteralPath $rspPath -Force }
}
