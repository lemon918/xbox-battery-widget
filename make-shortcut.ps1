# Creates a desktop shortcut that temporarily unlocks the widget for moving / settings.
# Saved with BOM so Windows PowerShell reads the Chinese literals correctly.
$ErrorActionPreference = 'Stop'
$exe = Join-Path $env:LOCALAPPDATA 'XboxBatteryWidget\XboxBatteryWidget.exe'
if (-not (Test-Path $exe)) { throw "widget not installed: $exe" }

$desktop = [Environment]::GetFolderPath('Desktop')
$lnk = Join-Path $desktop 'Xbox 手柄电量 - 调整位置.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($lnk)
$shortcut.TargetPath = $exe
$shortcut.Arguments = '--unlock'
$shortcut.WorkingDirectory = Split-Path $exe
$shortcut.IconLocation = "$exe,0"
$shortcut.Description = '按住 30 秒鼠标穿透：可拖动卡片或右键设置'
$shortcut.Save()
Write-Host ("shortcut : " + $lnk)