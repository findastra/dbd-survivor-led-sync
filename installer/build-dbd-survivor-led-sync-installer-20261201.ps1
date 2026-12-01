# Builds the one-file Windows download: the program (server\build-dbd-survivor-led-sync-20261201.ps1), then this
# installer with the program's files inside it. Run from anywhere:
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-dbd-survivor-led-sync-installer-20261201.ps1
# The download lands in build\ (git ignores it); it goes on the repo's Releases page, never into the repo.
param([string]$Out = (Join-Path $PSScriptRoot '..\build\dbd-survivor-led-sync-setup-20261201.exe'))

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'server\build-dbd-survivor-led-sync-20261201.ps1')
if ($LASTEXITCODE -ne 0) { throw 'The program did not build.' }
$app = Join-Path $root 'build\app'
$icon = Join-Path $PSScriptRoot 'dbd-survivor-led-sync-icon-20261201.ico'
$cover = Join-Path $root 'docs\images\dbd-survivor-led-sync-cover-20261201.png'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$res = @("/resource:$cover,cover.png")
foreach ($f in Get-ChildItem $app -File | Where-Object { $_.Name -ne 'iCUESDK.x64_2019.dll' }) { $res += "/resource:$($f.FullName),app/$($f.Name)" }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
& $csc /nologo /target:winexe "/out:$Out" "/win32icon:$icon" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll @res `
    (Join-Path $PSScriptRoot 'dbd-survivor-led-sync-installer-20261201.cs')
if ($LASTEXITCODE -ne 0) { throw "Installer build failed ($LASTEXITCODE)." }
"Built $Out ($([math]::Round((Get-Item $Out).Length / 1MB, 1)) MB)"
