. "$PSScriptRoot\common.ps1"
. "$PSScriptRoot\targets.ps1"
trap { Write-Log ('panel error: ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber); break }
$created = $false
try { $pmx = New-Object System.Threading.Mutex($true, 'Local\SatWallpaperPanel', [ref]$created) }
catch [System.Threading.AbandonedMutexException] { $pmx = $_.Exception.Mutex; $created = $true }
if (-not $created) {
  # another panel process exists: bring its window to front; if it has no usable window (hung/hidden), replace it
  Add-Type @'
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public class PanelWin {
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
  public static List<IntPtr> Find(uint[] pids) {
    var res = new List<IntPtr>();
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); if (Array.IndexOf(pids, pid) >= 0) { var sb = new StringBuilder(200); GetWindowText(h, sb, 200); if (sb.ToString() == "Panel tapety satelitarnej") res.Add(h); } return true; }, IntPtr.Zero);
    return res;
  }
  public static bool Responds(IntPtr h) { IntPtr r; return SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 2, 3000, out r) != IntPtr.Zero; }
}
'@
  $ok = $false
  for ($try = 0; $try -lt 6 -and -not $ok; $try++) {
    $others = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'panel\.ps1' })
    if ($others.Count -eq 0) { break }
    $pids = [uint32[]]@($others | ForEach-Object { [uint32]$_.ProcessId })
    foreach ($h in [PanelWin]::Find($pids)) {
      if ([PanelWin]::IsWindowVisible($h) -or [PanelWin]::IsIconic($h)) {
        if ([PanelWin]::Responds($h)) {
          if ([PanelWin]::IsIconic($h)) { [void][PanelWin]::ShowWindow($h, 9) } else { [void][PanelWin]::ShowWindow($h, 5) }
          [void][PanelWin]::SetForegroundWindow($h)
          $ok = $true; break
        }
      }
    }
    if (-not $ok) { Start-Sleep -Milliseconds 700 }
  }
  if ($ok) { exit }
  # stale / hung / hidden panel: kill it and take over
  foreach ($o in @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'panel\.ps1' })) {
    try { Stop-Process -Id $o.ProcessId -Force -ErrorAction Stop; Write-Log ('panel: closed stale panel process ' + $o.ProcessId) } catch {}
  }
  Start-Sleep -Milliseconds 500
  try { $pmx = New-Object System.Threading.Mutex($true, 'Local\SatWallpaperPanel', [ref]$created) }
  catch [System.Threading.AbandonedMutexException] { $pmx = $_.Exception.Mutex; $created = $true }
}
[void][Sat.Win]::SetProcessDPIAware()
Add-Type -AssemblyName System.Windows.Forms
try {
  [System.Windows.Forms.Application]::SetUnhandledExceptionMode([System.Windows.Forms.UnhandledExceptionMode]::CatchException)
  [System.Windows.Forms.Application]::add_ThreadException({ param($s, $e) try { Write-Log ('panel UI error: ' + $e.Exception.Message) } catch {} })
} catch {}
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$cBg     = [System.Drawing.Color]::FromArgb(22, 26, 32)
$cCard   = [System.Drawing.Color]::FromArgb(34, 40, 49)
$cOff    = [System.Drawing.Color]::FromArgb(52, 60, 72)
$clrFg     = [System.Drawing.Color]::FromArgb(232, 236, 242)
$cMuted  = [System.Drawing.Color]::FromArgb(140, 150, 165)
$cAccent = [System.Drawing.Color]::FromArgb(0, 120, 215)
$cGreen  = [System.Drawing.Color]::FromArgb(90, 205, 130)
$cAmber  = [System.Drawing.Color]::FromArgb(240, 180, 70)

function Pt($x, $y) { New-Object System.Drawing.Point($x, $y) }
function Sz($w, $h) { New-Object System.Drawing.Size($w, $h) }
function Fnt($size, $bold) {
  $st = if ($bold) { [System.Drawing.FontStyle]::Bold } else { [System.Drawing.FontStyle]::Regular }
  New-Object System.Drawing.Font('Segoe UI', [single]$size, $st)
}
function New-Lbl($parent, $text, $x, $y, $w, $h, $font, $color) {
  $l = New-Object System.Windows.Forms.Label
  $l.Text = $text; $l.Location = Pt $x $y; $l.Size = Sz $w $h; $l.Font = $font; $l.ForeColor = $color
  $l.BackColor = [System.Drawing.Color]::Transparent; $l.AutoSize = $false
  $parent.Controls.Add($l); return $l
}
function Style-Btn($b, $color) {
  $b.FlatStyle = 'Flat'; $b.FlatAppearance.BorderSize = 0; $b.BackColor = $color; $b.ForeColor = $clrFg
  $b.Cursor = [System.Windows.Forms.Cursors]::Hand; $b.UseVisualStyleBackColor = $false
}

$form = New-Object System.Windows.Forms.Form
$form.Text = 'Panel tapety satelitarnej'
$form.AutoScaleDimensions = New-Object System.Drawing.SizeF(96, 96)
$form.AutoScaleMode = 'Dpi'
$form.ClientSize = Sz 500 760
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedSingle'
$form.MaximizeBox = $false
$form.BackColor = $cBg; $form.ForeColor = $clrFg; $form.Font = Fnt 10 $false
try { $form.Icon = New-Object System.Drawing.Icon((Join-Path $Dir 'globe.ico')) } catch {}

