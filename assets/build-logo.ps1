# Renders the WinControl logo (same geometry as assets/logo.svg) to PNGs and a multi-size .ico.
# Usage (Windows PowerShell 5.1+): powershell -ExecutionPolicy Bypass -File assets\build-logo.ps1
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

Add-Type -AssemblyName System.Drawing

$Tile   = [Drawing.Color]::FromArgb(255, 0x16, 0x18, 0x1C)
$Track  = [Drawing.Color]::FromArgb(255, 0x34, 0x38, 0x41)
$Signal = [Drawing.Color]::FromArgb(255, 0xF0, 0x8A, 0x24)
$Needle = [Drawing.Color]::FromArgb(255, 0xEC, 0xED, 0xEF)

function New-Logo([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([Drawing.Color]::Transparent)

    $s = $size / 256.0
    # Small icons: thicker strokes, no hub, so the mark survives at 16-24 px.
    $boost = if ($size -le 24) { 1.7 } elseif ($size -le 48) { 1.3 } else { 1.0 }

    # Rounded tile
    $r = 56 * $s; $d = 2 * $r
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($size - $d, 0, $d, $d, 270, 90)
    $path.AddArc($size - $d, $size - $d, $d, $d, 0, 90)
    $path.AddArc(0, $size - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush $Tile), $path)

    # Dial: centre (128,140), radius 82; GDI+ angles run clockwise from +x like the SVG.
    $cx = 128 * $s; $cy = 140 * $s; $rad = 82 * $s
    $rect = New-Object Drawing.RectangleF ($cx - $rad), ($cy - $rad), (2 * $rad), (2 * $rad)
    $arcWidth = [single](20 * $s * $boost)

    $pTrack = New-Object Drawing.Pen $Track, $arcWidth
    $pTrack.StartCap = 'Round'; $pTrack.EndCap = 'Round'
    $g.DrawArc($pTrack, $rect, 330, 75)

    $pSignal = New-Object Drawing.Pen $Signal, $arcWidth
    $pSignal.StartCap = 'Round'; $pSignal.EndCap = 'Round'
    $g.DrawArc($pSignal, $rect, 135, 195)

    # Needle toward 330 degrees
    $pNeedle = New-Object Drawing.Pen $Needle, ([single](14 * $s * $boost))
    $pNeedle.StartCap = 'Round'; $pNeedle.EndCap = 'Round'
    $g.DrawLine($pNeedle, $cx, $cy, [single](179.96 * $s), [single](110 * $s))
    if ($size -gt 24) {
        $hub = 15 * $s
        $g.FillEllipse((New-Object Drawing.SolidBrush $Needle), ($cx - $hub), ($cy - $hub), (2 * $hub), (2 * $hub))
    }

    $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

$assets = Join-Path $Root 'assets'
$appAssets = Join-Path $Root 'WinControl.App\Assets'
New-Item -ItemType Directory -Force $appAssets | Out-Null

# PNGs for README / UI
foreach ($size in 64, 128, 256, 512) {
    $b = New-Logo $size
    $b.Save((Join-Path $assets "logo-$size.png"), [Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 128) { $b.Save((Join-Path $appAssets 'logo.png'), [Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
}

# Multi-size ICO with PNG-compressed entries (supported since Windows Vista).
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
# Sizes below 256 are stored as 32-bit DIBs (what every Windows decoder reads); 256 as PNG.
function Get-DibBytes($bmp) {
    $n = $bmp.Width
    $ms = New-Object IO.MemoryStream
    $bw = New-Object IO.BinaryWriter $ms
    $bw.Write([uint32]40); $bw.Write([int32]$n); $bw.Write([int32]($n * 2))   # height covers XOR + AND masks
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
    $bw.Write([uint32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $n - 1; $y -ge 0; $y--) {          # bottom-up BGRA
        for ($x = 0; $x -lt $n; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
        }
    }
    $maskRow = [int]([math]::Ceiling($n / 32.0) * 4)                     # AND mask unused with alpha
    $bw.Write((New-Object byte[] ($maskRow * $n)))
    $bw.Flush()
    return , $ms.ToArray()
}
$images = foreach ($size in $sizes) {
    $b = New-Logo $size
    if ($size -ge 256) { , (Get-PngBytes $b) } else { , (Get-DibBytes $b) }
    $b.Dispose()
}
$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $appAssets 'WinControl.ico'), $ico.ToArray())
"Wrote logo PNGs to $assets and WinControl.ico to $appAssets"
