$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ExePath = Join-Path $RepoRoot "dist\Atoll\Atoll.exe"
if (-not (Test-Path $ExePath)) {
    throw "Atoll.exe not found at $ExePath. Run scripts\Build-Release.ps1 first."
}

$WorkDir = Split-Path -Parent $ExePath
$wsh = New-Object -ComObject WScript.Shell

$targets = @(
    (Join-Path ([Environment]::GetFolderPath("Desktop")) "Atoll.lnk"),
    (Join-Path ([Environment]::GetFolderPath("Programs")) "Atoll.lnk")
)

foreach ($lnkPath in $targets) {
    $sc = $wsh.CreateShortcut($lnkPath)
    $sc.TargetPath = $ExePath
    $sc.WorkingDirectory = $WorkDir
    $sc.Description = "Atoll"
    $sc.Save()
    Write-Host "Created shortcut: $lnkPath" -ForegroundColor Green
}
