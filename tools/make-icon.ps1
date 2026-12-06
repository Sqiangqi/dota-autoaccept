# Draws the app icon (assets\app.ico).
# Look: the Dota 2 logo (assets\dota-logo.png) with a green check-mark badge for "accept".
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

Add-Type -AssemblyName System.Drawing
$assets = Join-Path $Root 'assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$script:logo = [System.Drawing.Image]::FromFile((Join-Path $assets 'dota-logo.png'))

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
    $g.InterpolationMode = 'HighQualityBicubic'

    # Dota 2 logo as the background
    $g.DrawImage($script:logo, (2*$k), (2*$k), (252*$k), (252*$k))

    # Green "accept" badge with a white check mark, bottom-right
    $cx = 182*$k; $cy = 182*$k; $r = 64*$k
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x1E, 0x24, 0x2B))), ($cx - $r - 6*$k), ($cy - $r - 6*$k), (2*$r + 12*$k), (2*$r + 12*$k))
    $brect = New-Object System.Drawing.RectangleF ($cx - $r), ($cy - $r), (2*$r), (2*$r)
    $bgrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $brect, ([System.Drawing.Color]::FromArgb(255, 0x6B, 0xE0, 0x5A)), ([System.Drawing.Color]::FromArgb(255, 0x22, 0x8B, 0x2E)), 90
    $g.FillEllipse($bgrad, $brect)
    $cpen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(2, 18*$k))
    $cpen.StartCap = 'Round'; $cpen.EndCap = 'Round'; $cpen.LineJoin = 'Round'
    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($cx - 32*$k), ($cy + 2*$k)),
        (New-Object System.Drawing.PointF ($cx - 8*$k), ($cy + 26*$k)),
        (New-Object System.Drawing.PointF ($cx + 32*$k), ($cy - 24*$k)))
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
