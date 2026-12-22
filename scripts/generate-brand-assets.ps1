# LedgerVault Brand Asset Generator
# Generates Windows multi-res .ico, WinUI 3 app/package PNG assets, and Inno Setup 24-bit BMP images
# from assets/brand/logo-master.png using System.Drawing (built into Windows PowerShell).
param(
    [string]$SourcePath = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SourcePath)) {
    $SourcePath = Join-Path $repoRoot "assets\brand\logo-master.png"
}

if (-not (Test-Path $SourcePath)) {
    Write-Error "Master logo not found at: $SourcePath"
    exit 1
}

$uiAssetsDir = Join-Path $repoRoot "src\LedgerVault.App.WinUI\Assets"
$installerAssetsDir = Join-Path $repoRoot "installer\assets"
New-Item -ItemType Directory -Force -Path $uiAssetsDir | Out-Null
New-Item -ItemType Directory -Force -Path $installerAssetsDir | Out-Null

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $Radius * 2.0
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Get-CroppedCleanLogo {
    param([System.Drawing.Bitmap]$Source)

    $w = $Source.Width
    $h = $Source.Height
    $midX = [int]($w / 2)
    $midY = [int]($h / 2)
    $threshold = 18

    $left = 0
    for ($x = 0; $x -lt $midX; $x++) {
        $c = $Source.GetPixel($x, $midY)
        if ([Math]::Max($c.R, [Math]::Max($c.G, $c.B)) -gt $threshold) { $left = $x; break }
    }
    $right = $w - 1
    for ($x = $w - 1; $x -gt $midX; $x--) {
        $c = $Source.GetPixel($x, $midY)
        if ([Math]::Max($c.R, [Math]::Max($c.G, $c.B)) -gt $threshold) { $right = $x; break }
    }
    $top = 0
    for ($y = 0; $y -lt $midY; $y++) {
        $c = $Source.GetPixel($midX, $y)
        if ([Math]::Max($c.R, [Math]::Max($c.G, $c.B)) -gt $threshold) { $top = $y; break }
    }
    $bottom = $h - 1
    for ($y = $h - 1; $y -gt $midY; $y--) {
        $c = $Source.GetPixel($midX, $y)
        if ([Math]::Max($c.R, [Math]::Max($c.G, $c.B)) -gt $threshold) { $bottom = $y; break }
    }

    $cropW = [Math]::Max(1, $right - $left + 1)
    $cropH = [Math]::Max(1, $bottom - $top + 1)
    $side = [Math]::Max($cropW, $cropH)

    # Create square canvas with transparent background and smooth rounded-squircle clip
    $out = New-Object System.Drawing.Bitmap($side, $side, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($out)
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        # Match the vault bezel corner radius (~21.5% of side) so black corners & corner watermarks are excluded cleanly
        $radius = [float]($side * 0.215)
        $clip = New-RoundedRectPath -X 1 -Y 1 -Width ($side - 2) -Height ($side - 2) -Radius $radius
        $g.SetClip($clip)

        $srcRect = New-Object System.Drawing.Rectangle($left, $top, $cropW, $cropH)
        $dstX = [int](($side - $cropW) / 2)
        $dstY = [int](($side - $cropH) / 2)
        $dstRect = New-Object System.Drawing.Rectangle($dstX, $dstY, $cropW, $cropH)
        $g.DrawImage($Source, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
        $clip.Dispose()
    } finally {
        $g.Dispose()
    }
    return $out
}

function Resize-PngBitmap {
    param(
        [System.Drawing.Bitmap]$Logo,
        [int]$Size,
        [float]$PaddingRatio = 0.04
    )
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        $pad = [int][Math]::Round($Size * $PaddingRatio)
        $drawSize = [Math]::Max(1, $Size - ($pad * 2))
        $g.DrawImage($Logo, $pad, $pad, $drawSize, $drawSize)
    } finally {
        $g.Dispose()
    }
    return $bmp
}