[void](New-Lbl $form 'Panel tapety satelitarnej' 20 14 460 36 (Fnt 17 $true) $clrFg)
$script:AppVer = '?'
try { $script:AppVer = (Get-Content -LiteralPath (Join-Path $Dir 'VERSION') -ErrorAction Stop | Select-Object -First 1).Trim() } catch {}
$lblVer = New-Lbl $form ('wersja ' + $script:AppVer) 340 24 140 20 (Fnt 9 $false) $cMuted
$lblVer.TextAlign = 'TopRight'
[void](New-Lbl $form 'Wybierz, jakie miejsca mają pojawiać się na tapecie.' 20 50 460 22 (Fnt 9.5 $false) $cMuted)
$script:Tabs = @{}; $script:TabBtns = @{}
$tx = 20
foreach ($tn in @(@('main','Główne',110), @('pers','Personalizacja',134), @('info','Informacje',112), @('hist','Historia',100))) {
  $tb = New-Object System.Windows.Forms.Button
  $tb.Text = $tn[1]; $tb.Tag = $tn[0]; $tb.Location = Pt $tx 76; $tb.Size = Sz $tn[2] 32; $tb.Font = Fnt 9.5 $true
  Style-Btn $tb $cOff; $form.Controls.Add($tb); $script:TabBtns[$tn[0]] = $tb
  $tb.Add_Click({ param($s, $e) try { Show-Tab ([string]$s.Tag) } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  $pn = New-Object System.Windows.Forms.Panel
  $pn.Location = Pt 0 116; $pn.Size = Sz 500 644; $pn.BackColor = $cBg; $pn.Visible = $false
  $form.Controls.Add($pn); $script:Tabs[$tn[0]] = $pn
  $tx += $tn[2] + 5
}
$pMain = $script:Tabs['main']; $pPers = $script:Tabs['pers']; $pHist = $script:Tabs['hist']; $pInfo = $script:Tabs['info']
$pPers.AutoScroll = $true

# --- on/off card
$card = New-Object System.Windows.Forms.Panel
$card.Location = Pt 20 4; $card.Size = Sz 460 84; $card.BackColor = $cCard
$pMain.Controls.Add($card)
$lblState = New-Lbl $card '' 14 10 432 24 (Fnt 11 $true) $cGreen
$btnToggle = New-Object System.Windows.Forms.Button
$btnToggle.Location = Pt 14 38; $btnToggle.Size = Sz 432 34; $btnToggle.Font = Fnt 10 $true
Style-Btn $btnToggle $cOff
$card.Controls.Add($btnToggle)

# --- themes
[void](New-Lbl $pMain 'RODZAJ MIEJSC (można zaznaczyć kilka)' 20 102 300 20 (Fnt 8.5 $true) $cMuted)
$flow = New-Object System.Windows.Forms.FlowLayoutPanel
$flow.Location = Pt 17 124; $flow.Size = Sz 470 176; $flow.BackColor = $cBg
$pMain.Controls.Add($flow)
$script:ThemesSel = New-Object System.Collections.ArrayList
[void]$script:ThemesSel.Add('random')
$script:ThemeBtns = @{}
foreach ($k in $Themes.Keys) {
  $b = New-Object System.Windows.Forms.Button
  $b.Text = $Themes[$k].pl; $b.Tag = $k; $b.Size = Sz 146 38; $b.Margin = New-Object System.Windows.Forms.Padding(3)
  $b.Font = Fnt 9.5 $false
  Style-Btn $b $cOff
  $b.Add_Click({ param($s, $e) try { Toggle-Theme ([string]$s.Tag) } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  $flow.Controls.Add($b); $script:ThemeBtns[$k] = $b
}

# --- country
[void](New-Lbl $pMain 'KONTYNENTY I KRAJE (można zaznaczyć kilka)' 20 312 460 20 (Fnt 8.5 $true) $cMuted)
$btnCountry = New-Object System.Windows.Forms.Button
$btnCountry.Location = Pt 20 334; $btnCountry.Size = Sz 356 30; $btnCountry.Font = Fnt 10 $false
$btnCountry.TextAlign = 'MiddleLeft'; $btnCountry.Padding = New-Object System.Windows.Forms.Padding(8, 0, 0, 0)
Style-Btn $btnCountry $cCard; $btnCountry.FlatAppearance.BorderSize = 1; $btnCountry.FlatAppearance.BorderColor = $cOff
$pMain.Controls.Add($btnCountry)
$btnCountryClear = New-Object System.Windows.Forms.Button
$btnCountryClear.Text = 'Cały świat'; $btnCountryClear.Location = Pt 382 334; $btnCountryClear.Size = Sz 98 30; $btnCountryClear.Font = Fnt 9 $false
Style-Btn $btnCountryClear $cOff
$pMain.Controls.Add($btnCountryClear)
$script:CCSel = New-Object System.Collections.ArrayList
$script:ContSel = New-Object System.Collections.ArrayList
$script:CCAll = New-Object System.Collections.ArrayList   # sorted pairs: cc, polish name
$pairs = @()
foreach ($kv in (Get-Countries).GetEnumerator()) { $pairs += ($kv.Value[1] + '|' + $kv.Key) }
$arr = [string[]]$pairs
[Array]::Sort($arr, [System.StringComparer]::Create([System.Globalization.CultureInfo]::GetCultureInfo('pl-PL'), $true))
foreach ($p in $arr) { $q = $p.Split('|'); [void]$script:CCAll.Add(@($q[1], $q[0])) }
$tip = New-Object System.Windows.Forms.ToolTip
$lblCount = New-Lbl $pMain '' 20 370 460 36 (Fnt 9 $false) $cMuted

# --- interval
$lblIntT = New-Lbl $pMain 'ZMIANA TAPETY CO' 20 412 460 20 (Fnt 8.5 $true) $cMuted
$num = New-Object System.Windows.Forms.NumericUpDown
$num.Location = Pt 20 434; $num.Size = Sz 90 28; $num.Minimum = 5; $num.Maximum = 3600; $num.Value = 20
$num.BackColor = $cCard; $num.ForeColor = $clrFg; $num.BorderStyle = 'FixedSingle'
$pMain.Controls.Add($num)
$lblIntU = New-Lbl $pMain 'sekund (min. 5)' 118 437 200 24 (Fnt 10 $false) $cMuted

# --- city population slider (only for theme Miasta)
$lblPopT = New-Lbl $pMain 'MINIMALNA LICZBA MIESZKAŃCÓW' 20 410 300 20 (Fnt 8.5 $true) $cMuted
$lblPop = New-Lbl $pMain '' 300 410 180 20 (Fnt 9.5 $true) $clrFg
$lblPop.TextAlign = 'TopRight'
$trPop = New-Object System.Windows.Forms.TrackBar
$trPop.Minimum = 0; $trPop.Maximum = $PopSteps.Count - 1; $trPop.TickFrequency = 1; $trPop.SmallChange = 1; $trPop.LargeChange = 1
$trPop.Location = Pt 14 430; $trPop.Size = Sz 472 40; $trPop.BackColor = $cBg
$pMain.Controls.Add($trPop)
$script:PopIdx = 3
function Get-SelMinPop { return [int]$PopSteps[[math]::Max(0, [math]::Min($PopSteps.Count - 1, $trPop.Value))] }
function Update-PopLabel { $lblPop.Text = 'od ' + $PopLabels[$trPop.Value] }
$trPop.Add_ValueChanged({ try { Update-PopLabel; Update-Count } catch { try { Write-Log ('panel error (ValueChanged): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })

# --- interval

$btnApply = New-Object System.Windows.Forms.Button
$btnApply.Text = 'Zastosuj'; $btnApply.Location = Pt 20 476; $btnApply.Size = Sz 224 44; $btnApply.Font = Fnt 11 $true
Style-Btn $btnApply $cAccent; $pMain.Controls.Add($btnApply)
$btnNext = New-Object System.Windows.Forms.Button
$btnNext.Text = 'Następne zdjęcie'; $btnNext.Location = Pt 256 476; $btnNext.Size = Sz 224 44; $btnNext.Font = Fnt 11 $false
Style-Btn $btnNext $cOff; $pMain.Controls.Add($btnNext)

# --- status card
$card2 = New-Object System.Windows.Forms.Panel
$card2.Location = Pt 20 534; $card2.Size = Sz 460 72; $card2.BackColor = $cCard
$pMain.Controls.Add($card2)
$lblNow  = New-Lbl $card2 '' 12 6 436 26 (Fnt 9.5 $true) $clrFg
$lblNote = New-Lbl $card2 '' 12 32 436 36 (Fnt 9 $false) $cAmber

# --- updates
$btnUpd = New-Object System.Windows.Forms.Button
$btnUpd.Text = 'Sprawdź aktualizacje'; $btnUpd.Location = Pt 20 612; $btnUpd.Size = Sz 190 28; $btnUpd.Font = Fnt 9.5 $false
Style-Btn $btnUpd $cOff; $pMain.Controls.Add($btnUpd)
$chkAuto = New-Object System.Windows.Forms.CheckBox
$chkAuto.Text = 'Automatyczne aktualizacje'; $chkAuto.Location = Pt 228 613; $chkAuto.Size = Sz 252 26; $chkAuto.Font = Fnt 9.5 $false
$chkAuto.ForeColor = $clrFg; $chkAuto.BackColor = $cBg
$chkAuto.Checked = $true; try { $chkAuto.Checked = [bool](Get-Config).autoUpdate } catch {}
$pMain.Controls.Add($chkAuto)

function Get-SelCC { return [string[]]@($script:CCSel | ForEach-Object { [string]$_ }) }
function Get-SelCont { return [string[]]@($script:ContSel | ForEach-Object { [string]$_ }) }
# effective countries for the count line: selected countries + countries of selected continents
function Get-SelFilter {
  $fake = [pscustomobject]@{ countries = @(Get-SelCC); continents = @(Get-SelCont) }
  return [string[]]@(Get-FilterCountries $fake)
}
function Update-CountryButton {
  $sel = @($script:CCSel); $csel = @($script:ContSel)
  if ($sel.Count -eq 0 -and $csel.Count -eq 0) { $btnCountry.Text = 'Cały świat  ▾'; $tip.SetToolTip($btnCountry, 'Kliknij, aby wybrać kontynenty lub jeden albo kilka krajów') }
  else {
    $names = @($csel | ForEach-Object { [string]$ContinentNames[$_] }) + @($sel | ForEach-Object { Get-CountryPl $_ })
    $txt = $names -join ', '
    if ($txt.Length -gt 42) { $txt = $txt.Substring(0, 40).TrimEnd(', ') + '… (' + $names.Count + ')' }
    $btnCountry.Text = $txt + '  ▾'
    $tip.SetToolTip($btnCountry, ($names -join ', '))
  }
  $btnCountryClear.Enabled = ($sel.Count -gt 0 -or $csel.Count -gt 0)
}
function Normalize-Search($x) {
  $d = ([string]$x).Normalize([System.Text.NormalizationForm]::FormD)
  $sb = New-Object System.Text.StringBuilder
  foreach ($ch in $d.ToCharArray()) { if ([System.Globalization.CharUnicodeInfo]::GetUnicodeCategory($ch) -ne 'NonSpacingMark') { [void]$sb.Append($ch) } }
  return $sb.ToString().Replace('ł', 'l').Replace('Ł', 'L').ToLowerInvariant()
}
# popup with continent toggles and a searchable checklist of countries (Polish names)
function Show-CountryPicker {
  $dlg = New-Object System.Windows.Forms.Form
  $dlg.Text = 'Wybierz kontynenty i kraje'; $dlg.FormBorderStyle = 'FixedToolWindow'; $dlg.ShowInTaskbar = $false
  $dlg.StartPosition = 'Manual'; $dlg.BackColor = $cBg; $dlg.ForeColor = $clrFg; $dlg.Font = Fnt 10 $false
  $dlg.AutoScaleDimensions = New-Object System.Drawing.SizeF(96, 96); $dlg.AutoScaleMode = 'Dpi'
  $dlg.ClientSize = Sz 356 580
  $pt0 = $btnCountry.PointToScreen((New-Object System.Drawing.Point(0, $btnCountry.Height)))
  $wa = [System.Windows.Forms.Screen]::FromControl($btnCountry).WorkingArea
  $yy = $pt0.Y; if ($yy + $dlg.Height > $wa.Bottom) { $yy = $pt0.Y - $btnCountry.Height - $dlg.Height }
  $dlg.Location = New-Object System.Drawing.Point($pt0.X, [math]::Max($wa.Top, $yy))
  [void](New-Lbl $dlg 'KONTYNENTY' 10 8 336 18 (Fnt 8.5 $true) $cMuted)
  $contFlow = New-Object System.Windows.Forms.FlowLayoutPanel
  $contFlow.Location = Pt 7 28; $contFlow.Size = Sz 344 136; $contFlow.BackColor = $cBg
  $dlg.Controls.Add($contFlow)
  # Antarctica only if there are places there in the data
  $availConts = @($ContinentOrder | Where-Object { $k = $_; @((Get-ContinentMap).Keys | Where-Object { (Get-ContinentMap)[$_] -eq $k }).Count -gt 0 })
  if ($availConts -contains 'AN') {
    $hasAn = $false
    foreach ($th in @('pool') + @($Themes.Keys | Where-Object { $_ -ne 'random' })) {
      $col = if ($th -eq 'pool') { 0 } else { 2 }
      if (@((Get-ThemeRows $th) | Where-Object { (Get-ContinentOf ([string]$_[$col])) -eq 'AN' }).Count -gt 0) { $hasAn = $true; break }
    }
    if (-not $hasAn) { $availConts = @($availConts | Where-Object { $_ -ne 'AN' }) }
  }
  $contBtns = @{}
  foreach ($k in $availConts) {
    $cb = New-Object System.Windows.Forms.Button
    $cb.Text = [string]$ContinentNames[$k]; $cb.Tag = $k; $cb.Size = Sz 164 28; $cb.Margin = New-Object System.Windows.Forms.Padding(3)
    $cb.Font = Fnt 9 $false
    Style-Btn $cb $cOff
    $contFlow.Controls.Add($cb); $contBtns[$k] = $cb
  }
  $tb = New-Object System.Windows.Forms.TextBox
  $tb.Location = Pt 10 170; $tb.Size = Sz 336 26; $tb.BackColor = $cCard; $tb.ForeColor = $clrFg; $tb.BorderStyle = 'FixedSingle'
  $dlg.Controls.Add($tb)
  $clb = New-Object System.Windows.Forms.CheckedListBox
  $clb.Location = Pt 10 202; $clb.Size = Sz 336 324; $clb.CheckOnClick = $true; $clb.BorderStyle = 'FixedSingle'
  $clb.BackColor = $cCard; $clb.ForeColor = $clrFg; $clb.IntegralHeight = $false
  $dlg.Controls.Add($clb)
  $lblSel = New-Lbl $dlg '' 10 536 150 30 (Fnt 9 $false) $cMuted
  $bAll = New-Object System.Windows.Forms.Button
  $bAll.Text = 'Cały świat'; $bAll.Location = Pt 160 534; $bAll.Size = Sz 92 32; $bAll.Font = Fnt 9 $false
  Style-Btn $bAll $cOff; $dlg.Controls.Add($bAll)
  $bOk = New-Object System.Windows.Forms.Button
  $bOk.Text = 'Gotowe'; $bOk.Location = Pt 258 534; $bOk.Size = Sz 88 32; $bOk.Font = Fnt 9.5 $true
  Style-Btn $bOk $cAccent; $dlg.Controls.Add($bOk)
  $work = New-Object System.Collections.ArrayList
  foreach ($cc0 in @($script:CCSel)) { [void]$work.Add($cc0) }
  $workCont = New-Object System.Collections.ArrayList
  foreach ($k in @($script:ContSel)) { [void]$workCont.Add($k) }
  $state = @{ filling = $false; shown = @() }
  $isOn = { param($cc0) ($work -contains $cc0) -or ($workCont -contains (Get-ContinentOf $cc0)) }
  $updBtns = {
    foreach ($k in $contBtns.Keys) {
      if ($workCont -contains $k) { $contBtns[$k].BackColor = $cAccent; $contBtns[$k].Font = Fnt 9 $true } else { $contBtns[$k].BackColor = $cOff; $contBtns[$k].Font = Fnt 9 $false }
    }
    $nOn = @($script:CCAll | Where-Object { & $isOn $_[0] }).Count
    if ($nOn -eq 0) { $lblSel.Text = 'Cały świat' }
    elseif ($workCont.Count -gt 0) { $lblSel.Text = 'Wybrane kraje: ' + $nOn }
    else { $lblSel.Text = 'Wybrane: ' + $work.Count }
  }
  $fill = {
    $state.filling = $true
    $clb.Items.Clear()
    $q = Normalize-Search $tb.Text
    # selected / included countries first, then the rest alphabetically
    $list = @($script:CCAll | Where-Object { & $isOn $_[0] }) + @($script:CCAll | Where-Object { -not (& $isOn $_[0]) })
    if ($q) { $list = @($list | Where-Object { (Normalize-Search $_[1]).Contains($q) }) }
    $state.shown = $list
    foreach ($it in $list) { [void]$clb.Items.Add($it[1], [bool](& $isOn $it[0])) }
    $state.filling = $false
    & $updBtns
  }
  foreach ($k in $contBtns.Keys) {
    $contBtns[$k].Add_Click({ param($s, $e)
      try {
        $k = [string]$s.Tag
        if ($workCont -contains $k) { [void]$workCont.Remove($k) }
        else {
          [void]$workCont.Add($k)
          # countries of this continent are covered by the continent now
          foreach ($cc0 in @($work)) { if ((Get-ContinentOf $cc0) -eq $k) { [void]$work.Remove($cc0) } }
        }
        & $fill
      } catch { try { Write-Log ('panel error (Continent): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
    })
  }
  & $fill
  $clb.Add_ItemCheck({ param($s, $e)
    try {
    if ($state.filling) { return }
    $cc = [string]$state.shown[$e.Index][0]
    $cont = Get-ContinentOf $cc
    if ($e.NewValue -eq 'Checked') {
      if (-not ($workCont -contains $cont) -and -not ($work -contains $cc)) { [void]$work.Add($cc) }
    } else {
      if ($workCont -contains $cont) {
        # unticking one country of a ticked continent: keep the other countries of that continent individually
        [void]$workCont.Remove($cont)
        foreach ($it in $script:CCAll) { if ((Get-ContinentOf $it[0]) -eq $cont -and $it[0] -ne $cc -and -not ($work -contains $it[0])) { [void]$work.Add($it[0]) } }
      }
      [void]$work.Remove($cc)
    }
    & $updBtns
    } catch { try { Write-Log ('panel error (ItemCheck): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
  })
  $tb.Add_TextChanged({ try { & $fill } catch { try { Write-Log ('panel error (TextChanged): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  $bAll.Add_Click({ try { $work.Clear(); $workCont.Clear(); $tb.Text = ''; & $fill } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  $bOk.Add_Click({ try { $dlg.Close() } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  $dlg.Add_Deactivate({ try { $dlg.Close() } catch { try { Write-Log ('panel error (Deactivate): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
  [void]$dlg.ShowDialog($form)
  $dlg.Dispose()
  $script:ContSel.Clear()
  foreach ($k in $ContinentOrder) { if ($workCont -contains $k) { [void]$script:ContSel.Add($k) } }
  $script:CCSel.Clear()
  foreach ($it in $script:CCAll) { if (($work -contains $it[0]) -and -not ($script:ContSel -contains (Get-ContinentOf $it[0]))) { [void]$script:CCSel.Add($it[0]) } }
  Update-CountryButton; Update-Count
}
function Update-CityLayout {
  if (-not $script:BaseTop) { return }
  $on = ($script:ThemesSel -contains 'cities')
  foreach ($c in @($lblPopT, $lblPop, $trPop)) { $c.Visible = $on }
  $k = $form.DeviceDpi / 96.0
  $dy = if ($on) { [int](62 * $k) } else { 0 }
  foreach ($pair in @(@($lblIntT, 0), @($num, 1), @($lblIntU, 2), @($btnApply, 3), @($btnNext, 4), @($card2, 5), @($btnUpd, 6), @($chkAuto, 7))) {
    $pair[0].Top = $script:BaseTop[$pair[1]] + $dy
  }
  $fh = $script:BaseFormH + $dy
  if ($form.ClientSize.Height -ne $fh) {
    $form.ClientSize = New-Object System.Drawing.Size($form.ClientSize.Width, $fh)
    foreach ($key in $script:Tabs.Keys) { $script:Tabs[$key].Height = $script:BaseTabH + $dy }
  }
}
function Update-Count {
  $ccs = @(Get-SelFilter)
  $cc = ($ccs.Count -gt 0)
  $nInd = @(Get-SelCC).Count; $nCont = @(Get-SelCont).Count
  $txt = ''; $col = $cMuted
  try {
    $sel = @($script:ThemesSel)
    $mp = Get-SelMinPop
    if ($sel.Count -eq 1 -and $sel[0] -eq 'random') {
      if ($nCont -gt 0) { $txt = 'Losowe miejsca z wybranego obszaru (' + $ccs.Count + ' krajów).' }
      elseif ($ccs.Count -eq 1) { $txt = 'Losowe miejsca z kraju: ' + (Get-CountryPl $ccs[0]) }
      elseif ($ccs.Count -gt 1) { $txt = 'Losowe miejsca z ' + $ccs.Count + ' wybranych krajów.' }
      else { $txt = 'Losowe miejsca z całego świata.' }
    } else {
      $sum = 0; $none = @()
      foreach ($th in $sel) {
        if ($th -eq 'random') { continue }
        $n = Get-MatchCount $th $ccs $(if ($th -eq 'cities') { $mp } else { 0 })
        if ($n -gt 0) { $sum += $n } elseif ($cc) { $none += $Themes[$th].pl }
      }
      if ($sum -gt 0) {
        $txt = 'Pasujących miejsc: ' + $sum
        if ($nCont -gt 0 -and $nInd -eq 0 -and $nCont -eq 1) { $txt += ' (' + [string]$ContinentNames[[string]@(Get-SelCont)[0]] + ')' }
        elseif ($nCont -gt 0) { $txt += ' (w wybranych kontynentach i krajach)' }
        elseif ($ccs.Count -eq 1) { $txt += ' (w tym kraju)' } elseif ($ccs.Count -gt 1) { $txt += ' (w wybranych krajach)' } else { $txt += ' (na całym świecie)' }
        if ($sel.Count -gt 1) { $txt += ', kategorii: ' + $sel.Count }
        if ($sel -contains 'cities') { $txt += ', miasta od ' + $PopLabels[$trPop.Value] + ' mieszkańców' }
        if ($sel -contains 'random') { $txt += ' + losowe miejsca' }
        if ($none.Count -gt 0) { $txt += '. Bez miejsc w ' + $(if ($ccs.Count -gt 1) { 'wybranych krajach' } else { 'tym kraju' }) + ': ' + ($none -join ', ') + '.'; $col = $cAmber }
      } else {
        if ($ccs.Count -gt 1) { $txt = 'Brak takich miejsc w wybranych krajach. Pokażę losowe miejsca z tych krajów.' }
        else { $txt = 'Brak takich miejsc w tym kraju. Pokażę losowe miejsca z tego kraju.' }
        $col = $cAmber
      }
    }
  } catch { $txt = '' }
  if ($script:SchedOn) { return }
  $lblCount.Text = $txt; $lblCount.ForeColor = $col
}
function Update-ThemeButtons {
  foreach ($key in $script:ThemeBtns.Keys) {
    $b = $script:ThemeBtns[$key]
    if ($script:ThemesSel -contains $key) { $b.BackColor = $cAccent; $b.Font = Fnt 9.5 $true } else { $b.BackColor = $cOff; $b.Font = Fnt 9.5 $false }
  }
}
function Toggle-Theme($k) {
  if ($script:ThemesSel -contains $k) {
    if ($script:ThemesSel.Count -le 1) { return }   # at least one stays selected
    [void]$script:ThemesSel.Remove($k)
  } else { [void]$script:ThemesSel.Add($k) }
  Update-ThemeButtons; Update-CityLayout; Update-Count
}
function Set-Themes($list) {
  $script:ThemesSel.Clear()
  foreach ($k in $Themes.Keys) { if (@($list) -contains $k) { [void]$script:ThemesSel.Add($k) } }
  if ($script:ThemesSel.Count -eq 0) { [void]$script:ThemesSel.Add('random') }
  Update-ThemeButtons; Update-CityLayout; Update-Count
}
function Refresh-State {
  $mode = Get-Mode
  if ($mode -eq 'sat') {
    $lblState.Text = [string][char]0x25CF + '  Tapeta satelitarna: WŁĄCZONA'; $lblState.ForeColor = $cGreen
    $btnToggle.Text = 'Wyłącz (czarna tapeta)'
  } else {
    $lblState.Text = [string][char]0x25CF + '  Tapeta satelitarna: WYŁĄCZONA (czarna tapeta)'; $lblState.ForeColor = $cMuted
    $btnToggle.Text = 'Włącz tapetę satelitarną'
  }
  if ($script:ToggleUntil -and ((Get-Date) -ge $script:ToggleUntil)) { $btnToggle.Enabled = $true; $script:ToggleUntil = $null }
  try {
    $st = Get-Content -Path $StatusFile -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
    if ($st.caption) { $lblNow.Text = 'Teraz: ' + $st.caption } else { $lblNow.Text = 'Teraz: -' }
    if ($script:UiNote) { $lblNote.Text = $script:UiNote; $lblNote.ForeColor = $cGreen } else { $lblNote.Text = [string]$st.note; $lblNote.ForeColor = $cAmber }
  } catch {
    $lblNow.Text = 'Teraz: -'
    if ($script:UiNote) { $lblNote.Text = $script:UiNote; $lblNote.ForeColor = $cGreen } else { $lblNote.Text = '' }
  }
}
$lblSched = New-Lbl $pMain '' 130 102 350 20 (Fnt 8.5 $true) $cAmber
$lblSched.TextAlign = 'TopRight'

# ===== Personalizacja tab =====
$script:py = 6
function Add-Section($title) { [void](New-Lbl $pPers $title 20 $script:py 440 20 (Fnt 8.5 $true) $cMuted); $script:py += 22 }
function Add-Check($text) {
  $cb = New-Object System.Windows.Forms.CheckBox
  $cb.Text = $text; $cb.Location = Pt 20 $script:py; $cb.Size = Sz 440 24; $cb.ForeColor = $clrFg; $cb.BackColor = $cBg
  $pPers.Controls.Add($cb); $script:py += 28; return $cb
}
function Add-Combo($label, $items, $x, $w) {
  [void](New-Lbl $pPers $label 40 ($script:py + 3) ($x - 44) 22 (Fnt 9.5 $false) $clrFg)
  $cbx = New-Object System.Windows.Forms.ComboBox
  $cbx.DropDownStyle = 'DropDownList'; $cbx.Location = Pt $x $script:py; $cbx.Size = Sz $w 26
  $cbx.BackColor = $cCard; $cbx.ForeColor = $clrFg; $cbx.FlatStyle = 'Flat'
  foreach ($it in $items) { [void]$cbx.Items.Add($it) }
  $pPers.Controls.Add($cbx); $script:py += 32; return $cbx
}
Add-Section 'MINI-MAPA'
$chkMap = Add-Check 'Pokazuj małą mapę świata z kropką obok podpisu'
$script:py += 6; Add-Section 'TRYB NOCNY'
$chkNight = Add-Check 'Włącz tryb nocny'
[void](New-Lbl $pPers 'od' 40 ($script:py + 3) 30 22 (Fnt 9.5 $false) $clrFg)
$dtStart = New-Object System.Windows.Forms.DateTimePicker
$dtStart.Format = 'Custom'; $dtStart.CustomFormat = 'HH:mm'; $dtStart.ShowUpDown = $true; $dtStart.Location = Pt 72 $script:py; $dtStart.Size = Sz 80 26
$pPers.Controls.Add($dtStart)
[void](New-Lbl $pPers 'do' 166 ($script:py + 3) 30 22 (Fnt 9.5 $false) $clrFg)
$dtEnd = New-Object System.Windows.Forms.DateTimePicker
$dtEnd.Format = 'Custom'; $dtEnd.CustomFormat = 'HH:mm'; $dtEnd.ShowUpDown = $true; $dtEnd.Location = Pt 198 $script:py; $dtEnd.Size = Sz 80 26
$pPers.Controls.Add($dtEnd); $script:py += 32
$rbDark = New-Object System.Windows.Forms.RadioButton
$rbDark.Text = 'Przyciemniaj zdjęcia'; $rbDark.Location = Pt 40 $script:py; $rbDark.Size = Sz 420 24; $rbDark.ForeColor = $clrFg
$pPers.Controls.Add($rbDark); $script:py += 26
$rbBm = New-Object System.Windows.Forms.RadioButton
$rbBm.Text = 'Nocne światła miast (NASA Black Marble, szerszy widok)'; $rbBm.Location = Pt 40 $script:py; $rbBm.Size = Sz 420 24; $rbBm.ForeColor = $clrFg
$pPers.Controls.Add($rbBm); $script:py += 32
Add-Section 'HISTORIA'
$chkHist = Add-Check 'Zapamiętuj miejsca z ostatnich 5 minut (zakładka Historia)'
$script:py += 6; Add-Section 'CIEKAWOSTKA'
$chkFact = Add-Check 'Krótka ciekawostka z Wikipedii w podpisie'
$script:py += 6; Add-Section 'HARMONOGRAM'
$chkSched = Add-Check 'Włącz harmonogram (zastępuje ręczny wybór na zakładce Główne)'
$themeKeys = @('') + @($Themes.Keys)
$themeNames = @('(wybór ręczny)') + @($Themes.Keys | ForEach-Object { $Themes[$_].pl })
$script:DayCombos = @{}
foreach ($d in @(@('mon','Poniedziałek'), @('tue','Wtorek'), @('wed','Środa'), @('thu','Czwartek'), @('fri','Piątek'), @('sat','Sobota'), @('sun','Niedziela'))) {
  $script:DayCombos[$d[0]] = Add-Combo $d[1] $themeNames 170 280
  $script:py -= 2
}
$chkHourly = Add-Check 'Co godzinę inny kraj'
$script:py += 6; Add-Section 'WYGLĄD PODPISU'
$cbCorner = Add-Combo 'Róg ekranu' @('Lewy dolny','Prawy dolny','Lewy górny','Prawy górny') 170 280
$cbSize = Add-Combo 'Rozmiar' @('Mały','Średni','Duży') 170 280
[void](New-Lbl $pPers 'Krycie tła' 40 ($script:py + 6) 120 22 (Fnt 9.5 $false) $clrFg)
$trOp = New-Object System.Windows.Forms.TrackBar
$trOp.Minimum = 0; $trOp.Maximum = 100; $trOp.TickFrequency = 10; $trOp.Location = Pt 165 $script:py; $trOp.Size = Sz 230 40; $trOp.BackColor = $cBg
$pPers.Controls.Add($trOp)
$lblOp = New-Lbl $pPers '' 400 ($script:py + 6) 60 22 (Fnt 9.5 $false) $clrFg
$trOp.Add_ValueChanged({ try { $lblOp.Text = [string]$trOp.Value + ' %' } catch { try { Write-Log ('panel error (ValueChanged): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
$script:py += 44
$chkPolish = Add-Check 'Polskie nazwy (kraje, miasta, regiony; reszta w oryginale)'
$script:py += 6; Add-Section 'SKRÓTY KLAWISZOWE'
$chkHot = Add-Check 'Ctrl+Alt+→ następne,  Ctrl+Alt+B włącz/wyłącz,  Ctrl+Alt+P panel'
$script:py += 8
$btnSave2 = New-Object System.Windows.Forms.Button
$btnSave2.Text = 'Zapisz ustawienia'; $btnSave2.Location = Pt 20 $script:py; $btnSave2.Size = Sz 440 42; $btnSave2.Font = Fnt 11 $true
Style-Btn $btnSave2 $cAccent; $pPers.Controls.Add($btnSave2); $script:py += 50
$lblPersMsg = New-Lbl $pPers '' 20 $script:py 440 40 (Fnt 9 $false) $cGreen


# ===== Informacje tab =====
[void](New-Lbl $pInfo 'INFORMACJE O MIEJSCU' 20 6 460 20 (Fnt 8.5 $true) $cMuted)
$chkInfo = New-Object System.Windows.Forms.CheckBox
$chkInfo.Text = 'Pokazuj blok z informacjami obok podpisu'; $chkInfo.Location = Pt 20 30 ; $chkInfo.Size = Sz 440 26; $chkInfo.ForeColor = $clrFg; $chkInfo.Font = Fnt 10.5 $true
$pInfo.Controls.Add($chkInfo)
[void](New-Lbl $pInfo 'Zaznacz, które pozycje mają być widoczne:' 20 62 460 22 (Fnt 9.5 $false) $cMuted)
$script:InfoChecks = @{}
$iy = 88
foreach ($k in $InfoFields.Keys) {
  $cb = New-Object System.Windows.Forms.CheckBox
  $cb.Text = $InfoFields[$k]; $cb.Location = Pt 40 $iy; $cb.Size = Sz 420 24; $cb.ForeColor = $clrFg; $cb.BackColor = $cBg
  $pInfo.Controls.Add($cb); $script:InfoChecks[$k] = $cb; $iy += 28
}
$iy += 6
[void](New-Lbl $pInfo 'Pozycje bez danych dla danego miejsca są pomijane. Wysokość n.p.m. działa dla każdego zdjęcia. Dane o kraju (PKB, HDI, zabójstwa na 100 tys. mieszkańców) są krajowe, nie miejskie - to nie jest statystyka dla miasta. Źródła: Wikidata, Open-Meteo, Bank Światowy.' 20 $iy 460 84 (Fnt 9 $false) $cMuted)
$iy += 90
$btnSave3 = New-Object System.Windows.Forms.Button
$btnSave3.Text = 'Zapisz ustawienia'; $btnSave3.Location = Pt 20 $iy; $btnSave3.Size = Sz 440 42; $btnSave3.Font = Fnt 11 $true
Style-Btn $btnSave3 $cAccent; $pInfo.Controls.Add($btnSave3)
$lblInfoMsg = New-Lbl $pInfo '' 20 ($iy + 50) 440 40 (Fnt 9 $false) $cGreen

# ===== Historia tab =====
$lblHistInfo = New-Lbl $pHist '' 20 4 460 40 (Fnt 9.5 $false) $cMuted
$lv = New-Object System.Windows.Forms.ListView
$lv.View = 'Details'; $lv.FullRowSelect = $true; $lv.MultiSelect = $false; $lv.HideSelection = $false
$lv.Location = Pt 20 48; $lv.Size = Sz 460 470; $lv.BackColor = $cCard; $lv.ForeColor = $clrFg; $lv.BorderStyle = 'None'
[void]$lv.Columns.Add('Godzina', 70); [void]$lv.Columns.Add('Miejsce', 250); [void]$lv.Columns.Add('Współrzędne', 135)
$pHist.Controls.Add($lv)
$btnMaps = New-Object System.Windows.Forms.Button
$btnMaps.Text = 'Otwórz w Mapach Google'; $btnMaps.Location = Pt 20 528; $btnMaps.Size = Sz 224 42; $btnMaps.Font = Fnt 10 $true
Style-Btn $btnMaps $cAccent; $pHist.Controls.Add($btnMaps)
$btnAgain = New-Object System.Windows.Forms.Button
$btnAgain.Text = 'Ustaw ponownie jako tapetę'; $btnAgain.Location = Pt 256 528; $btnAgain.Size = Sz 224 42; $btnAgain.Font = Fnt 10 $false
Style-Btn $btnAgain $cOff; $pHist.Controls.Add($btnAgain)
$lblHistMsg = New-Lbl $pHist '' 20 578 460 40 (Fnt 9 $false) $cGreen
$script:HistStamp = -1; $script:HistItems = @()

function Get-SelHist { if ($lv.SelectedIndices.Count -eq 0) { return $null }; return $script:HistItems[$lv.SelectedIndices[0]] }
function Refresh-History($force) {
  if (-not $chkHist.Checked) {
    $lblHistInfo.Text = 'Historia jest wyłączona. Włącz ją w zakładce Personalizacja.'
    if ($lv.Items.Count) { $lv.Items.Clear() }; $script:HistItems = @(); $script:HistStamp = -1; return
  }
  $lblHistInfo.Text = 'Miejsca z ostatnich 5 minut (najnowsze na górze). Dwuklik otwiera Mapy Google.'
  $st = 0; try { if (Test-Path $script:HistoryFile) { $st = [System.IO.File]::GetLastWriteTimeUtc($script:HistoryFile).Ticks } } catch {}
  $now = [DateTimeOffset]::Now.ToUnixTimeSeconds()
  $items = @()
  try { if ($st) { $items = @((Get-Content $script:HistoryFile -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object { $_ }) } } catch {}
  $items = @($items | Where-Object { $_ -and $_.ts -and ($now - [long]$_.ts) -le 300 } | Sort-Object { [long]$_.ts } -Descending)
  $sig = [string]$st + ':' + $items.Count
  if (-not $force -and $sig -eq $script:HistStamp) { return }
  $script:HistStamp = $sig
  $sel = Get-SelHist
  $lv.BeginUpdate(); $lv.Items.Clear()
  foreach ($h in $items) {
    $it = New-Object System.Windows.Forms.ListViewItem([string]$h.time)
    [void]$it.SubItems.Add([string]$h.caption)
    [void]$it.SubItems.Add(('{0:F4}, {1:F4}' -f [double]$h.lat, [double]$h.lon).Replace(',', '.').Replace('. ', ', '))
    [void]$lv.Items.Add($it)
  }
  $lv.EndUpdate(); $script:HistItems = $items
  if ($sel) { for ($i = 0; $i -lt $items.Count; $i++) { if ($items[$i].ts -eq $sel.ts) { $lv.Items[$i].Selected = $true } } }
}
function Open-Maps($h) {
  if (-not $h) { $lblHistMsg.Text = 'Najpierw zaznacz miejsce na liście.'; return }
  $m = [int]([double]$h.zoom * 1000)
  $u = 'https://www.google.com/maps/@{0},{1},{2}m/data=!3m1!1e3' -f ([double]$h.lat).ToString('F5', $inv), ([double]$h.lon).ToString('F5', $inv), $m
  Start-Process $u
}
$btnMaps.Add_Click({ try { Open-Maps (Get-SelHist) } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
$lv.Add_DoubleClick({ try { Open-Maps (Get-SelHist) } catch { try { Write-Log ('panel error (DoubleClick): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
$btnAgain.Add_Click({
  try {
  $h = Get-SelHist
  if (-not $h) { $lblHistMsg.Text = 'Najpierw zaznacz miejsce na liście.'; return }
  if ((Get-Mode) -ne 'sat') { $lblHistMsg.Text = 'Tapeta jest wyłączona - najpierw ją włącz.'; return }
  ([ordered]@{ lat = $h.lat; lon = $h.lon; zoom = $h.zoom; caption = $h.caption; theme = $h.theme } | ConvertTo-Json) | Set-Content -Path $script:AgainFile -Encoding UTF8
  Start-Rotator
  New-Item -ItemType File -Path $SkipFile -Force | Out-Null
  $lblHistMsg.Text = 'Za chwilę ustawię: ' + $h.caption
  } catch { try { Write-Log ('panel error (Again): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})

function Show-Tab($k) {
  foreach ($key in $script:Tabs.Keys) {
    $script:Tabs[$key].Visible = ($key -eq $k)
    $script:TabBtns[$key].BackColor = $(if ($key -eq $k) { $cAccent } else { $cOff })
  }
  if ($k -eq 'hist') { Refresh-History $true }
}
function Load-Pers($c) {
  $chkMap.Checked = $c.minimap; $chkNight.Checked = $c.night.enabled
  $dtStart.Value = [datetime]::Today.Add([TimeSpan]::Parse($c.night.start)); $dtEnd.Value = [datetime]::Today.Add([TimeSpan]::Parse($c.night.end))
  $rbBm.Checked = ($c.night.mode -eq 'blackmarble'); $rbDark.Checked = -not $rbBm.Checked
  $chkHist.Checked = $c.history; $chkFact.Checked = $c.fact
  $chkSched.Checked = $c.schedule.enabled; $chkHourly.Checked = $c.schedule.hourlyCountry
  foreach ($d in $script:DayCombos.Keys) { $i = [array]::IndexOf($themeKeys, [string]$c.schedule.days.$d); if ($i -lt 0) { $i = 0 }; $script:DayCombos[$d].SelectedIndex = $i }
  $cbCorner.SelectedIndex = [array]::IndexOf(@('bl','br','tl','tr'), $c.caption.corner)
  $cbSize.SelectedIndex = [array]::IndexOf(@('s','m','l'), $c.caption.size)
  $trOp.Value = [int]$c.caption.opacity; $lblOp.Text = [string]$trOp.Value + ' %'
  $chkPolish.Checked = $c.caption.polish; $chkHot.Checked = $c.hotkeys
  $chkInfo.Checked = $c.info.enabled
  foreach ($k in $InfoFields.Keys) { $script:InfoChecks[$k].Checked = [bool]$c.info.fields.$k }
}
function Save-All {
  $c = Get-Config
  $c.themes = @($script:ThemesSel); $c.theme = [string]@($script:ThemesSel)[0]; $c.countries = @(Get-SelCC); $c.continents = @(Get-SelCont); $c.country = $(if (@(Get-SelCC).Count -gt 0) { [string]@(Get-SelCC)[0] } elseif (@(Get-SelFilter).Count -gt 0) { [string]@(Get-SelFilter)[0] } else { '' }); $c.interval = [int]$num.Value
  $c.minPop = Get-SelMinPop
  $c.minimap = $chkMap.Checked; $c.history = $chkHist.Checked; $c.fact = $chkFact.Checked; $c.hotkeys = $chkHot.Checked
  $c.night.enabled = $chkNight.Checked; $c.night.mode = $(if ($rbBm.Checked) { 'blackmarble' } else { 'dark' })
  $c.night.start = $dtStart.Value.ToString('HH:mm'); $c.night.end = $dtEnd.Value.ToString('HH:mm')
  $c.schedule.enabled = $chkSched.Checked; $c.schedule.hourlyCountry = $chkHourly.Checked
  foreach ($d in $script:DayCombos.Keys) { $i = $script:DayCombos[$d].SelectedIndex; if ($i -lt 0) { $i = 0 }; $c.schedule.days.$d = $themeKeys[$i] }
  $c.caption.corner = @('bl','br','tl','tr')[[math]::Max(0, $cbCorner.SelectedIndex)]
  $c.caption.size = @('s','m','l')[[math]::Max(0, $cbSize.SelectedIndex)]
  $c.caption.opacity = [int]$trOp.Value; $c.caption.polish = $chkPolish.Checked
  $c.info.enabled = $chkInfo.Checked
  foreach ($k in $InfoFields.Keys) { $c.info.fields.$k = $script:InfoChecks[$k].Checked }
  Save-ConfigObject $c
  try { Sync-Hotkeys $c.hotkeys } catch {}
  if (-not $c.history -and (Test-Path $script:HistoryFile)) { Remove-Item $script:HistoryFile -Force -ErrorAction SilentlyContinue }
  if ((Get-Mode) -eq 'sat') { Start-Rotator }
}
function Update-Sched {
  try {
    $c = Get-Config; Apply-Schedule $c
    if ($c.schedule.enabled) { $lblSched.Text = 'harmonogram aktywny'; $lblCount.Text = $c.schedNote; $lblCount.ForeColor = $cAmber; $script:SchedOn = $true }
    else { $lblSched.Text = ''; if ($script:SchedOn) { $script:SchedOn = $false; Update-Count } }
  } catch {}
}
$btnSave3.Add_Click({
 try {
  try { Save-All; $lblInfoMsg.Text = 'Zapisano. Zmiany zadziałają przy najbliższym zdjęciu.' } catch { $lblInfoMsg.Text = 'Błąd zapisu: ' + $_.Exception.Message }
 } catch { try { Write-Log ('panel error (Save): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$btnSave2.Add_Click({
 try {
  try { Save-All; $lblPersMsg.Text = 'Zapisano. Zmiany zadziałają przy najbliższym zdjęciu.' } catch { $lblPersMsg.Text = 'Błąd zapisu: ' + $_.Exception.Message }
  Update-Sched
 } catch { try { Write-Log ('panel error (Save): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})

$script:ToggleUntil = $null; $script:UiNote = ''; $script:UiNoteUntil = $null; $script:SchedOn = $false

$btnToggle.Add_Click({
  try {
  $btnToggle.Enabled = $false; $script:ToggleUntil = (Get-Date).AddSeconds(3)
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"{0}\launcher.vbs" toggle' -f $Dir) -WindowStyle Hidden
  } catch { try { Write-Log ('panel error (Toggle): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$btnApply.Add_Click({
 try {
  try {
    Save-All
    if ((Get-Mode) -eq 'sat') { Start-Rotator; $script:UiNote = 'Zapisano. Nowe zdjęcie za chwilę.' }
    else { $script:UiNote = 'Zapisano. Tapeta jest wyłączona - włącz ją, aby zobaczyć efekt.' }
  } catch { $script:UiNote = 'Błąd zapisu: ' + $_.Exception.Message }
  $script:UiNoteUntil = (Get-Date).AddSeconds(6)
  Refresh-State; Update-Sched
 } catch { try { Write-Log ('panel error (Apply): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$btnNext.Add_Click({
 try {
  if ((Get-Mode) -eq 'sat') {
    Start-Rotator
    New-Item -ItemType File -Path $SkipFile -Force | Out-Null
    $script:UiNote = 'Szukam następnego zdjęcia...'
  } else { $script:UiNote = 'Tapeta jest wyłączona - najpierw ją włącz.' }
  $script:UiNoteUntil = (Get-Date).AddSeconds(4)
  Refresh-State
 } catch { try { Write-Log ('panel error (Next): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$btnCountry.Add_Click({ try { Show-CountryPicker } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
$btnCountryClear.Add_Click({ try { $script:CCSel.Clear(); $script:ContSel.Clear(); Update-CountryButton; Update-Count } catch { try { Write-Log ('panel error (Click): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })

function Start-UpdaterProc($mode, $reopen) {
  $a = '-NoProfile -NoLogo -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $Dir 'updater.ps1') + '" -Mode ' + $mode + $(if ($reopen) { ' -ReopenPanel' } else { '' })
  Start-Process -FilePath 'powershell.exe' -ArgumentList $a -WindowStyle Hidden
}
function Set-UiNote($t, $sec) { $script:UiNote = $t; $script:UiNoteUntil = (Get-Date).AddSeconds($sec); Refresh-State }
$script:UpdPhase = ''; $script:UpdSince = $null
$btnUpd.Add_Click({
 try {
  if ($script:UpdPhase) { return }
  if (-not (Test-Path (Join-Path $Dir 'updater.ps1'))) { Set-UiNote 'Brak pliku aktualizatora.' 8; return }
  Remove-Item -LiteralPath (Join-Path $Dir 'update_status.json') -Force -ErrorAction SilentlyContinue
  $script:UpdPhase = 'check'; $script:UpdSince = Get-Date
  $btnUpd.Enabled = $false
  Set-UiNote 'Sprawdzam aktualizacje...' 60
  Start-UpdaterProc 'check' $false
 } catch { $btnUpd.Enabled = $true; $script:UpdPhase = ''; try { Write-Log ('panel error (Update): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$chkAuto.Add_CheckedChanged({
 try {
  # keep the file time, so the rotator does not treat this as a wallpaper setting change
  $t0 = $null; try { $t0 = [System.IO.File]::GetLastWriteTimeUtc($ConfigFile) } catch {}
  $c = Get-Config; $c.autoUpdate = $chkAuto.Checked; Save-ConfigObject $c
  if ($t0) { try { [System.IO.File]::SetLastWriteTimeUtc($ConfigFile, $t0) } catch {} }
 } catch { try { Write-Log ('panel error (AutoUpdate): ' + $_.Exception.Message) } catch {} }
})
function Poll-Update {
  if (-not $script:UpdPhase) { return }
  $st = $null
  try { $st = Get-Content -LiteralPath (Join-Path $Dir 'update_status.json') -Raw -ErrorAction Stop | ConvertFrom-Json } catch {}
  $age = ((Get-Date) - $script:UpdSince).TotalSeconds
  if (-not $st -or [string]$st.state -eq 'checking') {
    if ($age -gt 45) { $script:UpdPhase = ''; $btnUpd.Enabled = $true; Set-UiNote 'Nie udało się sprawdzić aktualizacji (brak internetu?).' 8 }
    return
  }
  $state = [string]$st.state
  if ($state -eq 'uptodate') {
    $script:UpdPhase = ''; $btnUpd.Enabled = $true
    Set-UiNote ('Masz aktualną wersję (' + $script:AppVer + ').') 8
  } elseif ($state -eq 'error') {
    $script:UpdPhase = ''; $btnUpd.Enabled = $true
    Set-UiNote 'Nie udało się sprawdzić aktualizacji (brak internetu?).' 8
  } elseif ($state -eq 'available') {
    $script:UpdPhase = ''
    $msg = 'Jest nowa wersja ' + [string]$st.latest + ' (masz ' + $script:AppVer + ').'
    if ([string]$st.notes) { $msg += [Environment]::NewLine + [Environment]::NewLine + [string]$st.notes }
    $msg += [Environment]::NewLine + [Environment]::NewLine + 'Zainstalować teraz? Panel zamknie się i otworzy ponownie.'
    $ans = [System.Windows.Forms.MessageBox]::Show($form, $msg, 'Aktualizacja tapety satelitarnej', [System.Windows.Forms.MessageBoxButtons]::YesNo, [System.Windows.Forms.MessageBoxIcon]::Question)
    if ($ans -eq [System.Windows.Forms.DialogResult]::Yes) {
      Set-UiNote 'Aktualizuję... panel za chwilę otworzy się ponownie.' 120
      Start-UpdaterProc 'install' $true
    } else { $btnUpd.Enabled = $true; Set-UiNote ('Dostępna wersja ' + [string]$st.latest + ' - zainstaluj ją później przyciskiem.') 8 }
  } else {
    if ($age -gt 90) { $script:UpdPhase = ''; $btnUpd.Enabled = $true }
  }
}

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1200
$timer.Add_Tick({
 try {
  if ($script:UiNoteUntil -and ((Get-Date) -ge $script:UiNoteUntil)) { $script:UiNote = ''; $script:UiNoteUntil = $null }
  Refresh-State
  Poll-Update
  $script:Tick++
  if ($script:Tick % 3 -eq 0) { Update-Sched }
  if ($script:Tabs['hist'].Visible) { Refresh-History $false }
 } catch { try { Write-Log ('panel error (Tick): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$script:Tick = 0

# --- load saved settings
$cfg = Get-Config
foreach ($c in @($cfg.countries)) { if ($c -and -not ($script:CCSel -contains $c)) { [void]$script:CCSel.Add($c) } }
foreach ($k in @($cfg.continents)) { if ($k -and -not ($script:ContSel -contains $k)) { [void]$script:ContSel.Add($k) } }
Update-CountryButton
$num.Value = [decimal]$cfg.interval
$bi = 0; $bd = [double]::MaxValue
for ($i = 0; $i -lt $PopSteps.Count; $i++) { $d = [math]::Abs([math]::Log([double]$cfg.minPop / $PopSteps[$i])); if ($d -lt $bd) { $bd = $d; $bi = $i } }
$trPop.Value = $bi; Update-PopLabel
Set-Themes $cfg.themes
Load-Pers $cfg
Show-Tab 'main'
Update-Sched
Refresh-State
$form.Add_Shown({
 try {
  $script:BaseTop = @($lblIntT.Top, $num.Top, $lblIntU.Top, $btnApply.Top, $btnNext.Top, $card2.Top, $btnUpd.Top, $chkAuto.Top)
  $script:BaseFormH = $form.ClientSize.Height; $script:BaseTabH = $pMain.Height
  Update-CityLayout
 } catch { try { Write-Log ('panel error (Shown): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} }
})
$timer.Start()
$form.Add_FormClosed({ try { $timer.Stop(); try { $pmx.ReleaseMutex() } catch {} } catch { try { Write-Log ('panel error (FormClosed): ' + $_.Exception.Message + ' @line ' + $_.InvocationInfo.ScriptLineNumber) } catch {} } })
[System.Windows.Forms.Application]::Run($form)
