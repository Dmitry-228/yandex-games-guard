# Captures a fresh screenshot of the alarm screen from the final build and reports geometry.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
if (-not (Test-Path $Exe)) { $Exe = Join-Path $root 'src\bin\YandexGamesGuard.exe' }

$dataDir = Join-Path $env:TEMP 'ygg-doc-shot'
$flag = Join-Path $env:TEMP 'ygg-doc-shot.flag'
$shot = Join-Path $root 'docs\overlay.png'
$report = Join-Path $PSScriptRoot 'shot-report.txt'

Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path $shot) -Force | Out-Null
Set-Content -Path $flag -Value '1' -Encoding ASCII

@"
Enabled=1
PollSeconds=2
GraceSeconds=0
CooldownSeconds=0
Message=Игры в Яндекс Играх на этом ноутбуке запрещены.
UnlockHint=Родитель: Ctrl+Alt+Shift+U, затем PIN
Pin=1234
Speak=0
StartWithWindows=0
SimulateGameFile=$flag
"@ | Set-Content -Path (Join-Path $dataDir 'settings.ini') -Encoding UTF8

$env:YGG_DATA_DIR = $dataDir
$proc = Start-Process -FilePath $Exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 6

Add-Type -TypeDefinition @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public class Gdump {
  public delegate bool EP(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EP cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EP cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public static List<string> All(uint target) {
    var r = new List<string>();
    EnumWindows((h,l) => {
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid != target || !IsWindowVisible(h)) return true;
      RECT rc; GetWindowRect(h, out rc);
      var t = new StringBuilder(256); GetWindowText(h, t, 256);
      r.Add("TOP  (" + rc.L + "," + rc.T + ") - (" + rc.R + "," + rc.B + ")  [" + t + "]");
      EnumChildWindows(h, (c,l2) => {
        if (!IsWindowVisible(c)) return true;
        RECT cr; GetWindowRect(c, out cr);
        var ct = new StringBuilder(256); GetWindowText(c, ct, 256);
        r.Add("   BUTTON (" + cr.L + "," + cr.T + ") - (" + cr.R + "," + cr.B + ")  [" + ct + "]");
        return true;
      }, IntPtr.Zero);
      return true;
    }, IntPtr.Zero);
    return r;
  }
}
'@ -ErrorAction SilentlyContinue

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($screen.X, $screen.Y, 0, 0, (New-Object System.Drawing.Size $screen.Width, $screen.Height))
$g.Dispose()
$bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("screenshot: $shot")
$lines.Add("primary screen: $($screen.Width)x$($screen.Height)")
$lines.Add("")
$lines.Add("=== windows ===")
foreach ($w in [Gdump]::All([uint32]$proc.Id)) { $lines.Add($w) }
$lines.Add("")
$lines.Add("=== log ===")
$logPath = Join-Path $dataDir 'guard.log'
if (Test-Path $logPath) { foreach ($l in [System.IO.File]::ReadAllLines($logPath, [System.Text.Encoding]::UTF8)) { $lines.Add($l) } }

[System.IO.File]::WriteAllLines($report, $lines, (New-Object System.Text.UTF8Encoding($false)))

if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
