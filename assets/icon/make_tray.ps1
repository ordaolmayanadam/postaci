# Monochrome notification-area (tray) icons, like Windows' own: an outlined envelope in one color, with a dot for
# unread mail. Two colors, for a dark taskbar (white) and a light one (near black), as Windows switches its own.
# Drawn per size, with the lines on whole pixels, so 16 px stays sharp; no other tools needed.
#   pwsh ./make_tray.ps1   ->  Tray-dark.ico, Tray-dark-unread.ico, Tray-light.ico, Tray-light-unread.ico (+ preview)
param([string]$OutDir = (Join-Path $PSScriptRoot '..\..\src\ExchangeMail.App\Assets'))
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48
$colors = @{ dark = [Drawing.Color]::FromArgb(255, 255, 255, 255); light = [Drawing.Color]::FromArgb(255, 28, 28, 28) }

function New-Glyph([int]$size, [Drawing.Color]$color, [bool]$unread) {
    $bmp = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'Half'
    $k = $size / 16.0
    $w = [Math]::Max(1, [Math]::Round($k))           # line width in whole pixels
    $half = $w / 2.0
    # Envelope: the outline's centre line sits on pixel centres for an odd width, on pixel edges for an even one.
    function Snap([double]$v) { [Math]::Round($v - $half) + $half }
    $left = Snap (1.5 * $k); $right = Snap (14.5 * $k); $top = Snap (3.5 * $k); $bottom = Snap (12.5 * $k)
    $r = [Math]::Max(1.0, 1.5 * $k)
    $pen = [Drawing.Pen]::new($color, $w); $pen.LineJoin = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $d = 2 * $r
    $path.AddArc($left, $top, $d, $d, 180, 90); $path.AddArc($right - $d, $top, $d, $d, 270, 90)
    $path.AddArc($right - $d, $bottom - $d, $d, $d, 0, 90); $path.AddArc($left, $bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.DrawPath($pen, $path)
    # The flap: from just inside the top corners down to the middle.
    $inset = 1.2 * $k
    $g.DrawLines($pen, [Drawing.PointF[]]@(
        [Drawing.PointF]::new($left + $inset, $top + $inset),
        [Drawing.PointF]::new($size / 2.0, (Snap (8.5 * $k))),
        [Drawing.PointF]::new($right - $inset, $top + $inset)))
    if ($unread) {
        # A dot over the top right corner, with a clear ring around it so it reads as a badge.
        $cx = 13.0 * $k; $cy = 4.0 * $k; $dot = 2.6 * $k; $gap = $dot + 1.1 * $k
        $g.CompositingMode = 'SourceCopy'
        $clear = [Drawing.SolidBrush]::new([Drawing.Color]::Transparent)
        $g.FillEllipse($clear, $cx - $gap, $cy - $gap, 2 * $gap, 2 * $gap)
        $g.CompositingMode = 'SourceOver'
        $fill = [Drawing.SolidBrush]::new($color)
        $g.FillEllipse($fill, $cx - $dot, $cy - $dot, 2 * $dot, 2 * $dot)
    }
    $g.Dispose()
    return $bmp
}

# An .ico of 32-bit BMP entries (BGRA, bottom-up, with an all-zero AND mask: the alpha decides).
function Write-Ico([string]$path, [Drawing.Bitmap[]]$images) {
    $entries = foreach ($im in $images) {
        $w = $im.Width; $h = $im.Height
        $ms = [IO.MemoryStream]::new(); $bw = [IO.BinaryWriter]::new($ms)
        $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
        $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
        for ($y = $h - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $w; $x++) { $c = $im.GetPixel($x, $y); $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A) } }
        $row = [Math]::Floor(($w + 31) / 32) * 4
        $bw.Write([byte[]]::new($row * $h))
        $bw.Flush(); , @($w, $ms.ToArray())
    }
    $out = [IO.MemoryStream]::new(); $bw = [IO.BinaryWriter]::new($out)
    $bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($e in $entries) {
        $bw.Write([byte]($e[0] % 256)); $bw.Write([byte]($e[0] % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$e[1].Length); $bw.Write([int]$offset)
        $offset += $e[1].Length
    }
    foreach ($e in $entries) { $bw.Write([byte[]]$e[1]) }
    $bw.Flush(); [IO.File]::WriteAllBytes($path, $out.ToArray())
}

$all = @{}
foreach ($theme in 'dark', 'light') {
    foreach ($unread in $false, $true) {
        $images = [Drawing.Bitmap[]]@($sizes | ForEach-Object { New-Glyph $_ $colors[$theme] $unread })
        $name = "Tray-$theme" + $(if ($unread) { '-unread' } else { '' }) + '.ico'
        Write-Ico (Join-Path $OutDir $name) $images
        $all["$theme-$unread"] = $images
        "$name"
    }
}

# Preview (tray_onizleme.png): each size, 4x enlarged, on a dark and on a light taskbar.
$cell = 48 * 4 + 16; $preview = [Drawing.Bitmap]::new($cell * $sizes.Count, $cell * 4)
$pg = [Drawing.Graphics]::FromImage($preview); $pg.InterpolationMode = 'NearestNeighbor'; $pg.PixelOffsetMode = 'Half'
$rowIndex = 0
foreach ($key in 'dark-False', 'dark-True', 'light-False', 'light-True') {
    $bg = if ($key -like 'dark*') { [Drawing.Color]::FromArgb(32, 32, 32) } else { [Drawing.Color]::FromArgb(238, 238, 238) }
    $pg.FillRectangle([Drawing.SolidBrush]::new($bg), 0, $rowIndex * $cell, $preview.Width, $cell)
    for ($i = 0; $i -lt $sizes.Count; $i++) { $im = $all[$key][$i]; $pg.DrawImage($im, $i * $cell + 8, $rowIndex * $cell + 8, $im.Width * 4, $im.Height * 4) }
    $rowIndex++
}
$preview.Save((Join-Path $PSScriptRoot 'tray_onizleme.png'))
