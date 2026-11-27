#Requires -Version 5.1
<#
    生成 app.ico（多尺寸、PNG 压缩的 ICO）。
    用法：powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$target = Join-Path $root 'app.ico'

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [single]($r * 2)
    if ($d -le 0) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($x, $y, $w, $h)))
        return $path
    }
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc(($x + $w - $d), $y, $d, $d, 270, 90)
    $path.AddArc(($x + $w - $d), ($y + $h - $d), $d, $d, 0, 90)
    $path.AddArc($x, ($y + $h - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        # 背景：圆角方块 + 上下渐变
        $radius = [single]([math]::Max(2.0, $size * 0.22))
        $bgPath = New-RoundedPath 0.5 0.5 ($size - 1) ($size - 1) $radius
        $rect = New-Object System.Drawing.RectangleF(0, 0, $size, $size)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(255, 45, 150, 235),
            [System.Drawing.Color]::FromArgb(255, 0, 90, 168),
            [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
        $g.FillPath($brush, $bgPath)
        $brush.Dispose()
        $bgPath.Dispose()

        # 下载箭头（白色）
        $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $shaftW = [single]($size * 0.16)
        $cx = [single]($size / 2.0)
        $top = [single]($size * 0.20)
        $shaftBottom = [single]($size * 0.52)
        $headHalf = [single]($size * 0.26)
        $tip = [single]($size * 0.74)
        $points = New-Object 'System.Drawing.PointF[]' 7
        $points[0] = New-Object System.Drawing.PointF(($cx - $shaftW / 2), $top)
        $points[1] = New-Object System.Drawing.PointF(($cx + $shaftW / 2), $top)
        $points[2] = New-Object System.Drawing.PointF(($cx + $shaftW / 2), $shaftBottom)
        $points[3] = New-Object System.Drawing.PointF(($cx + $headHalf), $shaftBottom)
        $points[4] = New-Object System.Drawing.PointF($cx, $tip)
        $points[5] = New-Object System.Drawing.PointF(($cx - $headHalf), $shaftBottom)
        $points[6] = New-Object System.Drawing.PointF(($cx - $shaftW / 2), $shaftBottom)
        $g.FillPolygon($white, $points)

        # 底部托盘
        $barW = [single]($size * 0.44)
        $barH = [single]([math]::Max(1.0, $size * 0.075))
        $barX = [single]($cx - $barW / 2)
        $barY = [single]($size * 0.82)
        $barPath = New-RoundedPath $barX $barY $barW $barH ([single]($barH / 2))
        $g.FillPath($white, $barPath)
        $barPath.Dispose()
        $white.Dispose()

        $stream = New-Object System.IO.MemoryStream
        $bmp.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return , $stream.ToArray()
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = @()
foreach ($size in $sizes) { $images += , (New-IconPng $size) }

$count = $sizes.Count
$ms = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($ms)
$writer.Write([uint16]0)      # reserved
$writer.Write([uint16]1)      # type = icon
$writer.Write([uint16]$count) # image count

$offset = 6 + 16 * $count
for ($i = 0; $i -lt $count; $i++) {
    $size = $sizes[$i]
    $data = $images[$i]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $writer.Write([byte]$dim)   # width
    $writer.Write([byte]$dim)   # height
    $writer.Write([byte]0)      # palette
    $writer.Write([byte]0)      # reserved
    $writer.Write([uint16]1)    # planes
    $writer.Write([uint16]32)   # bpp
    $writer.Write([uint32]$data.Length)
    $writer.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $writer.Write($data) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($target, $ms.ToArray())
$writer.Dispose()
$ms.Dispose()

Write-Host ("已生成 {0}（{1} 字节，{2} 个尺寸）" -f $target, (Get-Item $target).Length, $count) -ForegroundColor Green
