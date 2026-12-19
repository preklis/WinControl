<#
  Builds the WinControl MSI.
    1. Publishes WinControl.App self-contained for win-x64 into publish\app
    2. Generates the installer's licence page (from LICENSE) and its two bitmaps (from the logo)
    3. Builds installer\WinControl.Installer.wixproj into publish\installer\WinControl-<version>-x64.msi
  Requires the .NET 10 SDK. WiX Toolset 5 is restored from NuGet; nothing else needs installing.
#>
param([switch]$SkipPublish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$here = $PSScriptRoot

if (-not $SkipPublish) {
    $publish = Join-Path $root 'publish\app'
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
    dotnet publish (Join-Path $root 'WinControl.App') -p:PublishProfile=win-x64 -nologo -v q
    if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
}

# Licence page: LICENSE as plain RTF paragraphs.
$text = Get-Content (Join-Path $root 'LICENSE') -Raw
$escaped = $text.Replace('\', '\\').Replace('{', '\{').Replace('}', '\}')
$escaped = [regex]::Replace($escaped, '[^\u0000-\u007F]', { param($m) '\u' + [int][char]$m.Value + '?' })
$paragraphs = ($escaped -split "\r?\n\r?\n") | ForEach-Object { ($_ -replace '\s*\r?\n\s*', ' ').Trim() } | Where-Object { $_ }
$rtf = "{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\fs17 " + (($paragraphs | ForEach-Object { $_ + '\par\par ' }) -join '') + '}'
[IO.File]::WriteAllText((Join-Path $here 'License.rtf'), $rtf, [Text.Encoding]::ASCII)

# Bitmaps: WiX draws its own text on the white areas.
Add-Type -AssemblyName System.Drawing
$logo = [Drawing.Image]::FromFile((Join-Path $root 'assets\logo-256.png'))
$graphite = [Drawing.Color]::FromArgb(0x16, 0x18, 0x1C)
function New-Canvas($w, $h) {
    $b = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.TextRenderingHint = 'ClearTypeGridFit'
    $g.Clear([Drawing.Color]::White)
    return $b, $g
}
# Welcome/finish dialogs: 493x312, graphite panel on the left 164 px.
$b, $g = New-Canvas 493 312
$g.FillRectangle((New-Object Drawing.SolidBrush $graphite), 0, 0, 164, 312)
$g.DrawImage($logo, 34, 40, 96, 96)
$font = New-Object Drawing.Font 'Segoe UI Semibold', 13
$g.DrawString('WinControl', $font, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 150, 164, 30), (New-Object Drawing.StringFormat -Property @{ Alignment = 'Center' }))
$g.Dispose(); $b.Save((Join-Path $here 'dialog.bmp'), [Drawing.Imaging.ImageFormat]::Bmp); $b.Dispose()
# Banner on inner pages: 493x58, logo on the right.
$b, $g = New-Canvas 493 58
$g.DrawImage($logo, 493 - 52, 7, 44, 44)
$g.Dispose(); $b.Save((Join-Path $here 'banner.bmp'), [Drawing.Imaging.ImageFormat]::Bmp); $b.Dispose()
$logo.Dispose()

dotnet build (Join-Path $here 'WinControl.Installer.wixproj') -c Release -nologo -v q
if ($LASTEXITCODE) { throw "MSI build failed ($LASTEXITCODE)" }
Get-ChildItem (Join-Path $root 'publish\installer') -Filter *.msi | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
