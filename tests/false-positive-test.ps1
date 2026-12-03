# Regression test for the false positive: an OLD history row for a game page (with
# visit_duration = 0, as Chromium leaves behind after a crash) must NOT raise the alarm
# when no game is actually open on screen.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
if (-not (Test-Path $Exe)) { $Exe = Join-Path $root 'src\bin\YandexGamesGuard.exe' }

$dataDir = Join-Path $env:TEMP 'ygg-falsepos'
$fakeHome = Join-Path $env:TEMP 'ygg-falsepos-home'
$ud = Join-Path $fakeHome 'AppData\Local\Yandex\YandexBrowser\User Data\Default'
$hist = Join-Path $ud 'History'
$report = Join-Path $PSScriptRoot 'falsepos-report.txt'

Remove-Item $dataDir, $fakeHome -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $ud -Force | Out-Null
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices;
public class SqFP {
  [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] public static extern int sqlite3_open_v2(byte[] f, out IntPtr db, int flags, IntPtr vfs);
  [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr tail);
  [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] public static extern int sqlite3_step(IntPtr st);
  [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] public static extern int sqlite3_finalize(IntPtr st);
  [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] public static extern int sqlite3_close(IntPtr db);
  public static void Run(string path, string[] sts) {
    IntPtr db; sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"), out db, 6, IntPtr.Zero);
    foreach (string s in sts) {
      IntPtr st; int rc = sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(s+"\0"), -1, out st, IntPtr.Zero);
      if (rc != 0) throw new Exception("prepare failed rc=" + rc + " for " + s);
      while (sqlite3_step(st) == 100) { }
      sqlite3_finalize(st);
    }
    sqlite3_close(db);
  }
}
'@ -ErrorAction SilentlyContinue

# A game visit from two days ago that never got its duration filled in — exactly the row
# shape that caused the false alarm.
$twoDaysAgo = [long](([DateTime]::UtcNow.AddDays(-2) - [datetime]'1601-01-01').TotalMilliseconds * 1000)

[SqFP]::Run($hist, @(
  "CREATE TABLE urls(id INTEGER PRIMARY KEY, url LONGVARCHAR, title LONGVARCHAR, visit_count INTEGER DEFAULT 0, typed_count INTEGER DEFAULT 0, last_visit_time INTEGER NOT NULL, hidden INTEGER DEFAULT 0)",
  "CREATE TABLE visits(id INTEGER PRIMARY KEY, url INTEGER NOT NULL, visit_time INTEGER NOT NULL, from_visit INTEGER, external_referrer_url TEXT, transition INTEGER DEFAULT 0, segment_id INTEGER, visit_duration INTEGER NOT NULL DEFAULT 0)",
  "INSERT INTO urls(id,url,title,visit_count,last_visit_time) VALUES (1,'https://yandex.ru/games/app/216000','Три в ряд — Яндекс Игры',1,$twoDaysAgo)",
  "INSERT INTO visits(id,url,visit_time,visit_duration) VALUES (1,1,$twoDaysAgo,0)"
))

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
ExtraProfileRoots=$fakeHome
"@ | Set-Content -Path (Join-Path $dataDir 'settings.ini') -Encoding UTF8

$env:YGG_DATA_DIR = $dataDir
$proc = Start-Process -FilePath $Exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 10

$logPath = Join-Path $dataDir 'guard.log'
$lines = @()
if (Test-Path $logPath) { $lines = [System.IO.File]::ReadAllLines($logPath, [System.Text.Encoding]::UTF8) }
$alarms = @($lines | Where-Object { $_ -match 'ИГРА ЗАПУЩЕНА' })

$out = New-Object System.Collections.Generic.List[string]
$out.Add("Старая запись игры в истории (duration=0, два дня назад)")
$out.Add("Окон с игрой на экране: нет")
$out.Add("")
$out.Add("Ложных тревог: " + $alarms.Count)
$out.Add("")
$out.Add("=== log ===")
foreach ($l in $lines) { $out.Add($l) }
$out.Add("")
$verdict = if ($alarms.Count -eq 0) { "PASS — ложной тревоги нет" } else { "FAIL — тревога поднялась без игры" }
$out.Add("RESULT: " + $verdict)

[System.IO.File]::WriteAllLines($report, $out, (New-Object System.Text.UTF8Encoding($false)))
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
