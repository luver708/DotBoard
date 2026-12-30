$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$icoPath = Join-Path $root 'DotBoard.ico'
$exePath = Join-Path $root 'DotBoard.exe'

# 1. Generate clean multi-size PNG-encoded ICO
Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.06)
    $w = [float]($size - $pad * 2)
    $r = [float]($size * 0.22)
    $d = $r * 2

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(212, 212, 216), [Math]::Max(1.0, $size * 0.04))
    $g.FillPath($bgBrush, $path)
    $g.DrawPath($borderPen, $path)

    # 3x3 subtle dot grid
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(203, 213, 225))
    $blueBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(37, 99, 235))
    $dotR = [Math]::Max(1.0, $size * 0.05)
    foreach ($gx in @(0.28, 0.50, 0.72)) {
        foreach ($gy in @(0.28, 0.50, 0.72)) {
            $cx = $size * $gx
            $cy = $size * $gy
            $b = if ($gx -eq 0.72 -and $gy -eq 0.72) { $blueBrush } else { $dotBrush }
            $g.FillEllipse($b, $cx - $dotR, $cy - $dotR, $dotR * 2, $dotR * 2)
        }
    }

    # Diagonal pen stroke
    $strokePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(24, 24, 27), [Math]::Max(1.6, $size * 0.09))
    $strokePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $strokePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($strokePen, [float]($size * 0.30), [float]($size * 0.70), [float]($size * 0.68), [float]($size * 0.32))

    $g.Dispose()
    return $bmp
}

$bmp = New-IconBitmap 64
$hIcon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hIcon)
$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$icon.Save($fs)
$fs.Close()
$icon.Dispose()
$bmp.Dispose()

# 2. Compile standalone EXE with .NET Framework csc.exe
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$argsList = @(
    '/nologo',
    '/codepage:65001',
    '/target:winexe',
    '/optimize+',
    "/win32icon:$icoPath",
    "/out:$exePath",
    '/reference:System.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll',
    (Join-Path $srcDir 'Program.cs'),
    (Join-Path $srcDir 'Models.cs'),
    (Join-Path $srcDir 'BoardRenderer.cs'),
    (Join-Path $srcDir 'MainForm.cs')
)

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Get-Item $exePath | Select-Object Name, Length, FullName
