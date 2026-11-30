# build/ の中間生成物を Dropbox で同期させないための関数。ほかのスクリプトから . で読み込む。
#   . (Join-Path $PSScriptRoot 'dropbox.ps1')
#   New-UnsyncedDirectory $dir
# build/releases（過去の版の nupkg。差分パッケージに要る）には使わない。

# path が Dropbox のフォルダの中にあるか（祖先に Dropbox のルートの印 .dropbox があるか）
function Test-InDropbox([string]$Path) {
    $dir = [IO.Path]::GetFullPath($Path)
    while ($dir) {
        if (Test-Path -LiteralPath (Join-Path $dir '.dropbox') -PathType Leaf) { return $true }
        $dir = Split-Path $dir -Parent
    }
    return $false
}

# フォルダを作り（あればそのまま）、Dropbox の中なら同期しない印を付ける。
# 消して作り直したフォルダは印が外れているので、中身を入れる前に呼ぶ。
# 同期済みのフォルダに後から印を付けても、Dropbox が数秒で外すことがある（2026-11 に確認）。そのときは
# 名前を変えて退避 → 印を付けた空のフォルダを作って 10 秒ほど待つ → 中身を移す → 退避したフォルダを消す、で付いた。
# 消して作り直すフォルダ（publish、test-results）は、この関数で作れば付く。
function New-UnsyncedDirectory([string]$Path) {
    New-Item -ItemType Directory -Force $Path | Out-Null
    if (-not (Test-InDropbox $Path)) { return }
    if (Get-Item -LiteralPath $Path -Stream com.dropbox.ignored -ErrorAction SilentlyContinue) { return }
    # Dropbox が作ったばかりのフォルダを一瞬つかんでいて、失敗することがある
    for ($i = 1; ; $i++) {
        try { Set-Content -LiteralPath $Path -Stream com.dropbox.ignored -Value 1 -ErrorAction Stop; return }
        catch {
            if ($i -ge 10) { Write-Warning "Dropbox の同期を止める印を付けられなかった: $Path"; return }
            Start-Sleep -Milliseconds 300
        }
    }
}
