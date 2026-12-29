[CmdletBinding()]
param(
    [string]$SourcePath
)

# One-shot Windows tool: regenerates the committed icon assets used by the
# Linux packages and AppImage (installer/linux/app-icon-*.png) from
# Assets/app-icon-source.png.
# Run it after changing the source artwork and commit the outputs.

. "$PSScriptRoot/ScriptCommon.ps1"
$RootDir = Initialize-RepoScript

if ([string]::IsNullOrWhiteSpace($SourcePath)) {
    $SourcePath = Join-Path $RootDir "src/Cafe.Launcher/Assets/app-icon-source.png"
}

$LinuxOutputDir = Join-Path $RootDir "installer/linux"

if (-not (Test-Path -LiteralPath $SourcePath -PathType Leaf)) {
    throw "Icon source image was not found: $SourcePath"
}

Add-Type -AssemblyName System.Drawing

function Get-ResizedPngBytes {
    param(
        [Parameter(Mandatory)]
        [System.Drawing.Image]$Source,
        [Parameter(Mandatory)]
        [int]$Size
    )

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.Clear([System.Drawing.Color]::Transparent)

            $side = [Math]::Min($Source.Width, $Source.Height)
            $sourceX = ($Source.Width - $side) / 2
            $sourceY = ($Source.Height - $side) / 2
            $destination = [System.Drawing.RectangleF]::new(0, 0, $Size, $Size)
            $sourceRect = [System.Drawing.RectangleF]::new($sourceX, $sourceY, $side, $side)
            $graphics.DrawImage($Source, $destination, $sourceRect, [System.Drawing.GraphicsUnit]::Pixel)
        }
        finally {
            $graphics.Dispose()
        }

        $stream = New-Object System.IO.MemoryStream
        try {
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            return , $stream.ToArray()
        }
        finally {
            $stream.Dispose()
        }
    }
    finally {
        $bitmap.Dispose()
    }
}

$sourceImage = [System.Drawing.Image]::FromFile($SourcePath)
try {
    [void][System.IO.Directory]::CreateDirectory($LinuxOutputDir)

    foreach ($size in @(256, 512)) {
        $pngBytes = Get-ResizedPngBytes -Source $sourceImage -Size $size
        $pngPath = Join-Path $LinuxOutputDir "app-icon-$size.png"
        [System.IO.File]::WriteAllBytes($pngPath, $pngBytes)
        Write-Host "Wrote $pngPath"
    }
}
finally {
    $sourceImage.Dispose()
}
