<#
.SYNOPSIS
    Собирает YandexGamesGuard.exe из исходников.

.DESCRIPTION
    Использует компилятор C#, который уже входит в Windows (.NET Framework 4.x),
    поэтому ничего устанавливать не нужно. Результат: программа и установщик в dist.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'

# $PSScriptRoot is not available in parameter defaults, so resolve it here.
$root = $PSScriptRoot
if ([string]::IsNullOrEmpty($root)) {
    $root = Split-Path -Parent $MyInvocation.MyCommand.Definition
}
if ([string]::IsNullOrEmpty($OutputDir)) {
    $OutputDir = Join-Path $root 'dist'
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    throw 'Не найден компилятор C# (.NET Framework 4.x). Установите .NET Framework 4.8.'
}

$srcDir = Join-Path $root 'src'
$sources = Get-ChildItem -Path $srcDir -Filter '*.cs' | Sort-Object Name
if ($sources.Count -eq 0) {
    throw "В папке $srcDir нет исходников."
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$exe = Join-Path $OutputDir 'YandexGamesGuard.exe'

Write-Host "Сборка $($sources.Count) файлов..." -ForegroundColor Cyan

$arguments = @(
    '/nologo'
    '/target:winexe'
    '/optimize+'
    "/out:$exe"
    '/r:System.dll'
    '/r:System.Core.dll'
    '/r:System.Drawing.dll'
    '/r:System.Windows.Forms.dll'
    '/r:Microsoft.CSharp.dll'
) + ($sources | ForEach-Object { $_.FullName })

$output = & $csc $arguments 2>&1
$code = $LASTEXITCODE

# CS0649: поля, которые заполняются только извне — ожидаемо и безвредно.
$warnings = @($output | Where-Object { $_ -match 'warning' -and $_ -notmatch 'CS0649' })
$errors = @($output | Where-Object { $_ -match 'error' })

foreach ($line in $errors) { Write-Host $line -ForegroundColor Red }
foreach ($line in $warnings) { Write-Host $line -ForegroundColor Yellow }

if ($code -ne 0 -or -not (Test-Path $exe)) {
    throw "Сборка не удалась (код $code)."
}

$size = [math]::Round((Get-Item $exe).Length / 1KB, 1)
Write-Host "Готово: $exe ($size КБ)" -ForegroundColor Green

$setup = Join-Path $OutputDir 'YandexGamesGuardSetup.exe'
$setupArguments = @(
    '/nologo'
    '/target:winexe'
    '/optimize+'
    "/out:$setup"
    "/resource:$exe,YandexGamesGuard.exe"
    '/r:System.Windows.Forms.dll'
    '/r:Microsoft.CSharp.dll'
    (Join-Path $root 'setup\Setup.cs')
    (Join-Path $srcDir 'StartupInstaller.cs')
    (Join-Path $srcDir 'Settings.cs')
)
& $csc $setupArguments
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $setup)) {
    throw 'Сборка установщика не удалась.'
}
Write-Host "Готово: $setup" -ForegroundColor Green
Write-Host ''
Write-Host 'Для установки откройте YandexGamesGuardSetup.exe.' -ForegroundColor Gray
