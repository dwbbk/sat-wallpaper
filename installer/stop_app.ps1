# Stops the running Satellite Wallpaper processes (used by the installer before copying files).
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and ($_.CommandLine -like '*SatWallpaper*rotator.ps1*' -or $_.CommandLine -like '*SatWallpaper*panel.ps1*' -or $_.CommandLine -like '*SatWallpaper*hotkeys.ps1*' -or $_.CommandLine -like '*satwp_updater_*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 800
