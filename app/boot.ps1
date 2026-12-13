. "$PSScriptRoot\common.ps1"
. "$PSScriptRoot\targets.ps1"
Write-Log ('boot, mode=' + (Get-Mode))
Apply-Mode
try { Sync-Hotkeys ([bool](Get-Config).hotkeys) } catch {}
