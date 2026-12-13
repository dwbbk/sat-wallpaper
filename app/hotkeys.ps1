. "$PSScriptRoot\common.ps1"
$created = $false
$hmx = New-Object System.Threading.Mutex($true, 'Local\SatWallpaperHotkeys', [ref]$created)
if (-not $created) { exit }
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class SatHk {
  [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }
  [DllImport("user32.dll", SetLastError=true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
  [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
  [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
  public static int Wait() { MSG m; while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { if (m.message == 0x0312) return m.wParam.ToInt32(); } return -1; }
}
"@
$MOD = 0x0002 -bor 0x0001 -bor 0x4000   # Ctrl + Alt, no auto-repeat
$keys = @{ 1 = @(0x27, 'Ctrl+Alt+Right'); 2 = @(0x42, 'Ctrl+Alt+B'); 3 = @(0x50, 'Ctrl+Alt+P') }
$okKeys = @()
foreach ($id in 1,2,3) { if ([SatHk]::RegisterHotKey([IntPtr]::Zero, $id, $MOD, $keys[$id][0])) { $okKeys += $keys[$id][1] } else { Write-Log ('hotkey register failed (in use?): ' + $keys[$id][1]) } }
Write-Log ('hotkeys listener started, pid ' + $PID + ': ' + ($okKeys -join ', '))
while ($true) {
  $id = [SatHk]::Wait()
  if ($id -lt 0) { break }
  try {
    switch ($id) {
      1 { if ((Get-Mode) -eq 'sat') { Start-Rotator; New-Item -ItemType File -Path (Join-Path $Dir 'skip.flag') -Force | Out-Null; Write-Log 'hotkey: next' } }
      2 { Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" toggle' -f $Dir); Write-Log 'hotkey: toggle' }
      3 { Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" panel' -f $Dir); Write-Log 'hotkey: panel' }
    }
  } catch { Write-Log ('hotkey error: ' + $_.Exception.Message) }
}
