# Builds DBD Survivor LED Sync with Windows' own .NET Framework compiler and Windows' own Bluetooth and text recognition
# files: nothing to install. Run from anywhere:
#   powershell -NoProfile -ExecutionPolicy Bypass -File server\build-dbd-survivor-led-sync-20261201.ps1
# The program goes to build\app in the repo (git ignores it) with its page and two data files next to it. The installer
# (installer\build-dbd-survivor-led-sync-installer-20261201.ps1) packs that folder into one download.
# Corsair: if Corsair's iCUE SDK (iCUESDK.x64_2019.dll, from Corsair's iCUE SDK download) sits next to this script or in
# the output folder, Corsair lights work; it is Corsair's file and is never part of this repo.
param([string]$Out = (Join-Path $PSScriptRoot '..\build\app\dbd-survivor-led-sync.exe'))

$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$facades = Get-ChildItem "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.*\Facades" -Directory -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1
if (-not $facades) { throw 'No .NET Framework 4.x reference facades (Visual Studio Build Tools or the .NET Framework 4.8 Developer Pack put them in Reference Assemblies).' }
$source = Join-Path $PSScriptRoot 'dbd-survivor-led-sync-server-20261201.cs'
$hits = Join-Path $PSScriptRoot 'dbd-survivor-led-sync-hits-20261201.cs'
$dir = Split-Path $Out
New-Item -ItemType Directory -Force $dir | Out-Null
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& $csc /nologo /nowarn:1701 /target:winexe "/out:$Out" "/win32icon:$(Join-Path $PSScriptRoot '..\installer\dbd-survivor-led-sync-icon-20261201.ico')" /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/r:$fw\System.Runtime.WindowsRuntime.dll" `
    "/r:$($facades.FullName)\System.Runtime.dll" "/r:$($facades.FullName)\System.Threading.Tasks.dll" `
    "/r:$($facades.FullName)\System.Runtime.InteropServices.WindowsRuntime.dll" `
    "/r:$winmd\Windows.Devices.winmd" "/r:$winmd\Windows.Foundation.winmd" "/r:$winmd\Windows.Storage.winmd" `
    "/r:$winmd\Windows.Media.winmd" "/r:$winmd\Windows.Graphics.winmd" $source $hits
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
Copy-Item (Join-Path $PSScriptRoot 'data\*.json') $dir -Force
Copy-Item (Join-Path $PSScriptRoot '..\dbd-survivor-led-sync-20261201.html') (Join-Path $dir 'dbd-survivor-led-sync-20261201.html') -Force
Copy-Item (Join-Path $PSScriptRoot '..\dbd-survivor-led-sync-star-20261201.svg') (Join-Path $dir 'dbd-survivor-led-sync-star-20261201.svg') -Force
foreach ($cue in @((Join-Path $PSScriptRoot 'iCUESDK.x64_2019.dll'))) {
    if ((Test-Path $cue) -and -not (Test-Path (Join-Path $dir 'iCUESDK.x64_2019.dll'))) {
        if ((Get-AuthenticodeSignature $cue).Status -ne 'Valid') { throw "Corsair's iCUE SDK file is not validly signed: $cue" }
        Copy-Item $cue $dir
    }
}
"Built $Out"
