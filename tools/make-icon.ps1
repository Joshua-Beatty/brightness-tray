# Draws the app icon and writes assets\icon.ico (multi-size) and assets\icon.png (256 px).
# Run from anywhere:  pwsh tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing

$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-IconPng([int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded-square background.
    $pad = $size * 0.04
    $side = $size - 2 * $pad
    $radius = $side * 0.23
    $d = 2 * $radius
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $side - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $side - $d, $pad + $side - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $side - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $rect = [System.Drawing.RectangleF]::new($pad, $pad, $side, $side)
    $fill = [System.Drawing.Drawing2D.LinearGradientBrush]::new($rect,
        [System.Drawing.Color]::FromArgb(255, 49, 46, 129), [System.Drawing.Color]::FromArgb(255, 15, 23, 42), 55.0)
    $g.FillPath($fill, $path)

    # Sun: a disc and eight rays.
    $sun = [System.Drawing.Color]::FromArgb(255, 253, 211, 77)
    $c = $size / 2.0
    $disc = $size * 0.17
    $brush = [System.Drawing.SolidBrush]::new($sun)
    $g.FillEllipse($brush, [float]($c - $disc), [float]($c - $disc), [float](2 * $disc), [float](2 * $disc))
    $pen = [System.Drawing.Pen]::new($sun, [float]([Math]::Max(1.2, $size * 0.065)))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $inner = $size * 0.255; $outer = $size * 0.355
    for ($i = 0; $i -lt 8; $i++) {
        $a = $i * [Math]::PI / 4
        $g.DrawLine($pen, [float]($c + $inner * [Math]::Cos($a)), [float]($c + $inner * [Math]::Sin($a)),
                          [float]($c + $outer * [Math]::Cos($a)), [float]($c + $outer * [Math]::Sin($a)))
    }

    $g.Dispose()
    $stream = [System.IO.MemoryStream]::new()
    $bmp.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$pngs = $sizes | ForEach-Object { , (New-IconPng $_) }

# ICO container with PNG-encoded images.
$out = [System.IO.MemoryStream]::new()
$w = [System.IO.BinaryWriter]::new($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $w.Write($png) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'icon.ico'), $out.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $assets 'icon.png'), $pngs[-1])
"Wrote icon.ico ($($out.Length) bytes) and icon.png to $assets"
