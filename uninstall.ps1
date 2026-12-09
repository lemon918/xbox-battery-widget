# Stop the widget, remove auto-start and installed files.
# ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
$ErrorActionPreference = 'Continue'

function Wait-Exit {
    $deadline = (Get-Date).AddSeconds(6)
    while ((Get-Process XboxBatteryWidget -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
}

Get-Process XboxBatteryWidget -ErrorAction SilentlyContinue | Stop-Process -Force
Wait-Exit

$installed = Join-Path $env:LOCALAPPDATA 'XboxBatteryWidget\XboxBatteryWidget.exe'
if (Test-Path $installed) { & $installed --set-startup off }
Wait-Exit

$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Test-Path $runKey) { Remove-ItemProperty -Path $runKey -Name 'XboxBatteryWidget' -ErrorAction SilentlyContinue }

# Remove desktop shortcuts that point at the widget (any name).
try {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $shell = New-Object -ComObject WScript.Shell
    Get-ChildItem (Join-Path $desktop '*.lnk') -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $target = $shell.CreateShortcut($_.FullName).TargetPath
            if ($target -and $target -like '*XboxBatteryWidget*') { Remove-Item $_.FullName -Force -ErrorAction SilentlyContinue }
        } catch { }
    }
} catch { }

$target = Join-Path $env:LOCALAPPDATA 'XboxBatteryWidget'
for ($i = 0; $i -lt 10 -and (Test-Path $target); $i++) {
    Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
    if (-not (Test-Path $target)) { break }
    Start-Sleep -Milliseconds 300
}

$settings = Join-Path (Join-Path $env:APPDATA 'XboxBatteryWidget') 'settings.ini'
if (Test-Path $settings) { Remove-Item $settings -Force -ErrorAction SilentlyContinue }

if (Test-Path $target) { Write-Host "warning: could not delete $target" }
Write-Host 'uninstalled.'
