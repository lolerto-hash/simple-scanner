# Установка «Сканера» для текущего пользователя (права администратора не нужны).
#   install.ps1              — установить и добавить в меню «Пуск»
#   install.ps1 -Desktop     — ещё и ярлык на рабочем столе
#   install.ps1 -Uninstall   — удалить
param([switch]$Desktop, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$AppName   = 'Сканер'
$Id        = 'SimpleScanner'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$Id"
$Exe       = Join-Path $InstallDir 'Scanner.exe'
$StartLnk  = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
$DeskLnk   = Join-Path ([Environment]::GetFolderPath('Desktop')) "$AppName.lnk"
$UninstKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$Id"

function New-Shortcut($path) {
    $sh = New-Object -ComObject WScript.Shell
    $l = $sh.CreateShortcut($path)
    $l.TargetPath = $Exe
    $l.WorkingDirectory = $InstallDir
    $l.IconLocation = "$Exe,0"
    $l.Description = 'Сканирование документов с принтера'
    $l.Save()
}

if ($Uninstall) {
    Get-Process Scanner -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
    Remove-Item $StartLnk, $DeskLnk -Force -ErrorAction SilentlyContinue
    Remove-Item $UninstKey -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "$AppName удалён. Отсканированные файлы в «Документы\Сканы» не тронуты."
    return
}

$src = Join-Path $PSScriptRoot 'Scanner.exe'
if (-not (Test-Path $src)) { throw "Рядом с установщиком нет файла Scanner.exe" }

if (Get-Process Scanner -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }) {
    throw "Сначала закройте программу «$AppName», затем запустите установку снова."
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item $src $Exe -Force
Copy-Item $PSCommandPath (Join-Path $InstallDir 'install.ps1') -Force

New-Shortcut $StartLnk
if ($Desktop) { New-Shortcut $DeskLnk }

# Запись в «Параметры → Приложения», чтобы программу можно было удалить обычным способом
New-Item -Path $UninstKey -Force | Out-Null
$props = @{
    DisplayName     = $AppName
    DisplayIcon     = "$Exe,0"
    DisplayVersion  = '1.1'
    Publisher       = 'simple-scanner'
    InstallLocation = $InstallDir
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\install.ps1`" -Uninstall"
}
foreach ($k in $props.Keys) { New-ItemProperty -Path $UninstKey -Name $k -Value $props[$k] -PropertyType String -Force | Out-Null }
New-ItemProperty -Path $UninstKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $UninstKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null

Write-Host "Готово! «$AppName» установлен."
Write-Host "Нажмите клавишу Win и начните вводить «$AppName»."
