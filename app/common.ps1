$ErrorActionPreference = 'Stop'
$Dir = Join-Path $env:LOCALAPPDATA 'SatWallpaper'
$StateFile = Join-Path $Dir 'state.txt'
$PidFile   = Join-Path $Dir 'rotator.pid'
$LogFile   = Join-Path $Dir 'log.txt'
$BlackFile = Join-Path $Dir 'black.png'
if (-not ('Sat.Win' -as [type])) {
  Add-Type -Namespace Sat -Name Win -MemberDefinition '[DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint d); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
}
function Write-Log($m) {
  try {
    if ((Test-Path $LogFile) -and ((Get-Item $LogFile).Length -gt 200KB)) { Move-Item $LogFile "$LogFile.old" -Force }
    Add-Content -Path $LogFile -Value ("{0} {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m)
  } catch {}
}
function Get-Mode {
  try { $m = (Get-Content $StateFile -ErrorAction Stop | Select-Object -First 1).Trim(); if ($m -eq 'black') { return 'black' } } catch {}
  return 'sat'
}
function Set-Mode($m) { Set-Content -Path $StateFile -Value $m -Encoding ASCII }
function Set-Wallpaper($path) {
  Set-ItemProperty 'HKCU:\Control Panel\Desktop' -Name WallpaperStyle -Value '10'
  Set-ItemProperty 'HKCU:\Control Panel\Desktop' -Name TileWallpaper -Value '0'
  [void][Sat.Win]::SystemParametersInfo(0x14, 0, $path, 3)
}
function Set-Black {
  if (-not (Test-Path $BlackFile)) {
    Add-Type -AssemblyName System.Drawing
    $b = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($b); $g.Clear([System.Drawing.Color]::Black); $g.Dispose()
    $b.Save($BlackFile, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
  }
  try { Set-ItemProperty 'HKCU:\Control Panel\Colors' -Name Background -Value '0 0 0' } catch {}
  Set-Wallpaper $BlackFile
}
function Get-Rotator {
  Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*SatWallpaper*rotator.ps1*' -and $_.CommandLine -notlike '*-Prefetch*' }
}
function Stop-Rotator {
  $p = @(Get-Rotator)
  foreach ($x in $p) { try { Stop-Process -Id $x.ProcessId -Force } catch {} }
  foreach ($x in $p) { try { Wait-Process -Id $x.ProcessId -Timeout 5 } catch {} }
}
function Start-Rotator {
  if (@(Get-Rotator).Count -eq 0) {
    Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" rotator' -f $Dir) -WindowStyle Hidden
  }
}
function Apply-Mode {
  if ((Get-Mode) -eq 'black') { Stop-Rotator; Set-Black } else { Start-Rotator }
}
function Get-Hotkeys {
  Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*SatWallpaper*hotkeys.ps1*' }
}
function Sync-Hotkeys($enabled) {
  $p = @(Get-Hotkeys)
  if ($enabled -and $p.Count -eq 0) { Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" hotkeys' -f $Dir) -WindowStyle Hidden }
  if (-not $enabled) { foreach ($x in $p) { try { Stop-Process -Id $x.ProcessId -Force } catch {} } }
}