function Save-MultiResIco {
    param(
        [System.Drawing.Bitmap]$Logo,
        [int[]]$Sizes,
        [string]$OutputPath
    )
    $pngBlobs = New-Object System.Collections.Generic.List[byte[]]
    foreach ($s in $Sizes) {
        $pad = if ($s -le 24) { 0.0 } else { 0.03 }
        $bmp = Resize-PngBitmap -Logo $Logo -Size $s -PaddingRatio $pad
        $ms = New-Object System.IO.MemoryStream
        try {
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $pngBlobs.Add($ms.ToArray())
        } finally {
            $ms.Dispose()
            $bmp.Dispose()
        }
    }

    $fs = [System.IO.File]::Open($OutputPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header
        $bw.Write([uint16]0)             # Reserved
        $bw.Write([uint16]1)             # Type = 1 (ICON)
        $bw.Write([uint16]$Sizes.Length) # Image count

        $offset = 6 + (16 * $Sizes.Length)
        for ($i = 0; $i -lt $Sizes.Length; $i++) {
            $sz = $Sizes[$i]
            $blob = $pngBlobs[$i]
            $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz })) # Width
            $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz })) # Height
            $bw.Write([byte]0)                                       # Color count
            $bw.Write([byte]0)                                       # Reserved
            $bw.Write([uint16]1)                                     # Planes
            $bw.Write([uint16]32)                                    # BitCount
            $bw.Write([uint32]$blob.Length)                          # BytesInRes
            $bw.Write([uint32]$offset)                               # ImageOffset
            $offset += $blob.Length
        }

        foreach ($blob in $pngBlobs) {
            $bw.Write($blob)
        }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

