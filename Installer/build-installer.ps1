$ErrorActionPreference = "Stop"

$rootDir = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $rootDir "NesiaDownloader.csproj"
$iconSource = Join-Path $rootDir "Assets\app.ico"
$publishDir = Join-Path $rootDir "publish\win-x64"
$distDir = Join-Path $rootDir "dist"
$installerAssetsDir = Join-Path $PSScriptRoot "assets"
$issPath = Join-Path $PSScriptRoot "NesiaDownloader.iss"

New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
New-Item -ItemType Directory -Force -Path $installerAssetsDir | Out-Null

Write-Host "==> [1/4] Generating Inno Setup Wizard Branding Assets (BMP)..." -ForegroundColor Cyan
Add-Type -AssemblyName System.Drawing

function Draw-NesiaBadge([System.Drawing.Graphics]$g, [float]$cx, [float]$cy, [float]$size) {
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

    $scale = $size / 256.0
    $pad = 14.0 * $scale
    $w = $size - (2.0 * $pad)
    $h = $size - (2.0 * $pad)
    $r = 54.0 * $scale
    $d = $r * 2.0
    $bx = $cx - ($size / 2.0) + $pad
    $by = $cy - ($size / 2.0) + $pad

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($bx, $by, $d, $d, 180, 90)
    $path.AddArc($bx + $w - $d, $by, $d, $d, 270, 90)
    $path.AddArc($bx + $w - $d, $by + $h - $d, $d, $d, 0, 90)
    $path.AddArc($bx, $by + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object System.Drawing.RectangleF($bx, $by, $w, $h)
    $gradBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 24, 24, 27),
        [System.Drawing.Color]::FromArgb(255, 9, 9, 11),
        55.0
    )
    $g.FillPath($gradBrush, $path)

    $rimPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(100, 255, 255, 255), [Math]::Max(1.0, 2.0 * $scale))
    $g.DrawPath($rimPen, $path)

    $penW = [Math]::Max(1.8, 14.0 * $scale)
    $whitePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
    $whitePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $whitePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $whitePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $originX = $cx - ($size / 2.0)
    $originY = $cy - ($size / 2.0)

    # Down arrow shaft
    $g.DrawLine($whitePen, $originX + (128.0 * $scale), $originY + (68.0 * $scale), $originX + (128.0 * $scale), $originY + (140.0 * $scale))

    # Down arrow head
    $p1 = [System.Drawing.PointF]::new($originX + (88.0 * $scale), $originY + (108.0 * $scale))
    $p2 = [System.Drawing.PointF]::new($originX + (128.0 * $scale), $originY + (148.0 * $scale))
    $p3 = [System.Drawing.PointF]::new($originX + (168.0 * $scale), $originY + (108.0 * $scale))
    $g.DrawLines($whitePen, [System.Drawing.PointF[]]@($p1, $p2, $p3))

    # Tray base
    $t1 = [System.Drawing.PointF]::new($originX + (78.0 * $scale), $originY + (168.0 * $scale))
    $t2 = [System.Drawing.PointF]::new($originX + (78.0 * $scale), $originY + (186.0 * $scale))
    $t3 = [System.Drawing.PointF]::new($originX + (178.0 * $scale), $originY + (186.0 * $scale))
    $t4 = [System.Drawing.PointF]::new($originX + (178.0 * $scale), $originY + (168.0 * $scale))
    $g.DrawLines($whitePen, [System.Drawing.PointF[]]@($t1, $t2, $t3, $t4))

    $gradBrush.Dispose()
    $rimPen.Dispose()
    $whitePen.Dispose()
    $path.Dispose()
}

# 1. Generate wizard-banner.bmp (164 x 314, 24-bit RGB)
$bannerBmp = New-Object System.Drawing.Bitmap(164, 314, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
$bg = [System.Drawing.Graphics]::FromImage($bannerBmp)
$bg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$bg.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

$gradRect = New-Object System.Drawing.Rectangle(0, 0, 164, 314)
$bannerBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $gradRect,
    [System.Drawing.Color]::FromArgb(255, 10, 10, 10),
    [System.Drawing.Color]::FromArgb(255, 24, 24, 27),
    90.0
)
$bg.FillRectangle($bannerBrush, $gradRect)

# Main Emblem in center
Draw-NesiaBadge $bg 82.0 115.0 72.0

# Title & Subtitle on Banner
$titleFont = New-Object System.Drawing.Font("Segoe UI", 11.5, [System.Drawing.FontStyle]::Bold)
$subFont = New-Object System.Drawing.Font("Segoe UI", 8.0, [System.Drawing.FontStyle]::Regular)
$whiteTextBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 245, 250, 255))
$mutedTextBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 175, 215, 235))
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center

