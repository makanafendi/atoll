$ErrorActionPreference = "Stop"
$pkg = Get-AppxPackage -Name "Atoll.Desktop" -ErrorAction SilentlyContinue
if ($pkg) {
    Remove-AppxPackage -Package $pkg.PackageFullName
    Write-Host "Removed Atoll notification access." -ForegroundColor Green
} else {
    Write-Host "Atoll notification access is not registered." -ForegroundColor Yellow
}
