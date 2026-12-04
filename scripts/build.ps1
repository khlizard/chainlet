#Requires -Version 7
<#
.SYNOPSIS
  Carla エンジン (libcarla_standalone2.dll) と C# アプリをビルドする。
.EXAMPLE
  ./scripts/build.ps1
  ./scripts/build.ps1 -EngineOnly
  ./scripts/build.ps1 -Configuration Debug -Clean
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$EngineOnly,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$BuildDir = Join-Path $Root 'build'
$EngineBuildDir = Join-Path $BuildDir 'engine'

# --- Visual Studio / CMake / vcpkg の場所 -------------------------------------
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'vswhere.exe が見つからない。Visual Studio をインストールしてください。' }
$vsPath = & $vswhere -latest -prerelease -products * `
    -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) { throw 'C++ ツール付きの Visual Studio が見つからない。' }

$cmake = Join-Path $vsPath 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
$vcpkgRoot = Join-Path $vsPath 'VC\vcpkg'
# Visual Studio に vcpkg が入っていなければ、GitHub Actions のランナーなどにある vcpkg を使う
if (-not (Test-Path (Join-Path $vcpkgRoot 'scripts\buildsystems\vcpkg.cmake')) -and $env:VCPKG_INSTALLATION_ROOT) {
    $vcpkgRoot = $env:VCPKG_INSTALLATION_ROOT
}
$toolchain = Join-Path $vcpkgRoot 'scripts\buildsystems\vcpkg.cmake'
foreach ($p in @($cmake, $toolchain)) {
    if (-not (Test-Path $p)) { throw "見つからない: $p" }
}
$env:VCPKG_ROOT = $vcpkgRoot

$vsMajor = ([version](& $vswhere -latest -prerelease -products * -property installationVersion)).Major
$generator = switch ($vsMajor) {
    18 { 'Visual Studio 18 2026' }
    17 { 'Visual Studio 17 2022' }
    default { throw "未対応の Visual Studio バージョン: $vsMajor" }
}

if ($Clean -and (Test-Path $EngineBuildDir)) {
    Remove-Item -Recurse -Force $EngineBuildDir
}

# build/ の中間生成物は Dropbox で同期しない（作り直しても印が付くよう、中身を入れる前に毎回確かめる）
. (Join-Path $PSScriptRoot 'dropbox.ps1')
New-UnsyncedDirectory $EngineBuildDir
New-UnsyncedDirectory (Join-Path $BuildDir 'engine-bin')
New-UnsyncedDirectory (Join-Path $BuildDir 'dotnet')

# --- エンジン ------------------------------------------------------------------
Write-Host "==> Configure engine ($generator)" -ForegroundColor Cyan
& $cmake -S (Join-Path $Root 'engine\carla\cmake') -B $EngineBuildDir `
    -G $generator -A x64 `
    "-DCMAKE_TOOLCHAIN_FILE=$toolchain" `
    "-DVCPKG_MANIFEST_DIR=$(Join-Path $Root 'engine')" `
    -DVCPKG_TARGET_TRIPLET=x64-windows `
    "-DVCPKG_OVERLAY_TRIPLETS=$(Join-Path $Root 'engine\triplets')" `
    "-DCMAKE_PROJECT_INCLUDE=$(Join-Path $Root 'engine\chainlet-build.cmake')" `
    -DCARLA_USE_OSC=ON
if ($LASTEXITCODE -ne 0) { throw 'CMake configure に失敗' }

Write-Host "==> Build engine ($Configuration)" -ForegroundColor Cyan
& $cmake --build $EngineBuildDir --config $Configuration --target carla-standalone --parallel
if ($LASTEXITCODE -ne 0) { throw 'エンジンのビルドに失敗' }

# 出力 DLL と依存 DLL を 1 か所に集める
$engineOut = Join-Path $BuildDir "engine-bin\$Configuration"
New-Item -ItemType Directory -Force $engineOut | Out-Null
$vcpkgBin = Join-Path $EngineBuildDir "vcpkg_installed\x64-windows\$(if ($Configuration -eq 'Debug') { 'debug\' })bin"
Get-ChildItem -Path (Join-Path $EngineBuildDir $Configuration), $vcpkgBin -Filter *.dll -ErrorAction SilentlyContinue |
    Copy-Item -Destination $engineOut -Force
$dll = Join-Path $engineOut 'libcarla_standalone2.dll'
if (-not (Test-Path $dll)) { throw "ビルド成果物が見つからない: $dll" }
Write-Host "Engine: $dll" -ForegroundColor Green

if ($EngineOnly) { return }

# --- C# ------------------------------------------------------------------------
Write-Host "==> Build C# ($Configuration)" -ForegroundColor Cyan
& dotnet build (Join-Path $Root 'CarlaHost.slnx') -c $Configuration
if ($LASTEXITCODE -ne 0) { throw 'dotnet build に失敗' }
