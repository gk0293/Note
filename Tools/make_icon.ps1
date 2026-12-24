<#
.SYNOPSIS
    生成多尺寸应用图标 Assets/app.ico，并在 Tools/icon_preview.png 输出 256px 预览。
.EXAMPLE
    pwsh ./Tools/make_icon.ps1
#>
Add-Type -AssemblyName System.Drawing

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

function New-IconPng([int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [single]($size / 256.0)

    $bgPath = New-RoundedPath (10*$s) (10*$s) (236*$s) (236*$s) (58*$s)
    $bgBrush = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.PointF]::new(0,0), [System.Drawing.PointF]::new($size,$size), [System.Drawing.Color]::FromArgb(255,34,88,78), [System.Drawing.Color]::FromArgb(255,18,53,47))
    $g.FillPath($bgBrush, $bgPath)
    $edgePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(38,255,255,255), [single][Math]::Max(1.0, 2.0*$s))
    $g.DrawPath($edgePen, $bgPath)

    # ambient glow behind paper
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse((40*$s), (32*$s), (176*$s), (176*$s))
    $glowBrush = [System.Drawing.Drawing2D.PathGradientBrush]::new($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(40, 255, 196, 120)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 196, 120))
    $g.FillPath($glowBrush, $glowPath)

    # paper shadow
    $notePath = New-RoundedPath (59*$s) (50*$s) (138*$s) (152*$s) (22*$s)
    $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(62, 0, 0, 0))
    $g.TranslateTransform(5*$s, 9*$s)
    $g.FillPath($shadowBrush, $notePath)
    $g.ResetTransform()

    # paper body
    $paperBrush = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.PointF]::new(59*$s,50*$s), [System.Drawing.PointF]::new(197*$s,202*$s), [System.Drawing.Color]::FromArgb(255,255,249,235), [System.Drawing.Color]::FromArgb(255,247,224,176))
    $g.FillPath($paperBrush, $notePath)

    # folded corner
    $foldBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255,235,204,146))
    $foldPts = [System.Drawing.PointF[]]@([System.Drawing.PointF]::new(197*$s, 166*$s), [System.Drawing.PointF]::new(197*$s, 202*$s), [System.Drawing.PointF]::new(160*$s, 202*$s))
    $g.FillPolygon($foldBrush, $foldPts)

    # warm accent heading
    $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 208, 98, 58))
    $tab = New-RoundedPath (83*$s) (79*$s) (52*$s) (12*$s) (6*$s)
    $g.FillPath($accentBrush, $tab)

    # text lines
    $lineBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(236, 39, 77, 70))
    $lines = @(@(83, 112, 88), @(83, 138, 66), @(83, 164, 54))
    foreach ($l in $lines) {
        $lp = New-RoundedPath ($l[0]*$s) ($l[1]*$s) ($l[2]*$s) (12*$s) (6*$s)
        $g.FillPath($lineBrush, $lp)
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose(); $bmp.Dispose()
    return ,$bytes
}

$sizes = @(256, 128, 64, 48, 32, 24, 16)
$frames = @()
foreach ($sz in $sizes) { $frames += ,(New-IconPng $sz) }

$outPath = Join-Path $PSScriptRoot '..\Assets\app.ico'
$fs = [System.IO.File]::Create($outPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$frames[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
for ($i = 0; $i -lt $sizes.Count; $i++) { $bw.Write($frames[$i]) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

# preview PNG for visual check
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon_preview.png'), $frames[0])
Write-Output "ICO written: $outPath ($((Get-Item $outPath).Length) bytes)"

