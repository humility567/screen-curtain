<#
    电脑幕布 · 一键构建脚本
    ------------------------------------------------------------------
    用法（在项目目录下）：
        .\build.ps1                  编译出 电脑幕布.exe
        .\build.ps1 -Selftest        编译 + 跑自检（22+ 项，全过才算成功）
        .\build.ps1 -Selftest -Snapshot
                                     编译 + 自检 + 把设置面板渲成 PNG
        .\build.ps1 -Clean           先删掉中间产物再编译
        .\build.ps1 -Out D:\a\b.exe  指定输出路径

    说明：
      * 只依赖系统自带的 .NET Framework 4.0 编译器（csc.exe），不需要装 VS。
      * 源码是 C# 5 语法，别用字符串插值 / ?. / out var 之类新语法。
      * 目标 exe 正在运行（被占用）时，本脚本不会杀掉进程，而是把新 exe
        写到同目录的 电脑幕布-new.exe，并提示你关掉程序后改名替换。
#>
[CmdletBinding()]
param(
    [switch]$Selftest,
    [switch]$Snapshot,
    [switch]$Clean,
    [string]$Out = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location -LiteralPath $root

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw "找不到 .NET Framework 4.0 的 csc.exe，请确认系统已安装 .NET Framework 4.x。"
}

if ($Out -eq "") { $Out = Join-Path $root "电脑幕布.exe" }

# ---------- 1. 源码体检：编码 / 换行 / 文件齐不齐 ----------
$sources = Get-ChildItem -LiteralPath $root -Filter "ScreenCurtain.*.cs" | Sort-Object Name
if ($sources.Count -eq 0) { throw "项目目录里没找到 ScreenCurtain.*.cs，路径不对？" }

$badEnc = @()
$badEol = @()
foreach ($f in $sources) {
    $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $badEnc += $f.Name
    }
    $text = [System.IO.File]::ReadAllText($f.FullName)
    if ($text.Contains("`r`n")) { } else { $badEol += $f.Name }
}
if ($badEnc.Count -gt 0) {
    Write-Warning ("这些文件带了 UTF-8 BOM，csc 可能把首行中文读错：" + ($badEnc -join ", "))
}
if ($badEol.Count -gt 0) {
    Write-Warning ("这些文件是纯 LF 换行（建议统一 CRLF，免得混编辑器和 git 反复变）：" + ($badEol -join ", "))
}

foreach ($need in @("curtain.ico", "app.manifest", "电脑幕布.exe.config")) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $need))) {
        Write-Warning "缺少 $need，编译出来的程序可能少图标 / 少高 DPI 声明 / 少运行时配置。"
    }
}

# ---------- 2. 编译 ----------
if ($Clean) {
    foreach ($p in @("自检报告.txt", "panel-preview.png")) {
        $full = Join-Path $root $p
        if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force }
    }
}

$outDir = Split-Path -Parent $Out
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$compileTarget = $Out
$locked = $false
if (Test-Path -LiteralPath $Out) {
    try {
        $fs = [System.IO.File]::Open($Out, "Open", "ReadWrite", "None")
        $fs.Close()
    } catch {
        $locked = $true
        $compileTarget = [System.IO.Path]::ChangeExtension($Out, $null).TrimEnd(".") + "-new.exe"
    }
}

$cscArgs = @(
    "/nologo", "/codepage:65001", "/target:winexe", "/optimize+",
    "/win32icon:curtain.ico",
    "/win32manifest:app.manifest",
    "/out:$compileTarget",
    "/reference:System.dll", "/reference:System.Drawing.dll", "/reference:System.Windows.Forms.dll"
)
foreach ($f in $sources) { $cscArgs += $f.FullName }

Write-Host ("编译 " + $sources.Count + " 个源文件 → " + $compileTarget) -ForegroundColor Cyan
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败（csc 退出码 $LASTEXITCODE）" }

$exe = Get-Item -LiteralPath $compileTarget
Write-Host ("编译成功：" + $exe.Name + "  " + $exe.Length + " 字节  " + $exe.LastWriteTime) -ForegroundColor Green

# 配置文件必须跟 exe 同名同目录
$cfgSrc = Join-Path $root "电脑幕布.exe.config"
if (Test-Path -LiteralPath $cfgSrc) {
    $cfgDst = $compileTarget + ".config"
    if ($cfgSrc -ne $cfgDst) { Copy-Item -LiteralPath $cfgSrc -Destination $cfgDst -Force }
}
if ($locked) {
    Write-Warning ("$Out 正在运行，新版本写到了 " + $compileTarget)
    Write-Warning "关掉程序后把这个文件改名覆盖掉旧 exe 即可（配置 .config 已一并生成）。"
}

if (-not ($Selftest -or $Snapshot)) { return }

# ---------- 3. 自检 ----------
if ($Selftest) {
    Write-Host "跑自检…" -ForegroundColor Cyan
    $p = Start-Process -FilePath $compileTarget -ArgumentList "--selftest" -PassThru -Wait
    $report = Join-Path (Split-Path -Parent $compileTarget) "自检报告.txt"
    if (Test-Path -LiteralPath $report) {
        Get-Content -LiteralPath $report -Encoding UTF8 | ForEach-Object { Write-Host "  $_" }
    }
    if ($p.ExitCode -ne 0) { throw "自检没全过（退出码 $($p.ExitCode)），别发版。" }
    Write-Host "自检全部通过。" -ForegroundColor Green
}

# ---------- 4. 面板渲图（像素回归用） ----------
if ($Snapshot) {
    $png = Join-Path (Split-Path -Parent $compileTarget) "panel-preview.png"
    $p = Start-Process -FilePath $compileTarget -ArgumentList @("--snapshot", $png) -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "渲图失败（退出码 $($p.ExitCode)）" }
    Write-Host ("面板渲图：" + $png) -ForegroundColor Green
}
