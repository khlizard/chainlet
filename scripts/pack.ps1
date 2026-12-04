#Requires -Version 7
# インストーラー（Velopack）を作る。出力は build/releases/。
#   ./scripts/pack.ps1               # エンジンとアプリをビルドしてから梱包
#   ./scripts/pack.ps1 -SkipBuild    # エンジン DLL はビルド済みのものを使う
# 版数は src/CarlaHost.App/CarlaHost.App.csproj の <Version>。
# 必要なもの：vpk（dotnet tool install -g vpk）。アプリが参照する Velopack パッケージと同じ版にする。
param(
    [switch]$SkipBuild,
    # 更新の説明（Markdown）。リリースのワークフローが CHANGELOG.md のその版の節を渡す
    [string]$ReleaseNotes
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Project = Join-Path $Root 'src\CarlaHost.App\CarlaHost.App.csproj'
$PublishDir = Join-Path $Root 'build\publish'
$ReleaseDir = Join-Path $Root 'build\releases'

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw 'vpk が見つからない。dotnet tool install -g vpk を実行してください。' }

$props = ([xml](Get-Content $Project -Encoding utf8)).Project.PropertyGroup
$version = $props.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'csproj に <Version> がない' }
$authors = $props.Authors | Where-Object { $_ } | Select-Object -First 1
if (-not $authors) { throw 'csproj に <Authors> がない' }

# 同じ版のパッケージがあると vpk pack が最後に失敗するので、ビルドの前に止める
$existing = Join-Path $ReleaseDir "ChainletApp-$version-full.nupkg"
if (Test-Path $existing) { throw "版 $version のパッケージはもうある（$existing）。csproj の <Version> を上げてください。" }

. (Join-Path $PSScriptRoot 'dropbox.ps1')

# 配布するファイルに、ビルドした PC のフォルダ（ユーザー名を含む）が埋め込まれていないか調べる
function Assert-NoLocalPath([string]$Dir) {
    $patterns = @($Root, $Root.Replace('\', '/'), "\Users\$env:USERNAME\", "/Users/$env:USERNAME/") | Select-Object -Unique
    $latin1 = [Text.Encoding]::Latin1
    $found = foreach ($file in Get-ChildItem $Dir -Recurse -File) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $texts = @($latin1.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) } # 奇数位置から始まる UTF-16
        foreach ($p in $patterns) {
            if ($texts | Where-Object { $_.IndexOf($p, [StringComparison]::OrdinalIgnoreCase) -ge 0 }) {
                $file.FullName.Substring($Dir.Length + 1)
                break
            }
        }
    }
    if ($found) { throw "ビルドした PC のフォルダのパスが入っている: $($found -join ', ')" }
}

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
New-UnsyncedDirectory $PublishDir # 作り直したので、Dropbox で同期しない印を付け直す
New-UnsyncedDirectory (Join-Path $Root 'build\dotnet')
# .NET ランタイムを同梱する（入れる先の PC に .NET が無くても動く）
& dotnet publish $Project -c Release -r win-x64 --self-contained true -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish に失敗' }

Write-Host '==> Check for local paths' -ForegroundColor Cyan
Assert-NoLocalPath $PublishDir

Write-Host '==> Pack' -ForegroundColor Cyan
# packId はインストール先のフォルダ名になる（%LOCALAPPDATA%\ChainletApp）。
# アプリのデータ置き場 %LOCALAPPDATA%\Chainlet と重ならない名前にしている。
$notesArgs = if ($ReleaseNotes) { @('--releaseNotes', $ReleaseNotes) } else { @() }
& vpk pack @notesArgs `
    --packId ChainletApp `
    --packTitle Chainlet `
    --packAuthors $authors `
    --packVersion $version `
    --runtime win-x64 `
    --packDir $PublishDir `
    --mainExe Chainlet.exe `
    --icon (Join-Path $Root 'src\CarlaHost.App\app.ico') `
    --framework 'vcredist143-x64,webview2' `
    --outputDir $ReleaseDir
if ($LASTEXITCODE -ne 0) { throw 'vpk pack に失敗' }

# GPLv3 の「対応するソース」のうち、このリポジトリに入っていないもの（ビルド時に取得する）をまとめる。
# Releases にインストーラーと一緒に添付する
Write-Host '==> Third-party sources' -ForegroundColor Cyan
$sources = @{
    'pthreads4w' = Join-Path $Root 'build\engine\_deps\pthreads4w-src'
    'liblo'      = Get-ChildItem (Join-Path $Root 'build\engine\vcpkg_installed\vcpkg\blds\liblo\src') -Directory -Filter '*.clean' -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
foreach ($name in $sources.Keys) {
    if (-not $sources[$name] -or -not (Test-Path $sources[$name])) { throw "$name のソースが見つからない（エンジンをビルドしてから実行する）" }
}
# 一時フォルダにコピーせず、元の場所から直接 zip に入れる（コピーを消すときに、ほかのプロセスがつかんでいて失敗することがあった）
$zip = Join-Path $ReleaseDir "ChainletApp-$version-third-party-sources.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in $sources.Keys) {
        $src = $sources[$name]
        Get-ChildItem $src -Recurse -File -Force | Where-Object { $_.FullName -notmatch '\\\.git(\\|$)' } | ForEach-Object {
            $entry = "$name/" + $_.FullName.Substring($src.Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
        }
    }
}
finally { $archive.Dispose() }

Get-ChildItem $ReleaseDir | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