$bg.DrawString("Nesia Downloader", $titleFont, $whiteTextBrush, [float]82.0, [float]174.0, $sf)
$bg.DrawString("Media Desktop App", $subFont, $mutedTextBrush, [float]82.0, [float]198.0, $sf)
$bg.DrawString("v3.0", $subFont, $mutedTextBrush, [float]82.0, [float]214.0, $sf)

$bannerPath = Join-Path $installerAssetsDir "wizard-banner.bmp"
$bannerBmp.Save($bannerPath, [System.Drawing.Imaging.ImageFormat]::Bmp)

$bannerBrush.Dispose()
$titleFont.Dispose()
$subFont.Dispose()
$whiteTextBrush.Dispose()
$mutedTextBrush.Dispose()
$sf.Dispose()
$bg.Dispose()
$bannerBmp.Dispose()

# 2. Generate wizard-small.bmp (55 x 55, 24-bit RGB)
$smallBmp = New-Object System.Drawing.Bitmap(55, 55, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
$sg = [System.Drawing.Graphics]::FromImage($smallBmp)
$sg.Clear([System.Drawing.Color]::White)
Draw-NesiaBadge $sg 27.5 27.5 44.0
$smallPath = Join-Path $installerAssetsDir "wizard-small.bmp"
$smallBmp.Save($smallPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
$sg.Dispose()
$smallBmp.Dispose()

Write-Host "==> [2/4] Stopping any running NesiaDownloader process & publishing Single-File Release..." -ForegroundColor Cyan
Get-Process NesiaDownloader -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    --output $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Copy-Item -Path $iconSource -Destination (Join-Path $publishDir "app.ico") -Force

# Ensure tools and wwwroot are staged in publish folder
if (Test-Path (Join-Path $rootDir "tools")) {
    $destTools = Join-Path $publishDir "tools"
    if (-not (Test-Path $destTools)) { New-Item -ItemType Directory -Force -Path $destTools | Out-Null }
    Copy-Item -Path (Join-Path $rootDir "tools\*") -Destination $destTools -Recurse -Force
}

if (Test-Path (Join-Path $rootDir "WebUI")) {
    $destWebUi = Join-Path $publishDir "WebUI"
    if (-not (Test-Path $destWebUi)) { New-Item -ItemType Directory -Force -Path $destWebUi | Out-Null }
    Copy-Item -Path (Join-Path $rootDir "WebUI\index.html") -Destination $destWebUi -Force
    Copy-Item -Path (Join-Path $rootDir "WebUI\preload-theme.js") -Destination $destWebUi -Force
    if (Test-Path (Join-Path $rootDir "WebUI\app-logo.png")) {
        Copy-Item -Path (Join-Path $rootDir "WebUI\app-logo.png") -Destination $destWebUi -Force
    }
    if (Test-Path (Join-Path $rootDir "WebUI\styles")) {
        Copy-Item -Path (Join-Path $rootDir "WebUI\styles") -Destination $destWebUi -Recurse -Force
    }
    if (Test-Path (Join-Path $rootDir "WebUI\dist")) {
        Copy-Item -Path (Join-Path $rootDir "WebUI\dist") -Destination $destWebUi -Recurse -Force
    }
}

Write-Host "==> [3/4] Locating Inno Setup Compiler (ISCC.exe)..." -ForegroundColor Cyan
function Find-IsccPath {
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $candidates = @(
        "$env:LocalAppData\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

$iscc = Find-IsccPath
if (-not $iscc) {
    Write-Host "Inno Setup 6 not found. Installing JRSoftware.InnoSetup via winget..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup --exact --silent --accept-package-agreements --accept-source-agreements
    $iscc = Find-IsccPath
}

if (-not $iscc) {
    throw "Failed to locate ISCC.exe after installation."
}
Write-Host "Using Inno Setup Compiler: $iscc" -ForegroundColor DarkGray

Write-Host "==> [4/4] Compiling Inno Setup Installer ($issPath)..." -ForegroundColor Cyan
& $iscc $issPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC compilation failed with exit code $LASTEXITCODE"
}

$outputInstaller = Join-Path $distDir "NesiaDownloader_Setup_v3.0.0.exe"
if (Test-Path $outputInstaller) {
    # Optional Authenticode signing
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cert) {
        Set-AuthenticodeSignature -FilePath $outputInstaller -Certificate $cert | Out-Null
        Write-Host "Applied Authenticode digital signature." -ForegroundColor Green
    }

    $fileInfo = Get-Item $outputInstaller
    Write-Host ""
    Write-Host "========================================================" -ForegroundColor Green
    Write-Host "SUCCESS! Installer created:" -ForegroundColor Green
    Write-Host "  Path: $($fileInfo.FullName)" -ForegroundColor Green
    Write-Host "  Size: $([Math]::Round($fileInfo.Length / 1MB, 2)) MB" -ForegroundColor Green
    Write-Host "========================================================" -ForegroundColor Green
} else {
    throw "Installer file not found at expected location: $outputInstaller"
}
