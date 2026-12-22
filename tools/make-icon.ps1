# Generates Assets\DancingDock.ico — multi-size (16,24,32,48,64,128,256) PNG-compressed ICO.
# Artwork: rounded gradient tile with three magnified dock bars and a soft glow.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'src\DancingDock\Assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$outPath = Join-Path $assets 'DancingDock.ico'

$sizes = @(16, 24, 32, 48, 64, 128, 256)

function New-IconBitmap([int]$S) {
    $bmp = New-Object System.Drawing.Bitmap($S, $S)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic

    # --- Rounded tile with vertical gradient ---
    $r = [Math]::Max(2, [int]($S * 0.22))
    $rect = New-Object System.Drawing.Rectangle(0, 0, $S, $S)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($S - $d, 0, $d, $d, 270, 90)
    $path.AddArc($S - $d, $S - $d, $d, $d, 0, 90)
    $path.AddArc(0, $S - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 64, 128, 255),
        [System.Drawing.Color]::FromArgb(255, 118, 84, 250),
        90.0)
    $g.FillPath($brush, $path)

    # --- Soft top highlight ---
    $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Rectangle(0, 0, $S, $S)),
        [System.Drawing.Color]::FromArgb(60, 255, 255, 255),
        [System.Drawing.Color]::FromArgb(0, 255, 255, 255),
        90)
    $g.FillPath($hl, $path)

    # --- Glow behind the middle bar ---
    $glowRect = New-Object System.Drawing.Rectangle(
        [int]($S * 0.30), [int]($S * 0.28), [int]($S * 0.40), [int]($S * 0.55))
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse($glowRect)
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(90, 255, 255, 255)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
    $g.FillPath($glowBrush, $glowPath)

    # --- Three dock bars (magnification look) ---
    $barW = [Math]::Max(2, [int]($S * 0.15))
    $gap = [Math]::Max(1, [int]($S * 0.09))
    $totalW = 3 * $barW + 2 * $gap
    $startX = [int](($S - $totalW) / 2)
    $baseY = [int]($S * 0.80)
    $heights = @(0.30, 0.50, 0.38)
    $alphas = @(170, 245, 200)

    for ($i = 0; $i -lt 3; $i++) {
        $h = [Math]::Max(2, [int]($S * $heights[$i]))
        $x = $startX + $i * ($barW + $gap)
        $y = $baseY - $h
        $barPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $br = [Math]::Max(1, [int]($barW * 0.35))
        $bd = $br * 2
        $barPath.AddArc($x, $y, $bd, $bd, 180, 90)
        $barPath.AddArc($x + $barW - $bd, $y, $bd, $bd, 270, 90)
        $barPath.AddArc($x + $barW - $bd, $y + $h - $bd, $bd, $bd, 0, 90)
        $barPath.AddArc($x, $y + $h - $bd, $bd, $bd, 90, 90)
        $barPath.CloseFigure()

        $barBrush = New-Object System.Drawing.SolidBrush(
            [System.Drawing.Color]::FromArgb($alphas[$i], 255, 255, 255))
        $g.FillPath($barBrush, $barPath)
    }

    # --- Subtle border ---
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 255, 255, 255), [Math]::Max(1, $S / 64))
    $g.DrawPath($pen, $path)

    $g.Dispose()
    return $bmp
}

# Encode each size as PNG and collect bytes.
$frames = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,@($s, $ms.ToArray())
    $bmp.Dispose()
    $ms.Dispose()
}

# Assemble the ICO container.
$count = $frames.Count
$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($stream)

$writer.Write([UInt16]0)          # reserved
$writer.Write([UInt16]1)          # type: icon
$writer.Write([UInt16]$count)     # count

$offset = 6 + 16 * $count
foreach ($frame in $frames) {
    $s = $frame[0]
    $bytes = $frame[1]
    $writer.Write([Byte]($(if ($s -ge 256) { 0 } else { $s })))  # width
    $writer.Write([Byte]($(if ($s -ge 256) { 0 } else { $s })))  # height
    $writer.Write([Byte]0)          # color count
    $writer.Write([Byte]0)          # reserved
    $writer.Write([UInt16]1)        # planes
    $writer.Write([UInt16]32)       # bit count
    $writer.Write([UInt32]$bytes.Length)
    $writer.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($frame in $frames) {
    $writer.Write($frame[1])
}

$writer.Flush()
[System.IO.File]::WriteAllBytes($outPath, $stream.ToArray())
$writer.Dispose()

Write-Host "Wrote $outPath ($((Get-Item $outPath).Length) bytes, $count sizes)"