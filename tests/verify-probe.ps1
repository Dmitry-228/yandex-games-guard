# Investigates whether the "verify" button receives spurious clicks during an alarm.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
$dataDir = Join-Path $env:TEMP 'ygg-verify-probe'
$flag = Join-Path $env:TEMP 'ygg-verify-probe.flag'
$report = Join-Path $PSScriptRoot 'verify-probe-report.txt'

Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
Set-Content -Path $flag -Value '1' -Encoding ASCII

@"
Enabled=1
PollSeconds=2
GraceSeconds=0
CooldownSeconds=0
Message=Тест
UnlockHint=Тест
Pin=1234
Speak=0
StartWithWindows=0
SimulateGameFile=$flag
"@ | Set-Content -Path (Join-Path $dataDir 'settings.ini') -Encoding UTF8

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class Cur {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  public static string Get() { POINT p; GetCursorPos(out p); return p.X + "," + p.Y; }
}
'@ -ErrorAction SilentlyContinue

$env:YGG_DATA_DIR = $dataDir
$proc = Start-Process -FilePath $Exe -ArgumentList '--tray' -PassThru

$lines = New-Object System.Collections.Generic.List[string]
for ($i = 1; $i -le 10; $i++) {
    Start-Sleep -Seconds 1
    $lines.Add("t+" + $i + "s  cursor=" + [Cur]::Get())
}

$logPath = Join-Path $dataDir 'guard.log'
$lines.Add("")
$lines.Add("=== log ===")
if (Test-Path $logPath) { foreach ($l in [System.IO.File]::ReadAllLines($logPath, [System.Text.Encoding]::UTF8)) { $lines.Add($l) } }

[System.IO.File]::WriteAllLines($report, $lines, (New-Object System.Text.UTF8Encoding($false)))
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
