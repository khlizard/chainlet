# アプリのアイコン（src/CarlaHost.App/app.ico）を描き直す。絵柄を変えるときだけ実行する。
# 絵柄は src/CarlaHost.App/app-icon.svg と同じ（ラックの段で組んだ「C」と、動作中のランプ）。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\CarlaHost.App\app.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 256

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$size) {
    # 1024px で描いてから縮める（小さいサイズの縁をなめらかにする）
    $big = New-Object System.Drawing.Bitmap 1024, 1024, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform(4, 4) # 256 の座標で描く
    $fill = {
        param($hex, $path)
        $b = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($hex))
        $g.FillPath($b, $path); $b.Dispose(); $path.Dispose()
    }
    & $fill '#12161b' (New-RoundRect 0 0 256 256 48)
    & $fill '#5ad1e6' (New-RoundRect 72 48 128 28 8)
    & $fill '#e6edf3' (New-RoundRect 48 92 72 28 8)
    & $fill '#e6edf3' (New-RoundRect 48 136 72 28 8)
    & $fill '#5ad1e6' (New-RoundRect 72 180 128 28 8)
    $lamp = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#ffb454'))
    $g.FillEllipse($lamp, 162, 114, 28, 28); $lamp.Dispose()
    $g.Dispose()

    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g2 = [System.Drawing.Graphics]::FromImage($bmp)
    $g2.InterpolationMode = 'HighQualityBicubic'
    $g2.PixelOffsetMode = 'HighQuality'
    $g2.CompositingQuality = 'HighQuality'
    $g2.DrawImage($big, 0, 0, $size, $size)
    $g2.Dispose(); $big.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$pngs = foreach ($s in $sizes) { , (New-IconPng $s) }

# ICO（各サイズを PNG のまま入れる）
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)) # 256 は 0 と書く
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Dispose(); $fs.Dispose()
"wrote $out ($((Get-Item $out).Length) bytes, sizes: $($sizes -join ', '))"
