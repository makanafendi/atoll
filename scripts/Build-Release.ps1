$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot "src\Atoll\Atoll.csproj"
$OutDir = Join-Path $RepoRoot "dist\Atoll"
$ZipPath = Join-Path $RepoRoot "dist\Atoll-win-x64.zip"

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnetExe = if ($dotnet) {
    $dotnet.Source
} else {
    @(
        (Join-Path $env:ProgramFiles "dotnet\dotnet.exe"),
        (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe")
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $dotnetExe -or -not (Test-Path $dotnetExe)) {
    throw "dotnet SDK not found. Install .NET 9 SDK first."
}

if (Test-Path $OutDir) {
    Remove-Item $OutDir -Recurse -Force
}

Write-Host "Building Atoll (Release, self-contained win-x64)..." -ForegroundColor Cyan
& $dotnetExe publish $ProjPath -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $OutDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host ""
Write-Host "Built Atoll at: $(Join-Path $OutDir 'Atoll.exe')" -ForegroundColor Green

if (Test-Path $ZipPath) {
    Remove-Item $ZipPath -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $OutDir,
    $ZipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)
Write-Host "Built portable ZIP at: $ZipPath" -ForegroundColor Green

$isccCandidates = @(
    (Join-Path $RepoRoot "tools\innosetup\ISCC.exe"),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup 6 was not found. Install it from https://jrsoftware.org/isdl.php and run this script again."
}

$version = ([regex]::Match((Get-Content -Raw $ProjPath), '<Version>([^<]+)</Version>')).Groups[1].Value
if ([string]::IsNullOrWhiteSpace($version)) { throw "Missing release version in $ProjPath." }
$iss = Join-Path $RepoRoot "packaging\Atoll.iss"
Write-Host "Building Atoll Setup..." -ForegroundColor Cyan
& $iscc "/DAppVersion=$version" $iss
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built setup at: $(Join-Path $RepoRoot 'dist\Atoll-Setup.exe')" -ForegroundColor Green
