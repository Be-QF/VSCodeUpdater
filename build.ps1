#Requires -Version 5.1
<#
    编译 VS Code 便携版更新器。
    依赖：.NET SDK（提供 Roslyn 的 csc.dll）或任意 Roslyn csc.exe；
          运行时不依赖 .NET SDK / 第三方库，只用 Windows 自带的 .NET Framework 4.8。
    用法：powershell -ExecutionPolicy Bypass -File build.ps1
#>
[CmdletBinding()]
param(
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$binDir = Join-Path $root 'bin'
$iconPath = Join-Path $root 'app.ico'
$exePath = Join-Path $binDir 'VSCodeUpdater.exe'

if ($Clean -and (Test-Path $binDir)) {
    Remove-Item $binDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $binDir | Out-Null

# ---- 1. 定位 Roslyn 编译器 (csc.dll) ----
$cscDll = $null
$sdkRoot = Join-Path $env:ProgramFiles 'dotnet\sdk'
if (Test-Path $sdkRoot) {
    $cscDll = Get-ChildItem $sdkRoot -Directory |
        Sort-Object { try { [version]($_.Name) } catch { [version]'0.0.0' } } -Descending |
        ForEach-Object { Join-Path $_.FullName 'Roslyn\bincore\csc.dll' } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
}
if (-not $cscDll) {
    throw '未找到 Roslyn 编译器（csc.dll）。请安装 .NET SDK 后重试。'
}

# ---- 2. .NET Framework 4.8 引用 ----
$frameworkDir = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $frameworkDir)) {
    throw "未找到 .NET Framework 目录：$frameworkDir"
}
$references = @(
    'mscorlib.dll'
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.IO.Compression.dll'
    'System.IO.Compression.FileSystem.dll'
    'System.Net.Http.dll'
    'System.Web.Extensions.dll'
    'System.Xml.dll'
    'System.Xml.Linq.dll'
) | ForEach-Object { Join-Path $frameworkDir $_ }

$sources = Get-ChildItem $srcDir -Filter *.cs | Sort-Object Name | ForEach-Object FullName
if (-not $sources) { throw "没有找到源文件：$srcDir" }

$arguments = @(
    $cscDll
    '/nologo'
    '/noconfig'
    '/nostdlib+'
    '/target:winexe'
    '/platform:anycpu'
    '/optimize+'
    '/codepage:65001'
    '/langversion:latest'
    '/warn:4'
    "/out:$exePath"
)
if (Test-Path $iconPath) {
    $arguments += "/win32icon:$iconPath"
    $arguments += "/resource:$iconPath,VSCodeUpdater.app.ico"
}
$arguments += $references | ForEach-Object { "/r:$_" }
$arguments += $sources

Write-Host "编译 $($sources.Count) 个源文件…" -ForegroundColor Cyan
& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "编译失败（csc 退出码 $LASTEXITCODE）" }

if (-not (Test-Path $exePath)) { throw "编译未生成 $exePath" }
$size = [math]::Round((Get-Item $exePath).Length / 1KB, 1)
Write-Host "完成：$exePath ($size KB)" -ForegroundColor Green
