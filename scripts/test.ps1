#Requires -Version 7
<#
.SYNOPSIS
  エンジン DLL が無ければビルドし、C# のテストを実行する。テスト失敗または 0 件実行なら非 0 で終了する。
.EXAMPLE
  ./scripts/test.ps1
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$BuildDir = Join-Path $Root 'build'
$Dll = Join-Path $BuildDir 'engine-bin\Release\libcarla_standalone2.dll'

if (-not (Test-Path $Dll)) {
    Write-Host '==> エンジン DLL が無いのでビルドする' -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'build.ps1') -EngineOnly
    if (-not (Test-Path $Dll)) { throw "エンジン DLL が見つからない: $Dll" }
}

. (Join-Path $PSScriptRoot 'dropbox.ps1')
New-UnsyncedDirectory (Join-Path $BuildDir 'dotnet')
$trxDir = Join-Path $BuildDir 'test-results'
if (Test-Path $trxDir) { Remove-Item -Recurse -Force $trxDir }
New-UnsyncedDirectory $trxDir
$trx = Join-Path $trxDir 'results.trx'

Write-Host "==> dotnet test ($Configuration)" -ForegroundColor Cyan
& dotnet test (Join-Path $Root 'CarlaHost.slnx') -c $Configuration `
    --logger "trx;LogFileName=results.trx" --results-directory $trxDir
$testExit = $LASTEXITCODE

# TRX から実行件数を確認する（0 件を成功扱いにしない）
if (-not (Test-Path $trx)) {
    Write-Host "TRX が生成されていない: $trx" -ForegroundColor Red
    exit 1
}
$counters = ([xml](Get-Content -Raw $trx)).TestRun.ResultSummary.Counters
$total = [int]$counters.total
$executed = [int]$counters.executed
$passed = [int]$counters.passed
$failed = [int]$counters.failed
Write-Host "Summary: total=$total executed=$executed passed=$passed failed=$failed"

if ($testExit -ne 0) { Write-Host 'テスト失敗' -ForegroundColor Red; exit 1 }
if ($executed -eq 0 -or $total -eq 0) { Write-Host 'テストが 0 件しか実行されていない' -ForegroundColor Red; exit 1 }
if ($failed -ne 0 -or $passed -ne $executed) { Write-Host 'テスト結果が不正' -ForegroundColor Red; exit 1 }
Write-Host 'All tests passed' -ForegroundColor Green
