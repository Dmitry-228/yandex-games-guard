# Regression test for the other direction: a FRESH game visit (written after the running
# browser started, duration = 0) must raise the alarm even when no title matches.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
if (-not (Test-Path $Exe)) { $Exe = Join-Path $root 'src\bin\YandexGamesGuard.exe' }

$dataDir = Join-Path $env:TEMP 'ygg-fresh'
$fakeHome = Join-Path $env:TEMP 'ygg-fresh-home'
$ud = Join-Path $fakeHome 'AppData\Local\Yandex\YandexBrowser\User Data\Default'
$hist = Join-Path $ud 'History'
$report = Join-Path $PSScriptRoot 'fresh-report.txt'

Remove-Item $dataDir, $fakeHome -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $ud -Force | Out-Null
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices;
public class SqFr {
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

[bool]$made = $false

function Add-FreshGameVisit {
    param([string]$Path)
    $now = [long](([DateTime]::UtcNow - [datetime]'1601-01-01').TotalMilliseconds * 1000)
    if (-not $made) {
        [SqFr]::Run($Path, @(
          "CREATE TABLE urls(id INTEGER PRIMARY KEY, url LONGVARCHAR, title LONGVARCHAR, visit_count INTEGER DEFAULT 0, typed_count INTEGER DEFAULT 0, last_visit_time INTEGER NOT NULL, hidden INTEGER DEFAULT 0)",
          "CREATE TABLE visits(id INTEGER PRIMARY KEY, url INTEGER NOT NULL, visit_time INTEGER NOT NULL, from_visit INTEGER, external_referrer_url TEXT, transition INTEGER DEFAULT 0, segment_id INTEGER, visit_duration INTEGER NOT NULL DEFAULT 0)"
        ))
        $script:made = $true
    }
    [SqFr]::Run($Path, @(
      "INSERT INTO urls(id,url,title,visit_count,last_visit_time) VALUES (1,'https://yandex.ru/games/app/999','Игра',1,$now)",
      "INSERT INTO visits(id,url,visit_time,visit_duration) VALUES (1,1,$now,0)"
    ))
}

# Empty history first: nothing should trigger.
[SqFr]::Run($hist, @(
  "CREATE TABLE urls(id INTEGER PRIMARY KEY, url LONGVARCHAR, title LONGVARCHAR, visit_count INTEGER DEFAULT 0, typed_count INTEGER DEFAULT 0, last_visit_time INTEGER NOT NULL, hidden INTEGER DEFAULT 0)",
  "CREATE TABLE visits(id INTEGER PRIMARY KEY, url INTEGER NOT NULL, visit_time INTEGER NOT NULL, from_visit INTEGER, external_referrer_url TEXT, transition INTEGER DEFAULT 0, segment_id INTEGER, visit_duration INTEGER NOT NULL DEFAULT 0)"
))
$made = $true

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
Start-Sleep -Seconds 4

# Now a fresh visit appears, as if the child just opened a game.
Add-FreshGameVisit -Path $hist
Start-Sleep -Seconds 6

$logPath = Join-Path $dataDir 'guard.log'
$lines = @()
if (Test-Path $logPath) { $lines = [System.IO.File]::ReadAllLines($logPath, [System.Text.Encoding]::UTF8) }
$alarms = @($lines | Where-Object { $_ -match 'ИГРА ЗАПУЩЕНА' })

$out = New-Object System.Collections.Generic.List[string]
$out.Add("Свежая запись игры (duration=0, только что, браузер уже запущен)")
$out.Add("")
$out.Add("Тревог: " + $alarms.Count)
$out.Add("")
$out.Add("=== log ===")
foreach ($l in $lines) { $out.Add($l) }
$out.Add("")
$verdict = if ($alarms.Count -ge 1) { "PASS — свежая игра замечена" } else { "FAIL — свежая игра пропущена" }
$out.Add("RESULT: " + $verdict)

[System.IO.File]::WriteAllLines($report, $out, (New-Object System.Text.UTF8Encoding($false)))
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
