# Satellite Wallpaper: manual uninstall (restores the original wallpaper, removes shortcuts and the app folder).
# -FromInstaller: only stop the app and restore the wallpaper (the Inno Setup uninstaller removes the rest).
param([switch]$FromInstaller)
$Dir = Join-Path $env:LOCALAPPDATA 'SatWallpaper'
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and ($_.CommandLine -like '*SatWallpaper*rotator.ps1*' -or $_.CommandLine -like '*SatWallpaper*panel.ps1*' -or $_.CommandLine -like '*SatWallpaper*hotkeys.ps1*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 800
$orig = Join-Path $Dir 'orig.txt'
Add-Type -Namespace Sat -Name WinU -MemberDefinition '[DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);'
if (Test-Path $orig) {
  $l = @(Get-Content $orig)
  if ($l.Count -ge 3) { Set-ItemProperty 'HKCU:\Control Panel\Desktop' -Name WallpaperStyle -Value $l[1]; Set-ItemProperty 'HKCU:\Control Panel\Desktop' -Name TileWallpaper -Value $l[2] }
  [void][Sat.WinU]::SystemParametersInfo(0x14, 0, $l[0], 3)
}
if ($FromInstaller) { exit }
$name = 'Satellite Wallpaper Toggle.lnk'
$pname = 'Panel tapety satelitarnej.lnk'
$paths = @(
  (Join-Path ([Environment]::GetFolderPath('Programs')) $name),
  (Join-Path ([Environment]::GetFolderPath('Desktop')) $name),
  (Join-Path ([Environment]::GetFolderPath('Startup')) 'Satellite Wallpaper Autostart.lnk'),
  (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\Satellite Wallpaper Toggle.lnk'),
  (Join-Path ([Environment]::GetFolderPath('Programs')) $pname),
  (Join-Path ([Environment]::GetFolderPath('Desktop')) $pname),
  (Join-Path $env:APPDATA ('Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\' + $pname))
)
$paths | ForEach-Object { Remove-Item $_ -Force -ErrorAction SilentlyContinue }
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{3CAA3768-8831-490E-8F54-22F85A7FE525}_is1' -Recurse -Force -ErrorAction SilentlyContinue
Set-Location $env:TEMP
Remove-Item $Dir -Recurse -Force -ErrorAction SilentlyContinue
Write-Output 'SatWallpaper uninstalled (if a pinned taskbar icon remains, unpin it manually).'
