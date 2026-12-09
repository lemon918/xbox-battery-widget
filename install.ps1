# Install XboxBatteryWidget into %LOCALAPPDATA%, enable auto-start, then launch it.
# ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
param(
    [switch]$NoAutostart
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

& (Join-Path $root 'build.ps1')

$target = Join-Path $env:LOCALAPPDATA 'XboxBatteryWidget'
New-Item -ItemType Directory -Force -Path $target | Out-Null

Get-Process XboxBatteryWidget -ErrorAction SilentlyContinue | Stop-Process -Force
$deadline = (Get-Date).AddSeconds(6)
while ((Get-Process XboxBatteryWidget -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 200
}

$exe = Join-Path $target 'XboxBatteryWidget.exe'
Copy-Item (Join-Path $root 'dist\XboxBatteryWidget.exe') $exe -Force

if ($NoAutostart) {
    & $exe --set-startup off
    $autoStart = 'disabled'
} else {
    & $exe --set-startup on
    Start-Sleep -Milliseconds 200
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $value = (Get-ItemProperty -Path $runKey -Name 'XboxBatteryWidget' -ErrorAction SilentlyContinue).'XboxBatteryWidget'
    if (-not $value) { throw 'failed to register auto-start' }
    $autoStart = $value
}

Start-Process -FilePath $exe
Start-Sleep -Seconds 1

$p = Get-Process XboxBatteryWidget -ErrorAction SilentlyContinue
if ($null -eq $p) { throw 'the widget did not start' }

& (Join-Path $root 'make-shortcut.ps1')

Write-Host ("installed : " + $exe)
Write-Host ("running   : pid " + (($p | Select-Object -First 1).Id))
Write-Host ("auto-start: " + $autoStart)
Write-Host ''
Write-Host 'Right-click the widget for settings; run uninstall.ps1 to remove it.'