function Save-WizardSidebarBmp {
    param(
        [System.Drawing.Bitmap]$Logo,
        [int]$Width,
        [int]$Height,
        [string]$OutputPath
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

        # Deep obsidian gradient (#0F172A -> #121826)
        $bgRect = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $bgRect,
            [System.Drawing.Color]::FromArgb(255, 15, 23, 42),
            [System.Drawing.Color]::FromArgb(255, 18, 24, 38),
            [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
        $g.FillRectangle($bgBrush, $bgRect)
        $bgBrush.Dispose()

        # Subtle emerald radial glow (#10B981) behind the upper-center logo
        $glowSize = [int]($Width * 1.15)
        $glowX = [int](($Width - $glowSize) / 2)
        $glowY = [int]($Height * 0.14)
        $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $glowPath.AddEllipse($glowX, $glowY, $glowSize, $glowSize)
        $pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
        $pgb.CenterColor = [System.Drawing.Color]::FromArgb(52, 16, 185, 129)
        $pgb.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 16, 185, 129))
        $g.FillPath($pgb, $glowPath)
        $pgb.Dispose()
        $glowPath.Dispose()

        # Hairline vertical right separator edge
        $edgePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(80, 16, 185, 129), 1)
        $g.DrawLine($edgePen, $Width - 1, 0, $Width - 1, $Height)
        $edgePen.Dispose()

        # Crisp centered logo in upper section
        $logoSize = [int][Math]::Round($Width * 0.56)
        $logoX = [int](($Width - $logoSize) / 2)
        $logoY = [int][Math]::Round($Height * 0.21)
        $g.DrawImage($Logo, $logoX, $logoY, $logoSize, $logoSize)

        # Minimalist brand title
        $scale = [float]($Width / 164.0)
        $titleFont = New-Object System.Drawing.Font("Segoe UI", [float](13.0 * $scale), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Point)
        $subFont = New-Object System.Drawing.Font("Segoe UI", [float](7.5 * $scale), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Point)
        $sf = New-Object System.Drawing.StringFormat
        $sf.Alignment = [System.Drawing.StringAlignment]::Center
        $sf.LineAlignment = [System.Drawing.StringAlignment]::Near

        $titleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 237, 234, 228))
        $subBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(190, 163, 179, 198))
        $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(200, 16, 185, 129))

        $textTop = [float]($logoY + $logoSize + (14 * $scale))
        $titleRect = New-Object System.Drawing.RectangleF(0, $textTop, $Width, (30 * $scale))
        $g.DrawString("LedgerVault", $titleFont, $titleBrush, $titleRect, $sf)

        # Subtle emerald divider bar
        $barW = [int](28 * $scale)
        $barH = [Math]::Max(1, [int](2 * $scale))
        $g.FillRectangle($accentBrush, [int](($Width - $barW) / 2), [int]($textTop + 26 * $scale), $barW, $barH)

        $subRect = New-Object System.Drawing.RectangleF((8 * $scale), ($textTop + 34 * $scale), ($Width - 16 * $scale), (32 * $scale))
        $g.DrawString("Personal Wealth & Cashflow OS", $subFont, $subBrush, $subRect, $sf)

        $titleFont.Dispose()
        $subFont.Dispose()
        $sf.Dispose()
        $titleBrush.Dispose()
        $subBrush.Dispose()
        $accentBrush.Dispose()

        $bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Save-WizardSmallBmp {
    param(
        [System.Drawing.Bitmap]$Logo,
        [int]$Width,
        [int]$Height,
        [string]$OutputPath
    )
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        # Dark obsidian matching header background (#0F172A -> #121826)
        $rect = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(255, 15, 23, 42),
            [System.Drawing.Color]::FromArgb(255, 18, 24, 38),
            [System.Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal)
        $g.FillRectangle($bgBrush, $rect)
        $bgBrush.Dispose()

        $logoSize = [int][Math]::Round([Math]::Min($Width, $Height) * 0.80)
        $x = [int](($Width - $logoSize) / 2)
        $y = [int](($Height - $logoSize) / 2)
        $g.DrawImage($Logo, $x, $y, $logoSize, $logoSize)

        $bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

Write-Host "[1/4] Loading & cropping master logo..." -ForegroundColor Cyan
$sourceImg = [System.Drawing.Bitmap]::FromFile($SourcePath)
$cleanLogo = $null
try {
    $cleanLogo = Get-CroppedCleanLogo -Source $sourceImg
} finally {
    $sourceImg.Dispose()
}

try {
    Write-Host "[2/4] Generating multi-resolution LedgerVault.ico..." -ForegroundColor Cyan
    $icoPath = Join-Path $uiAssetsDir "LedgerVault.ico"
    Save-MultiResIco -Logo $cleanLogo -Sizes @(16, 24, 32, 48, 64, 128, 256) -OutputPath $icoPath
    Copy-Item -Force -Path $icoPath -Destination (Join-Path $installerAssetsDir "setup-icon.ico")

    Write-Host "[3/4] Generating WinUI 3 PNG assets..." -ForegroundColor Cyan
    $pngSpecs = @(
        @{ Name = "Square44x44Logo.png"; Size = 44; Pad = 0.04 },
        @{ Name = "Square150x150Logo.png"; Size = 150; Pad = 0.06 },
        @{ Name = "StoreLogo.png"; Size = 50; Pad = 0.04 },
        @{ Name = "LockScreenLogo.png"; Size = 24; Pad = 0.02 },
        @{ Name = "logo-mark-64.png"; Size = 64; Pad = 0.02 },
        @{ Name = "logo-mark-256.png"; Size = 256; Pad = 0.02 }
    )
    foreach ($spec in $pngSpecs) {
        $bmp = Resize-PngBitmap -Logo $cleanLogo -Size $spec.Size -PaddingRatio $spec.Pad
        try {
            $bmp.Save((Join-Path $uiAssetsDir $spec.Name), [System.Drawing.Imaging.ImageFormat]::Png)
        } finally {
            $bmp.Dispose()
        }
    }

    Write-Host "[4/4] Generating Inno Setup 24-bit BMP images..." -ForegroundColor Cyan
    Save-WizardSidebarBmp -Logo $cleanLogo -Width 164 -Height 314 -OutputPath (Join-Path $installerAssetsDir "wizard-sidebar.bmp")
    Save-WizardSidebarBmp -Logo $cleanLogo -Width 246 -Height 471 -OutputPath (Join-Path $installerAssetsDir "wizard-sidebar-150.bmp")
    Save-WizardSmallBmp -Logo $cleanLogo -Width 55 -Height 58 -OutputPath (Join-Path $installerAssetsDir "wizard-small.bmp")
    Save-WizardSmallBmp -Logo $cleanLogo -Width 83 -Height 88 -OutputPath (Join-Path $installerAssetsDir "wizard-small-150.bmp")

    Write-Host "[OK] Brand assets generated successfully." -ForegroundColor Green
} finally {
    if ($cleanLogo) { $cleanLogo.Dispose() }
}
