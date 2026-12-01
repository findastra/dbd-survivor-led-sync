# Remakes the cover picture (docs\images\dbd-survivor-led-sync-cover-20261201.png) from its source page next to it,
# with Microsoft Edge's headless mode. Run from anywhere, then rebuild the installer:
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\make-dbd-survivor-led-sync-cover-20261201.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$page = Join-Path $root 'docs\images\dbd-survivor-led-sync-cover-20261201.html'
$png = Join-Path $root 'docs\images\dbd-survivor-led-sync-cover-20261201.png'
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge is not installed.' }
$profileDir = Join-Path $root 'build\edge-profile'
New-Item -ItemType Directory -Force $profileDir | Out-Null
if (Test-Path $png) { Remove-Item $png }
$url = 'file:///' + ($page -replace '\\', '/' -replace ' ', '%20' -replace "'", '%27')
Start-Process -Wait -FilePath $edge -ArgumentList @('--headless=new', "--user-data-dir=`"$profileDir`"", '--hide-scrollbars',
    '--force-device-scale-factor=1', '--window-size=1600,560', '--virtual-time-budget=2000', "--screenshot=`"$png`"", "`"$url`"")
if (-not (Test-Path $png)) { throw 'Edge wrote no picture.' }
"Made $png"
