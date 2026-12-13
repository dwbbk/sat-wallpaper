# Satellite Wallpaper updater.
#   updater.ps1 -Mode check    : only look for a newer version (writes update_status.json)
#   updater.ps1 -Mode auto     : what the rotator runs: honours "autoUpdate" + at most one check a day, installs when newer
#   updater.ps1 -Mode install  : check and install the newer version (used by the panel button)
# Uses only the public GitHub raw/release URLs (no token). All failures are logged and never shown as errors.
param(
  [ValidateSet('check','auto','install')][string]$Mode = 'check',
  [switch]$ReopenPanel,
  [switch]$FromTemp
)
$ErrorActionPreference = 'Stop'
$Dir = Join-Path $env:LOCALAPPDATA 'SatWallpaper'
$UpdRepo     = 'dwbbk/sat-wallpaper'
$UpdManifest = 'https://raw.githubusercontent.com/' + $UpdRepo + '/main/latest.json'
$UpdAllowed  = 'https://github.com/' + $UpdRepo + '/releases/download/'
$UpdStatusFile = Join-Path $Dir 'update_status.json'
$UpdStateFile  = Join-Path $Dir 'update.json'

# Installing replaces this very file, so run the install from a temp copy.
if ($Mode -ne 'check' -and -not $FromTemp -and $PSCommandPath -and $PSCommandPath.StartsWith($Dir, [StringComparison]::OrdinalIgnoreCase)) {
  try {
    $tmpCopy = Join-Path $env:TEMP ('satwp_updater_' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.ps1')
    Copy-Item -LiteralPath $PSCommandPath -Destination $tmpCopy -Force
    $argl = '-NoProfile -NoLogo -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $tmpCopy + '" -Mode ' + $Mode + ' -FromTemp' + $(if ($ReopenPanel) { ' -ReopenPanel' } else { '' })
    Start-Process -FilePath 'powershell.exe' -ArgumentList $argl -WindowStyle Hidden
    exit
  } catch { }
}

. (Join-Path $Dir 'common.ps1')
. (Join-Path $Dir 'targets.ps1')
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$UpdUA = 'SatWallpaper-Updater'

function Get-InstalledVersion {
  try { $v = (Get-Content -LiteralPath (Join-Path $Dir 'VERSION') -ErrorAction Stop | Select-Object -First 1).Trim(); if ($v -match '^\d+\.\d+\.\d+$') { return $v } } catch {}
  return '0.0.0'
}
function Set-UpdStatus($state, $latest, $message, $notes) {
  try {
    $o = [ordered]@{ state = $state; current = (Get-InstalledVersion); latest = [string]$latest; message = [string]$message; notes = [string]$notes; time = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') }
    ($o | ConvertTo-Json) | Set-Content -LiteralPath $UpdStatusFile -Encoding UTF8
  } catch {}
}
function Get-UpdState {
  try { return (Get-Content -LiteralPath $UpdStateFile -Raw -ErrorAction Stop | ConvertFrom-Json) } catch { return $null }
}
function Save-UpdState($lastCheck, $lastAttempt) {
  try {
    $o = [ordered]@{ lastCheck = $lastCheck; lastAttempt = $lastAttempt }
    ($o | ConvertTo-Json) | Set-Content -LiteralPath $UpdStateFile -Encoding ASCII
  } catch {}
}
function Get-Manifest {
  $r = Invoke-WebRequest -Uri ($UpdManifest + '?t=' + [DateTime]::UtcNow.Ticks) -UseBasicParsing -TimeoutSec 20 -UserAgent $UpdUA -Headers @{ 'Cache-Control' = 'no-cache' }
  $txt = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
  if ($txt.Length -gt 0 -and $txt[0] -eq [char]0xFEFF) { $txt = $txt.Substring(1) }
  $m = $txt | ConvertFrom-Json
  if ([string]$m.version -notmatch '^\d+\.\d+\.\d+$') { throw 'manifest: bad version' }
  if ([string]$m.sha256 -notmatch '^[0-9a-fA-F]{64}$') { throw 'manifest: bad sha256' }
  if (-not ([string]$m.url).StartsWith($UpdAllowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'manifest: url not allowed' }
  return $m
}
function Stop-AppProcesses {
  $procs = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and ($_.CommandLine -like '*SatWallpaper*rotator.ps1*' -or $_.CommandLine -like '*SatWallpaper*panel.ps1*' -or $_.CommandLine -like '*SatWallpaper*hotkeys.ps1*') })
  foreach ($p in $procs) { try { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue } catch {} }
  foreach ($p in $procs) { try { Wait-Process -Id $p.ProcessId -Timeout 5 -ErrorAction SilentlyContinue } catch {} }
  Start-Sleep -Milliseconds 500
}
function Restart-App($panel) {
  try { Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" boot' -f $Dir) -WindowStyle Hidden } catch { Write-Log ('update: restart error: ' + $_.Exception.Message) }
  if ($panel) { try { Start-Sleep -Seconds 2; Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" panel' -f $Dir) -WindowStyle Hidden } catch {} }
}
function Install-Update($m) {
  $cur = Get-InstalledVersion
  $work = Join-Path $env:TEMP ('satwp_upd_' + $m.version)
  if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
  New-Item -ItemType Directory -Force -Path $work | Out-Null
  $zip = Join-Path $work 'app.zip'
  Set-UpdStatus 'downloading' $m.version '' ''
  Write-Log ('update: downloading ' + $m.version + ' from ' + $m.url)
  Invoke-WebRequest -Uri ([string]$m.url) -OutFile $zip -UseBasicParsing -TimeoutSec 180 -UserAgent $UpdUA
  $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
  if ($hash.ToLower() -ne ([string]$m.sha256).ToLower()) { throw ('sha256 mismatch (got ' + $hash + ')') }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $ex = Join-Path $work 'x'
  [IO.Compression.ZipFile]::ExtractToDirectory($zip, $ex)
  $newVer = (Get-Content -LiteralPath (Join-Path $ex 'VERSION') -ErrorAction Stop | Select-Object -First 1).Trim()
  if ($newVer -ne [string]$m.version) { throw ('VERSION in zip (' + $newVer + ') differs from manifest (' + $m.version + ')') }
  foreach ($need in 'rotator.ps1','panel.ps1','common.ps1','targets.ps1','boot.ps1','launcher.vbs','updater.ps1') { if (-not (Test-Path (Join-Path $ex $need))) { throw ('zip is missing ' + $need) } }
  foreach ($psf in Get-ChildItem -LiteralPath $ex -Filter *.ps1 -Recurse) {
    $perr = $null; $ptok = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($psf.FullName, [ref]$ptok, [ref]$perr)
    if ($perr -and $perr.Count -gt 0) { throw ('syntax error in ' + $psf.Name + ': ' + $perr[0].Message) }
  }
  Set-UpdStatus 'installing' $m.version '' ''
  Write-Log ('update: installing ' + $cur + ' -> ' + $newVer)
  $panelOpen = [bool]$ReopenPanel
  if (-not $panelOpen) { $panelOpen = (@(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*SatWallpaper*panel.ps1*' }).Count -gt 0) }
  Stop-AppProcesses
  # back up everything that is about to be overwritten
  $bk = Join-Path $Dir ('app_backup_' + $cur + '_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Force -Path $bk | Out-Null
  $exFull = (Get-Item -LiteralPath $ex).FullName.TrimEnd('\') + '\'
  $newFiles = @(Get-ChildItem -LiteralPath $ex -Recurse -File | ForEach-Object { $_.FullName.Substring($exFull.Length) })
  foreach ($rel in $newFiles) {
    $dst = Join-Path $Dir $rel
    if (Test-Path -LiteralPath $dst) {
      $b = Join-Path $bk $rel
      New-Item -ItemType Directory -Force -Path (Split-Path $b) | Out-Null
      Copy-Item -LiteralPath $dst -Destination $b -Force
    }
  }
  $oldList = @()
  try { $oldList = @(Get-Content -LiteralPath (Join-Path $Dir 'files.txt') -ErrorAction Stop | ForEach-Object { $_.Trim() } | Where-Object { $_ }) } catch {}
  try {
    foreach ($rel in $newFiles) {
      $dst = Join-Path $Dir $rel
      New-Item -ItemType Directory -Force -Path (Split-Path $dst) | Out-Null
      Copy-Item -LiteralPath (Join-Path $ex $rel) -Destination $dst -Force
    }
  } catch {
    $err = $_.Exception.Message
    Write-Log ('update: copy failed (' + $err + '), restoring backup')
    try { foreach ($f in Get-ChildItem -LiteralPath $bk -Recurse -File) { $rel = $f.FullName.Substring($bk.Length + 1); Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $Dir $rel) -Force } } catch {}
    Restart-App $panelOpen
    throw ('copy failed: ' + $err)
  }
  # files that shipped in the previous version but not in this one
  foreach ($rel in $oldList) {
    if ($rel -and ($newFiles -notcontains $rel) -and $rel -notmatch '^(config|state|history|log)' -and $rel -notmatch '\.\.') {
      try { Remove-Item -LiteralPath (Join-Path $Dir $rel) -Force -ErrorAction SilentlyContinue } catch {}
    }
  }
  # optional migration hook shipped with a release
  $mig = Join-Path $Dir 'migrate.ps1'
  if (Test-Path -LiteralPath $mig) {
    try { & $mig -From $cur -To $newVer; Write-Log 'update: migrate.ps1 ran' } catch { Write-Log ('update: migrate.ps1 failed: ' + $_.Exception.Message) }
    try { Remove-Item -LiteralPath $mig -Force } catch {}
  }
  # keep only the 2 most recent backups
  try { Get-ChildItem -LiteralPath $Dir -Directory -Filter 'app_backup_*' | Sort-Object Name -Descending | Select-Object -Skip 2 | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue } } catch {}
  try { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue } catch {}
  try { $uk = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{3CAA3768-8831-490E-8F54-22F85A7FE525}_is1'; if (Test-Path $uk) { Set-ItemProperty -Path $uk -Name DisplayVersion -Value $newVer } } catch {}
  Write-Log ('update: installed ' + $newVer + ', restarting')
  Set-UpdStatus 'installed' $newVer '' ([string]$m.notes)
  Restart-App $panelOpen
}

# ---------------- main ----------------
if ($env:SATWP_TEST) { exit }
$updMx = New-Object System.Threading.Mutex($false, 'Local\SatWallpaperUpdater')
if (-not $updMx.WaitOne(0)) { exit }
try {
  $now = Get-Date
  if ($Mode -eq 'auto') {
    $auto = $true
    try { $auto = [bool](Get-Config).autoUpdate } catch {}
    if (-not $auto) { exit }
    $st = Get-UpdState
    try { if ($st -and $st.lastCheck -and ($now - [datetime]::Parse([string]$st.lastCheck)).TotalHours -lt 24) { exit } } catch {}
    try { if ($st -and $st.lastAttempt -and ($now - [datetime]::Parse([string]$st.lastAttempt)).TotalHours -lt 4) { exit } } catch {}
  }
  Set-UpdStatus 'checking' '' '' ''
  $prevCheck = $null; try { $prevCheck = (Get-UpdState).lastCheck } catch {}
  Save-UpdState $prevCheck ($now.ToString('s'))
  $cur = Get-InstalledVersion
  try {
    $man = Get-Manifest
  } catch {
    Write-Log ('update: check failed: ' + $_.Exception.Message)
    Set-UpdStatus 'error' '' 'offline' ''
    exit
  }
  Save-UpdState ($now.ToString('s')) ($now.ToString('s'))
  if ([version]$man.version -le [version]$cur) {
    Write-Log ('update: up to date (' + $cur + ')')
    Set-UpdStatus 'uptodate' $man.version '' ''
    exit
  }
  Write-Log ('update: new version available ' + $man.version + ' (installed ' + $cur + ')')
  if ($Mode -eq 'check') { Set-UpdStatus 'available' $man.version '' ([string]$man.notes); exit }
  try { Install-Update $man }
  catch {
    Write-Log ('update: install failed: ' + $_.Exception.Message)
    Set-UpdStatus 'error' $man.version 'install' ''
    try { if (@(Get-Rotator).Count -eq 0 -and (Get-Mode) -eq 'sat') { Restart-App $false } } catch {}
  }
} finally {
  try { $updMx.ReleaseMutex() } catch {}
  if ($FromTemp -and $PSCommandPath) { try { Start-Process -FilePath 'cmd.exe' -ArgumentList ('/c ping -n 3 127.0.0.1 >nul & del "' + $PSCommandPath + '"') -WindowStyle Hidden } catch {} }
}
