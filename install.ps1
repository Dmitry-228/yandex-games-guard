<#
.SYNOPSIS
    Устанавливает Yandex Games Guard на этот компьютер (без прав администратора).

.DESCRIPTION
    Копирует программу в профиль пользователя, настраивает автозапуск при входе
    в Windows и запускает сторож. Всё живёт в HKCU / профиле пользователя,
    поэтому права администратора не нужны.

.PARAMETER InstallDir
    Куда установить. По умолчанию %LOCALAPPDATA%\YandexGamesGuard\App

.PARAMETER NoAutostart
    Не включать автозапуск при входе в Windows.

.PARAMETER Uninstall
    Удалить программу, автозапуск и данные.

.EXAMPLE
    .\install.ps1

.EXAMPLE
    .\install.ps1 -NoAutostart
#>
[CmdletBinding()]
param(
    [string]$InstallDir = '',
    [switch]$NoAutostart,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

# $PSScriptRoot is not available in parameter defaults, so resolve it here.
$root = $PSScriptRoot
if ([string]::IsNullOrEmpty($root)) {
    $root = Split-Path -Parent $MyInvocation.MyCommand.Definition
}
if ([string]::IsNullOrEmpty($InstallDir)) {
    $InstallDir = Join-Path $env:LOCALAPPDATA 'YandexGamesGuard\App'
}

$exeName = 'YandexGamesGuard.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'YandexGamesGuard'
$startupLink = Join-Path ([Environment]::GetFolderPath('Startup')) 'Yandex Games Guard.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-Guard {
    Get-Process -Name 'YandexGamesGuard' -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "  останавливаю процесс $($_.Id)..." -ForegroundColor DarkGray
        Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Milliseconds 600
}

# ---------------------------------------------------------------- uninstall
if ($Uninstall) {
    Write-Host 'Удаление Yandex Games Guard...' -ForegroundColor Cyan

    Stop-Guard

    if (Test-Path $startupLink) {
        Remove-Item $startupLink -Force
        Write-Host '  автозапуск (папка «Автозагрузка») убран' -ForegroundColor DarkGray
    }

    if (Test-Path $runKey) {
        $value = Get-ItemProperty -Path $runKey -Name 'YandexGamesGuard' -ErrorAction SilentlyContinue
        if ($null -ne $value) {
            Remove-ItemProperty -Path $runKey -Name 'YandexGamesGuard' -Force
            Write-Host '  автозапуск (реестр) убран' -ForegroundColor DarkGray
        }
    }

    if (Test-Path $InstallDir) {
        Remove-Item $InstallDir -Recurse -Force
        Write-Host "  программа удалена: $InstallDir" -ForegroundColor DarkGray
    }

    Write-Host ''
    Write-Host "Данные и журнал оставлены здесь: $dataDir" -ForegroundColor Yellow
    Write-Host 'Удалите эту папку вручную, если она больше не нужна.' -ForegroundColor Gray
    return
}

# ---------------------------------------------------------------- install
Write-Host 'Установка Yandex Games Guard' -ForegroundColor Cyan
Write-Host ''

$source = Join-Path $root "dist\$exeName"
if (-not (Test-Path $source)) {
    $source = Join-Path $root "src\bin\$exeName"
}
if (-not (Test-Path $source)) {
    throw "Не найден $exeName. Сначала запустите .\build.ps1"
}

Stop-Guard

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
$target = Join-Path $InstallDir $exeName
Copy-Item $source $target -Force
Write-Host "  программа установлена: $target" -ForegroundColor DarkGray

# Автозапуск: ярлык в папке «Автозагрузка», с откатом на реестр HKCU.
if (-not $NoAutostart) {
    $linked = $false
    try {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($startupLink)
        $shortcut.TargetPath = $target
        $shortcut.Arguments = '--tray'
        $shortcut.WorkingDirectory = $InstallDir
        $shortcut.Description = 'Yandex Games Guard'
        $shortcut.WindowStyle = 7
        $shortcut.Save()
        $linked = Test-Path $startupLink
        if ($linked) {
            Write-Host '  автозапуск включён (папка «Автозагрузка»)' -ForegroundColor DarkGray
        }
    } catch {
        $linked = $false
    }

    if (-not $linked) {
        New-Item -Path $runKey -Force | Out-Null
        Set-ItemProperty -Path $runKey -Name 'YandexGamesGuard' -Value "`"$target`" --tray"
        Write-Host '  автозапуск включён (реестр HKCU)' -ForegroundColor DarkGray
    }
}

# Первый запуск: создаём настройки и открываем панель.
Write-Host '  запускаю сторож...' -ForegroundColor DarkGray
Start-Process -FilePath $target | Out-Null
Start-Sleep -Seconds 3

$settingsFile = Join-Path $dataDir 'settings.ini'
if (Test-Path $settingsFile) {
    Write-Host "  настройки: $settingsFile" -ForegroundColor DarkGray
}

Write-Host ''
Write-Host 'Готово.' -ForegroundColor Green
Write-Host ''
Write-Host 'Что дальше:' -ForegroundColor Cyan
Write-Host '  1. В открывшемся окне проверьте PIN (по умолчанию 1234) и текст сообщения.'
Write-Host '  2. Нажмите «Проверить блокировку» — убедитесь, что сирена слышна.'
Write-Host '  3. Закройте окно: сторож останется работать в трее рядом с часами.'
Write-Host ''
Write-Host 'Снять блокировку: Ctrl+Alt+Shift+U и PIN.' -ForegroundColor Yellow
Write-Host "Журнал: $(Join-Path $dataDir 'guard.log')" -ForegroundColor Gray
