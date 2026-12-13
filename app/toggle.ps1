. "$PSScriptRoot\common.ps1"
$created = $false
$mx = New-Object System.Threading.Mutex($true, 'Local\SatWallpaperToggle', [ref]$created)
if (-not $created) { exit }
try {
  if ((Get-Mode) -eq 'sat') {
    Set-Mode 'black'; Stop-Rotator; Set-Black; Write-Log 'toggle -> black'
  } else {
    Set-Mode 'sat'; Start-Rotator; Write-Log 'toggle -> satellite'
  }
} finally { $mx.ReleaseMutex() }
