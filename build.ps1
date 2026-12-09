# Build XboxBatteryWidget.exe with the .NET Framework C# compiler (no SDK required).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (\.NET Framework 4.x) not found.' }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$exe = Join-Path $dist 'XboxBatteryWidget.exe'
$icon = Join-Path $root 'src\app.ico'
$manifest = Join-Path $root 'src\app.manifest'

# 用数组传参，避免多行反引号续行在不同 PowerShell 版本下的解析差异（PS 7 曾把换行带进 csc 参数）。
$sources = @(
    (Join-Path $root 'src\Program.cs')
    (Join-Path $root 'src\HidGamepad.cs')
)

$arguments = @(
    '/nologo'
    '/target:winexe'
    '/platform:anycpu'
    '/optimize+'
    '/utf8output'
    "/out:$exe"
    "/win32manifest:$manifest"
    '/reference:System.dll'
    '/reference:System.Drawing.dll'
    '/reference:System.Windows.Forms.dll'
)
$arguments += $sources
if (Test-Path $icon) { $arguments += "/win32icon:$icon" }

& $csc @arguments

if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
Write-Host "built: $exe"
