param(
    [int]$Port = 47892
)

$ErrorActionPreference = "Stop"
$hooksDir = Join-Path $env:LOCALAPPDATA "Atoll\hooks"
New-Item -ItemType Directory -Force -Path $hooksDir | Out-Null
$scriptPath = Join-Path $hooksDir "atoll-claude-hook.ps1"

$hookBody = @"
param([string]`$EventName = "Hook")
`$raw = [Console]::In.ReadToEnd()
if ([string]::IsNullOrWhiteSpace(`$raw)) { `$raw = "{}" }
`$uri = "http://127.0.0.1:$Port/api/claude/hook?event=`$([Uri]::EscapeDataString(`$EventName))"
try {
    `$timeout = if (`$EventName -eq "PermissionRequest") { 120 } else { 3 }
    `$resp = Invoke-RestMethod -Uri `$uri -Method Post -ContentType "application/json" -Body `$raw -TimeoutSec `$timeout
    if (`$resp -and `$resp.hookOutput) {
        `$resp.hookOutput | ConvertTo-Json -Depth 8 -Compress
    }
} catch {
}
"@
Set-Content -Path $scriptPath -Value $hookBody -Encoding UTF8

$claudeDir = Join-Path $env:USERPROFILE ".claude"
New-Item -ItemType Directory -Force -Path $claudeDir | Out-Null
$settingsPath = Join-Path $claudeDir "settings.json"

$json = if (Test-Path $settingsPath) {
    Get-Content $settingsPath -Raw | ConvertFrom-Json -AsHashtable
} else {
    @{}
}
if (-not $json.ContainsKey("hooks") -or -not ($json["hooks"] -is [hashtable])) {
    $json["hooks"] = @{}
}

$events = @("UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "Notification", "Stop")
foreach ($ev in $events) {
    if (-not $json["hooks"].ContainsKey($ev)) {
        $json["hooks"][$ev] = @()
    }
    $existingJson = ($json["hooks"][$ev] | ConvertTo-Json -Depth 8 -Compress)
    if ($existingJson -notlike "*atoll-claude-hook*") {
        $cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$scriptPath`" -EventName $ev"
        $json["hooks"][$ev] += @{
            matcher = "*"
            hooks   = @(
                @{
                    type    = "command"
                    command = $cmd
                }
            )
        }
    }
}

$json | ConvertTo-Json -Depth 12 | Set-Content -Path $settingsPath -Encoding UTF8
Write-Host "Installed Atoll Claude Code hooks into $settingsPath" -ForegroundColor Green
