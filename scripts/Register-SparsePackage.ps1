param(
    [string]$ExternalLocation = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
if (Test-Path (Join-Path $PSScriptRoot "AppxManifest.xml")) {
    $ManifestDir = $PSScriptRoot
} else {
    $ManifestDir = Join-Path $RepoRoot "packaging\sparse"
}
$ManifestPath = Join-Path $ManifestDir "AppxManifest.xml"

if ([string]::IsNullOrWhiteSpace($ExternalLocation)) {
    $beside = Split-Path -Parent $ManifestDir
    $distCandidate = Join-Path $RepoRoot "dist\Atoll"
    $binCandidate = Join-Path $RepoRoot "src\Atoll\bin\Release\net9.0-windows10.0.19041.0"
    if (Test-Path (Join-Path $beside "Atoll.exe")) {
        $ExternalLocation = $beside
    } elseif (Test-Path (Join-Path $distCandidate "Atoll.exe")) {
        $ExternalLocation = $distCandidate
    } elseif (Test-Path (Join-Path $binCandidate "Atoll.exe")) {
        $ExternalLocation = $binCandidate
    } else {
        throw "Atoll.exe not found. Run scripts\Build-Release.ps1 first."
    }
}

$assetsDir = Join-Path $ManifestDir "Assets"
New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($spec in @(
    @{ Name = "StoreLogo.png"; Size = 50 },
    @{ Name = "Square44x44Logo.png"; Size = 44 },
    @{ Name = "Square150x150Logo.png"; Size = 150 }
)) {
    $target = Join-Path $assetsDir $spec.Name
    if (-not (Test-Path $target)) {
        $bmp = New-Object System.Drawing.Bitmap($spec.Size, $spec.Size)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::FromArgb(255, 8, 8, 10))
        $s = $spec.Size
        $cx = $s / 2.0
        $cy = $s / 2.0
        $outer = $s * 0.30
        $inner = $s * 0.14
        $ring = New-Object System.Drawing.Drawing2D.GraphicsPath([System.Drawing.Drawing2D.FillMode]::Alternate)
        $ring.AddEllipse([float]($cx - $outer), [float]($cy - $outer), [float]($outer * 2), [float]($outer * 2))
        $ring.AddEllipse([float]($cx - $inner), [float]($cy - $inner), [float]($inner * 2), [float]($inner * 2))
        $brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $g.FillPath($brush, $ring)
        $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
        $brush.Dispose(); $ring.Dispose(); $g.Dispose(); $bmp.Dispose()
    }
}

$existing = @(Get-AppxPackage -Name "Atoll.Desktop" -ErrorAction SilentlyContinue)
foreach ($pkg in $existing) {
    Write-Host "Removing the previously registered notification package."
    Remove-AppxPackage -Package $pkg.PackageFullName
}

Write-Host "Registering Atoll notifications for: $ExternalLocation" -ForegroundColor Cyan
Add-AppxPackage -Register $ManifestPath -ExternalLocation $ExternalLocation
Write-Host ""
Write-Host "Done. Restart Atoll and allow notification access when Windows asks." -ForegroundColor Green
