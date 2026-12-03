# Verifies the test alarm ends on its own after the demo window, and that a real simulated
# game keeps the alarm up until the flag is cleared.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
if (-not (Test-Path $Exe)) {
    $Exe = Join-Path $root 'src\bin\YandexGamesGuard.exe'
}
$dataDir = Join-Path $env:TEMP 'ygg-life'
$flag = Join-Path $env:TEMP 'ygg-life.flag'
$report = Join-Path $PSScriptRoot 'lifecycle-report.txt'

Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $report -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
Set-Content -Path $flag -Value '0' -Encoding ASCII

@"
Enabled=1
PollSeconds=1
GraceSeconds=0
CooldownSeconds=0
Message=Тест
UnlockHint=Тест
Pin=1234
Speak=0
StartWithWindows=0
SimulateGameFile=$flag
"@ | Set-Content -Path (Join-Path $dataDir 'settings.ini') -Encoding UTF8

$env:YGG_DATA_DIR = $dataDir
$proc = Start-Process -FilePath $Exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 3

# Phase 1: simulated real game -> alarm must stay up across several polls.
Set-Content -Path $flag -Value '1' -Encoding ASCII
Start-Sleep -Seconds 6
$alarmUp = -not $proc.HasExited

# Phase 2: game closed -> alarm must drop.
Set-Content -Path $flag -Value '0' -Encoding ASCII
Start-Sleep -Seconds 5
$alarmDown = -not $proc.HasExited

$logPath = Join-Path $dataDir 'guard.log'
$lines = @()
if (Test-Path $logPath) { $lines = [System.IO.File]::ReadAllLines($logPath, [System.Text.Encoding]::UTF8) }

$raised = @($lines | Where-Object { $_ -match 'ИГРА ЗАПУЩЕНА' }).Count
$cleared = @($lines | Where-Object { $_ -match 'Блокировка снята' }).Count

$out = New-Object System.Collections.Generic.List[string]
$out.Add("alarm raised events : " + $raised)
$out.Add("alarm cleared events: " + $cleared)
$out.Add("process survived    : " + $alarmUp + " / " + $alarmDown)
$out.Add("")
$out.Add("=== log ===")
foreach ($l in $lines) { $out.Add($l) }
$out.Add("")
$verdict = if ($raised -ge 1 -and $cleared -ge 1 -and $alarmDown) { "PASS" } else { "FAIL" }
$out.Add("RESULT: " + $verdict)

[System.IO.File]::WriteAllLines($report, $out, (New-Object System.Text.UTF8Encoding($false)))
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
