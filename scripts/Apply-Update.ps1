param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$InstallDir,
    [Parameter(Mandatory)][int]$ParentId
)

$ErrorActionPreference = 'Stop'
$parentProcess = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
if ($parentProcess -and -not $parentProcess.WaitForExit(40000)) {
    throw 'Atoll is still running.'
}

$packageRoot = (Get-Item -LiteralPath $Package).FullName
$entryPoint = Join-Path $InstallDir 'Atoll.exe'
if (-not (Test-Path -LiteralPath (Join-Path $packageRoot 'Atoll.exe') -PathType Leaf)) {
    throw 'The update is missing Atoll.exe.'
}

$backupDir = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
$journal = [Collections.Generic.Stack[object]]::new()
$rollbackErrors = @()
[IO.Directory]::CreateDirectory($backupDir) | Out-Null

function Save-PreviousFile([string]$target) {
    $backup = $null
    if ([IO.File]::Exists($target)) {
        $backup = Join-Path $backupDir $journal.Count.ToString()
        [IO.File]::Copy($target, $backup)
    }
    $journal.Push(@{ Target = $target; Backup = $backup })
}

try {
    foreach ($file in Get-ChildItem -LiteralPath $packageRoot -File -Recurse -Force) {
        $relative = $file.FullName.Substring($packageRoot.Length + 1)
        $target = Join-Path $InstallDir $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        Save-PreviousFile $target
        [IO.File]::Copy($file.FullName, $target, $true)
    }
    if ($env:ATOLL_UPDATE_NOTES) {
        $notesPath = Join-Path $InstallDir 'pending-notes.txt'
        Save-PreviousFile $notesPath
        [IO.File]::WriteAllText($notesPath, $env:ATOLL_UPDATE_NOTES)
    }
    $launch = [Diagnostics.ProcessStartInfo]::new($entryPoint)
    $launch.WorkingDirectory = $InstallDir
    $launch.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($launch)
    $process.Dispose()
}
catch {
    $updateError = $_
    foreach ($change in $journal) {
        try {
            if ($change.Backup) {
                [IO.File]::Copy($change.Backup, $change.Target, $true)
            } elseif ([IO.File]::Exists($change.Target)) {
                [IO.File]::Delete($change.Target)
            }
        } catch {
            $rollbackErrors += $_.Exception.Message
        }
    }
    $details = @($updateError.Exception.Message) + $rollbackErrors
    [IO.File]::WriteAllLines((Join-Path $InstallDir 'update-error.txt'), [string[]]$details)
    throw $updateError
}
finally {
    if (-not $rollbackErrors) {
        foreach ($backupFile in Get-ChildItem -LiteralPath $backupDir -File) {
            [IO.File]::Delete($backupFile.FullName)
        }
        [IO.Directory]::Delete($backupDir)
    }
}
