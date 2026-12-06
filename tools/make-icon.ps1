# Draws the app icon (assets\app.ico) and the header picture (assets\header.png).
# Look: a dark-red Dota-style tile with the green ACCEPT button and a check mark on it.
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

Add-Type -AssemblyName System.Drawing
$assets = Join-Path $Root 'assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw-Icon([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 256.0

    # Red tile
    $tile = New-RoundRect (6*$k) (6*$k) (244*$k) (244*$k) (40*$k)
    $rect = New-Object System.Drawing.RectangleF (6*$k), (6*$k), (244*$k), (244*$k)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 0xD0, 0x3A, 0x1A)), ([System.Drawing.Color]::FromArgb(255, 0x5A, 0x0E, 0x08)), 60
    $g.FillPath($grad, $tile)
    if ($s -ge 32) {
        $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0x2A, 0x06, 0x04)), ([Math]::Max(1, 6*$k))
        $g.DrawPath($edge, $tile)
    }

    # Green ACCEPT button
    $bx = 26*$k; $by = 78*$k; $bw = 204*$k; $bh = 100*$k
    $btn = New-RoundRect $bx $by $bw $bh (14*$k)
    $brect = New-Object System.Drawing.RectangleF $bx, $by, $bw, $bh
    $bgrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $brect, ([System.Drawing.Color]::FromArgb(255, 0x5E, 0x96, 0x7A)), ([System.Drawing.Color]::FromArgb(255, 0x2E, 0x48, 0x3F)), 90
    $g.FillPath($bgrad, $btn)
    $bpen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0x9C, 0xC9, 0xAE)), ([Math]::Max(1, 5*$k))
    $g.DrawPath($bpen, $btn)

    # White check mark
    $cpen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0xF2, 0xF0, 0xE6)), ([Math]::Max(2, 22*$k))
    $cpen.StartCap = 'Round'; $cpen.EndCap = 'Round'; $cpen.LineJoin = 'Round'
    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (88*$k), (128*$k)),
        (New-Object System.Drawing.PointF (116*$k), (154*$k)),
        (New-Object System.Drawing.PointF (170*$k), (100*$k)))
    $g.DrawLines($cpen, $pts)

    $g.Dispose()
    return $bmp
}

# Icon file with PNG frames (supported by Windows Vista and later)
$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = foreach ($s in $sizes) {
    $bmp = Draw-Icon $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $bmp.Save((Join-Path $assets 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , @($s, $ms.ToArray())
}
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = if ($f[0] -ge 256) { 0 } else { $f[0] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$f[1].Length); $w.Write([UInt32]$offset)
    $offset += $f[1].Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $out.ToArray())
Write-Output "Wrote $(Join-Path $assets 'app.ico')"
