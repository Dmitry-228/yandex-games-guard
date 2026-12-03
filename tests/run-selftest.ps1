# Runs the built-in self-test and copies its report next to this script.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $root 'dist\YandexGamesGuard.exe'
if (-not (Test-Path $Exe)) {
    $Exe = Join-Path $root 'src\bin\YandexGamesGuard.exe'
}
$dataDir = Join-Path $env:TEMP 'ygg-st'
$dest = Join-Path $PSScriptRoot 'selftest-report.txt'
$src = Join-Path $env:TEMP 'ygg-selftest.txt'

Remove-Item $src -Force -ErrorAction SilentlyContinue
Remove-Item $dest -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
$env:YGG_DATA_DIR = $dataDir

$proc = Start-Process -FilePath $Exe -ArgumentList '--selftest' -PassThru
if (-not $proc.WaitForExit(30000)) {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    [System.IO.File]::WriteAllText($dest, "TIMEOUT: самотест не завершился за 30 секунд", (New-Object System.Text.UTF8Encoding($false)))
    return
}

if (Test-Path $src) {
    Copy-Item $src $dest -Force
} else {
    [System.IO.File]::WriteAllText($dest, "NO REPORT FILE (exit=" + $proc.ExitCode + ")", (New-Object System.Text.UTF8Encoding($false)))
}
