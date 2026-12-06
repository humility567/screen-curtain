# 生成 电脑幕布.ico（多尺寸 PNG 内嵌 ICO）
Add-Type -AssemblyName System.Drawing

$icoPath = Join-Path $PSScriptRoot "curtain.ico"

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [math]::Max(1, [int]($size * 0.04))
    $rect = New-Object System.Drawing.Rectangle $pad, $pad, ($size - 2 * $pad), ($size - 2 * $pad)
    $r = [int]($size * 0.22)
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 46, 50, 58)), ([System.Drawing.Color]::FromArgb(255, 14, 16, 20)), 90.0
    $g.FillPath($brush, $path)

    $penW = [math]::Max(1.4, $size * 0.065)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 236, 242, 250)), ([single]$penW)
    $cw = [single]($size * 0.48)
    $cx = [single](($size - $cw) / 2.0)
    $cy = [single](($size - $cw) / 2.0)
    $g.DrawEllipse($pen, $cx, $cy, $cw, $cw)

    $handPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]([math]::Max(1.2, $size * 0.05)))
    $handPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $handPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $mx = [single]($size / 2.0)
    $my = [single]($size / 2.0)
    $g.DrawLine($handPen, $mx, $my, $mx, [single]($my - $cw * 0.30))
    $g.DrawLine($handPen, $mx, $my, [single]($mx + $cw * 0.26), $my)

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , ($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length)
    $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Output ("icon ok: " + (Get-Item $icoPath).Length)
