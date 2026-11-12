# インストーラー（Velopack）を作る。出力は build/releases/。
#   ./scripts/pack.ps1               # エンジンとアプリをビルドしてから梱包
#   ./scripts/pack.ps1 -SkipBuild    # エンジン DLL はビルド済みのものを使う
# 版数は src/CarlaHost.App/CarlaHost.App.csproj の <Version>。
# 必要なもの：vpk（dotnet tool install -g vpk）。アプリが参照する Velopack パッケージと同じ版にする。
param(
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Project = Join-Path $Root 'src\CarlaHost.App\CarlaHost.App.csproj'
$PublishDir = Join-Path $Root 'build\publish'
$ReleaseDir = Join-Path $Root 'build\releases'

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw 'vpk が見つからない。dotnet tool install -g vpk を実行してください。' }

$version = ([xml](Get-Content $Project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'csproj に <Version> がない' }

if (-not $SkipBuild) {
    & (Join-Path $PSScriptRoot 'build.ps1') -EngineOnly
    if ($LASTEXITCODE -ne 0) { throw 'エンジンのビルドに失敗' }
}

Write-Host "==> Publish ($version)" -ForegroundColor Cyan
# 同期ソフトやウイルス対策がフォルダを一瞬つかんでいて消せないことがあるので、少し待ってやり直す
for ($i = 1; (Test-Path $PublishDir); $i++) {
    try { Remove-Item $PublishDir -Recurse -Force; break }
    catch {
        if ($i -ge 10) { throw }
        Start-Sleep -Seconds 1
    }
}
# .NET ランタイムを同梱する（入れる先の PC に .NET が無くても動く）
& dotnet publish $Project -c Release -r win-x64 --self-contained true -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish に失敗' }

Write-Host '==> Pack' -ForegroundColor Cyan
# packId はインストール先のフォルダ名になる（%LOCALAPPDATA%\ChainletApp）。
# アプリのデータ置き場 %LOCALAPPDATA%\Chainlet と重ならない名前にしている。
& vpk pack `
    --packId ChainletApp `
    --packTitle Chainlet `
    --packVersion $version `
    --packDir $PublishDir `
    --mainExe Chainlet.exe `
    --icon (Join-Path $Root 'src\CarlaHost.App\app.ico') `
    --framework 'vcredist143-x64,webview2' `
    --outputDir $ReleaseDir
if ($LASTEXITCODE -ne 0) { throw 'vpk pack に失敗' }

Get-ChildItem $ReleaseDir | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
