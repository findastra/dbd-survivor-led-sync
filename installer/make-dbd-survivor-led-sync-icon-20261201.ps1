# Draws DBD Survivor LED Sync's icon (a red ring, a dark middle, a yellow light) at 16, 32, 48 and 256 pixels and saves it
# as one .ico next to this script. Run it again only to change the icon; the .ico it makes is kept in the repo.
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot 'dbd-survivor-led-sync-icon-20261201.ico'
$pngs = foreach ($s in 16, 32, 48, 256) {
  $b = New-Object Drawing.Bitmap $s, $s
  $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)
  $f = $s / 32.0
  $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 59, 59))), 1 * $f, 1 * $f, 30 * $f, 30 * $f)
  $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(17, 19, 26))), 8 * $f, 8 * $f, 16 * $f, 16 * $f)
  $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 212, 0))), 12.5 * $f, 12.5 * $f, 7 * $f, 7 * $f)
  $g.Dispose()
  $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
  , @($s, $ms.ToArray())
}
$fs = [IO.File]::Create($out); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
  $s = $p[0]; $d = $p[1]
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset); $offset += $d.Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p[1]) }
$w.Close()
"Made $out"
