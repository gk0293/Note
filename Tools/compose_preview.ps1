<#
.SYNOPSIS
    把 PrintWindow 截图合成到圆角阴影背景中，生成 README / 文档使用的预览图。
.DESCRIPTION
    自动裁掉透明窗口外的黑色边缘，再叠加渐变背景、柔和阴影与圆角裁切。
.EXAMPLE
    pwsh ./Tools/compose_preview.ps1 -In raw.png -Out docs/preview/main.png
#>
param(
    [Parameter(Mandatory = $true)][string]$In,
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$Pad = 52,
    [int]$Radius = 28,
    [int]$Ink = 0
)

Add-Type -AssemblyName System.Drawing

$full = [System.Drawing.Bitmap]::FromFile($In)

# 自动裁掉 PrintWindow 截图中透明窗口外的黑色边缘，只保留卡片本体。
$minX = $full.Width; $minY = $full.Height; $maxX = -1; $maxY = -1
for ($y = 0; $y -lt $full.Height; $y += 2) {
    for ($x = 0; $x -lt $full.Width; $x += 2) {
        $c = $full.GetPixel($x, $y)
        if (($c.R + $c.G + $c.B) -gt 24 -and $c.A -gt 200) {
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}
$minX = [Math]::Max(0, $minX + 3); $minY = [Math]::Max(0, $minY + 3)
$maxX = [Math]::Min($full.Width - 1, $maxX - 3); $maxY = [Math]::Min($full.Height - 1, $maxY - 3)
$cw = $maxX - $minX + 1; $ch = $maxY - $minY + 1
$src = New-Object System.Drawing.Bitmap $cw, $ch
$cg = [System.Drawing.Graphics]::FromImage($src)
$cg.DrawImage($full, (New-Object System.Drawing.Rectangle 0, 0, $cw, $ch), (New-Object System.Drawing.Rectangle $minX, $minY, $cw, $ch), [System.Drawing.GraphicsUnit]::Pixel)
$cg.Dispose()
$full.Dispose()

$W = $cw + $Pad * 2
$H = $ch + $Pad * 2
$bmp = New-Object System.Drawing.Bitmap $W, $H
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

$rect = New-Object System.Drawing.Rectangle 0, 0, $W, $H
if ($Ink -eq 1) {
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 37, 45, 54)), ([System.Drawing.Color]::FromArgb(255, 23, 60, 56)), 35
} else {
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 247, 241, 230)), ([System.Drawing.Color]::FromArgb(255, 218, 232, 227)), 38
}
$g.FillRectangle($bgBrush, $rect)
$bgBrush.Dispose()

function Draw-Glow([single]$cx, [single]$cy, [single]$rx, [single]$ry, [System.Drawing.Color]$color) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddEllipse($cx - $rx, $cy - $ry, $rx * 2, $ry * 2)
    $pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
    $pgb.CenterColor = $color
    $c = [System.Drawing.Color]::FromArgb(0, $color.R, $color.G, $color.B)
    $pgb.SurroundColors = @($c)
    $g.FillPath($pgb, $path)
    $pgb.Dispose()
    $path.Dispose()
}

if ($Ink -eq 1) {
    Draw-Glow ($W * 0.18) ($H * 0.18) ($W * 0.5) ($H * 0.4) ([System.Drawing.Color]::FromArgb(95, 240, 165, 91))
    Draw-Glow ($W * 0.88) ($H * 0.86) ($W * 0.48) ($H * 0.4) ([System.Drawing.Color]::FromArgb(80, 76, 171, 152))
} else {
    Draw-Glow ($W * 0.14) ($H * 0.14) ($W * 0.52) ($H * 0.42) ([System.Drawing.Color]::FromArgb(115, 247, 205, 140))
    Draw-Glow ($W * 0.9) ($H * 0.88) ($W * 0.5) ($H * 0.42) ([System.Drawing.Color]::FromArgb(105, 150, 196, 178))
}

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Soft layered shadow
for ($i = 22; $i -ge 0; $i--) {
    $alpha = if ($Ink -eq 1) { 7 } else { 5 }
    $inflate = $i * 0.9
    $shadowPath = New-RoundedPath ($Pad - $inflate) ($Pad - $inflate + 9) ($src.Width + $inflate * 2) ($src.Height + $inflate * 2) ($Radius + $inflate)
    $shadowBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($alpha, 20, 35, 32))
    $g.FillPath($shadowBrush, $shadowPath)
    $shadowBrush.Dispose()
    $shadowPath.Dispose()
}

$clip = New-RoundedPath $Pad $Pad $src.Width $src.Height $Radius
$g.SetClip($clip)
$dest = New-Object System.Drawing.Rectangle $Pad, $Pad, $src.Width, $src.Height
$g.DrawImage($src, $dest)
$g.ResetClip()
$clip.Dispose()

$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
$src.Dispose()
Write-Output "composed $Out"