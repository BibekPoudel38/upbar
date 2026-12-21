# Saves the primary screen to store\screenshots\<name>.png when you press F9, Print Screen, Right Ctrl or AltGr, for the Store listing.
#   & store\capture.ps1 1-desktop      waits for F9 / Print Screen / Right Ctrl, then captures (no race against a countdown)
param([Parameter(Mandatory)][string]$Name)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System.Runtime.InteropServices; public static class Dpi { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k); }'
[Dpi]::SetProcessDPIAware() | Out-Null # capture real pixels, not the scaled-down size
Write-Host "Set up the screen, then press F9, Print Screen, Right Ctrl or AltGr to capture $Name"
$keys = 0x78, 0x2C, 0xA3, 0xA5 # F9 (may need Fn on laptops), Print Screen, Right Ctrl, Right Alt / AltGr
foreach ($k in $keys) { [Dpi]::GetAsyncKeyState($k) | Out-Null }
while (-not ($keys | Where-Object { [Dpi]::GetAsyncKeyState($_) -band 0x8001 })) { Start-Sleep -Milliseconds 50 }
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$out = Join-Path $PSScriptRoot "screenshots\$Name.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Host "Saved $out ($($b.Width)x$($b.Height))"
