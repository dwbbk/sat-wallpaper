# Target selection for SatWallpaper (dot-sourced by rotator.ps1 and panel.ps1). Requires common.ps1.
$DataDir    = Join-Path $Dir 'data'
$ConfigFile = Join-Path $Dir 'config.json'
$StatusFile = Join-Path $Dir 'status.json'
$SkipFile   = Join-Path $Dir 'skip.flag'
$inv = [System.Globalization.CultureInfo]::InvariantCulture
if (-not $rng) { $rng = New-Object System.Random }

# key -> label (PL), label (EN, used for captions without a name), data file, position jitter (fraction of view width)
$Themes = [ordered]@{
  random    = @{ pl = 'Losowo';             en = 'Random place';  file = $null;            jit = 0 }
  winter    = @{ pl = 'Zima, śnieg i lód';  en = 'Ice and snow';  file = 'winter.txt';     jit = 0.35 }
  mountains = @{ pl = 'Góry';               en = 'Mountains';     file = 'peaks.txt';      jit = 0.15 }
  airports  = @{ pl = 'Lotniska';           en = 'Airport';       file = 'airports.txt';   jit = 0 }
  coasts    = @{ pl = 'Wybrzeża';           en = 'Coastline';     file = 'coasts.txt';     jit = 0.25 }
  islands   = @{ pl = 'Wyspy';              en = 'Island';        file = 'islands.txt';    jit = 0.1 }
  deserts   = @{ pl = 'Pustynie';           en = 'Desert';        file = 'deserts.txt';    jit = 0.35 }
  cities    = @{ pl = 'Miasta';             en = 'City';          file = 'cities.txt';     jit = 0.12 }
  volcanoes = @{ pl = 'Wulkany';            en = 'Volcano';       file = 'volcanoes.txt';  jit = 0.12 }
  forests   = @{ pl = 'Lasy';               en = 'Forest';        file = 'forests.txt';    jit = 0.35 }
  water     = @{ pl = 'Rzeki i jeziora';    en = 'River or lake'; file = 'water.txt';      jit = 0.2 }
}

$script:HistoryFile = Join-Path $Dir 'history.json'
$script:AgainFile   = Join-Path $Dir 'again.json'
$script:Lang = 'en'; $script:Polish = $false
$DayKeys = @('sun','mon','tue','wed','thu','fri','sat')
$InfoFields = [ordered]@{ pop='Ludność'; density='Gęstość zaludnienia'; area='Powierzchnia'; elev='Wysokość n.p.m.'; time='Czas lokalny'; founded='Rok założenia'; mayor='Burmistrz / zarządca'; capital='Stolica kraju'; gdp='PKB per capita (kraj)'; hdi='HDI (kraj)'; homicide='Zabójstwa (kraj)' }
function New-DefaultConfig {
  return [pscustomobject]@{
    theme = 'random'; themes = @('random'); country = ''; countries = @(); continents = @(); interval = 20
    minimap = $false; history = $false; fact = $false; hotkeys = $false
    night = [pscustomobject]@{ enabled = $false; mode = 'dark'; start = '20:00'; end = '06:00' }
    schedule = [pscustomobject]@{ enabled = $false; hourlyCountry = $false; days = [pscustomobject]@{ mon=''; tue=''; wed=''; thu=''; fri=''; sat=''; sun='' } }
    caption = [pscustomobject]@{ corner = 'bl'; size = 'm'; opacity = 69; polish = $false }
    minPop = 100000
    autoUpdate = $true
    info = [pscustomobject]@{ enabled = $false; fields = [pscustomobject]@{ pop=$true; density=$true; area=$true; elev=$true; time=$true; founded=$false; mayor=$false; capital=$false; gdp=$false; hdi=$false; homicide=$false } }
  }
}
function Get-Config {
  $c = New-DefaultConfig
  try { $j = Get-Content -Path $ConfigFile -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json } catch { $j = $null }
  if ($j) {
    try {
      if ($j.theme -and $Themes.Contains([string]$j.theme)) { $c.theme = [string]$j.theme }
      $tl = @()
      if ($null -ne $j.themes) { $tl = @(@($j.themes) | ForEach-Object { [string]$_ } | Where-Object { $Themes.Contains($_) } | Select-Object -Unique) }
      if ($tl.Count -eq 0) { $tl = @($c.theme) }   # migrate old single theme
      $c.themes = @($Themes.Keys | Where-Object { $tl -contains $_ })
      $c.theme = $c.themes[0]
      if ($null -ne $j.countries) {
        # multi-country list (empty = whole world)
        $c.countries = @(@($j.countries) | ForEach-Object { ([string]$_).Trim().ToUpper() } | Where-Object { $_ -match '^[A-Z]{2}$' } | Select-Object -Unique)
      } elseif ($j.country) {
        # migrate old single-country setting
        $old = ([string]$j.country).Trim().ToUpper(); if ($old -match '^[A-Z]{2}$') { $c.countries = @($old) }
      }
      $c.country = if (@($c.countries).Count -gt 0) { [string]@($c.countries)[0] } else { '' }   # kept for older readers
      if ($null -ne $j.continents) {
        $c.continents = @(@($j.continents) | ForEach-Object { ([string]$_).Trim().ToUpper() } | Where-Object { $ContinentOrder -contains $_ } | Select-Object -Unique)
        $c.continents = @($ContinentOrder | Where-Object { $c.continents -contains $_ })
      }
      $i = [int]$j.interval; if ($i -ge 5 -and $i -le 3600) { $c.interval = $i }
      foreach ($k in 'minimap','history','fact','hotkeys') { if ($null -ne $j.$k) { $c.$k = [bool]$j.$k } }
      if ($j.night) {
        if ($null -ne $j.night.enabled) { $c.night.enabled = [bool]$j.night.enabled }
        if ($j.night.mode -in 'dark','blackmarble') { $c.night.mode = [string]$j.night.mode }
        foreach ($k in 'start','end') { if ([string]$j.night.$k -match '^\d{1,2}:\d{2}$') { $c.night.$k = [string]$j.night.$k } }
      }
      if ($j.schedule) {
        if ($null -ne $j.schedule.enabled) { $c.schedule.enabled = [bool]$j.schedule.enabled }
        if ($null -ne $j.schedule.hourlyCountry) { $c.schedule.hourlyCountry = [bool]$j.schedule.hourlyCountry }
        if ($j.schedule.days) { foreach ($d in $DayKeys) { $v = [string]$j.schedule.days.$d; if ($v -and $Themes.Contains($v)) { $c.schedule.days.$d = $v } } }
      }
      if ($j.caption) {
        if ($j.caption.corner -in 'bl','br','tl','tr') { $c.caption.corner = [string]$j.caption.corner }
        if ($j.caption.size -in 's','m','l') { $c.caption.size = [string]$j.caption.size }
        if ($null -ne $j.caption.opacity) { $o = [int]$j.caption.opacity; if ($o -ge 0 -and $o -le 100) { $c.caption.opacity = $o } }
        if ($null -ne $j.caption.polish) { $c.caption.polish = [bool]$j.caption.polish }
      }
      if ($null -ne $j.autoUpdate) { $c.autoUpdate = [bool]$j.autoUpdate }
      if ($null -ne $j.minPop) { try { $mp = [int]$j.minPop; if ($mp -ge 1000 -and $mp -le 100000000) { $c.minPop = $mp } } catch {} }
      if ($j.info) {
        if ($null -ne $j.info.enabled) { $c.info.enabled = [bool]$j.info.enabled }
        if ($j.info.fields) { foreach ($k in $InfoFields.Keys) { if ($null -ne $j.info.fields.$k) { $c.info.fields.$k = [bool]$j.info.fields.$k } } }
      }
    } catch {}
  }
  return $c
}
function Save-ConfigObject($c) {
  $c | Add-Member -NotePropertyName saved -NotePropertyValue (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') -Force
  ($c | ConvertTo-Json -Depth 6) | Set-Content -Path $ConfigFile -Encoding UTF8
}
function Save-Config($theme, $country, $interval) {
  $c = Get-Config; $c.theme = $theme; $c.themes = @($theme); $c.country = $country; $c.countries = @(if ($country) { $country }); $c.interval = [int]$interval
  Save-ConfigObject $c
}
# hourly country: countries with enough data for the theme, chosen deterministically per hour
$script:HourKey = ''; $script:HourCC = ''
function Get-HourlyCountry($theme, $allowed = @()) {
  $allowed = @($allowed | Where-Object { $_ })
  $key = $theme + (Get-Date -Format 'yyMMddHH') + '|' + ($allowed -join ',')
  if ($script:HourKey -eq $key) { return $script:HourCC }
  if ($theme -eq 'random') { $rows = Get-ThemeRows 'pool'; $col = 0; $min = 15 } else { $rows = Get-ThemeRows $theme; $col = 2; $min = 3 }
  if ($theme -eq 'cities') { $rows = Filter-Cities $rows $script:MinPop }
  $cnt = @{}
  foreach ($r in $rows) { $k = $r[$col]; if ($cnt.ContainsKey($k)) { $cnt[$k]++ } else { $cnt[$k] = 1 } }
  $cands = @($cnt.Keys | Where-Object { $cnt[$_] -ge $min -and $_ -ne 'AQ' } | Sort-Object)
  if ($theme -eq 'winter') { $cands = @($cnt.Keys | Where-Object { $cnt[$_] -ge $min } | Sort-Object) }
  if ($allowed.Count -gt 0) {
    # only among the countries selected in the panel; if none of them has enough data, pick among the selected ones anyway
    $fc = @($cands | Where-Object { $allowed -contains $_ })
    $cands = if ($fc.Count -gt 0) { $fc } else { @($allowed | Sort-Object) }
  }
  $cands = @($cands)
  $cc = ''
  if ($cands.Count -gt 0) { $cc = $cands[(New-Object System.Random ([int](Get-Date -Format 'yyMMddHH') % 2147483647)).Next($cands.Count)] }
  $script:HourKey = $key; $script:HourCC = $cc
  return $cc
}
function Apply-Schedule($cfg) {
  $cfg | Add-Member -NotePropertyName schedNote -NotePropertyValue '' -Force
  if (-not $cfg.schedule.enabled) { return }
  $plDays = @('niedziela','poniedziałek','wtorek','środa','czwartek','piątek','sobota')
  $di = [int](Get-Date).DayOfWeek
  $t = [string]$cfg.schedule.days.($DayKeys[$di])
  $parts = @()
  if ($t) { $cfg.theme = $t; $cfg.themes = @($t); $parts += ('dziś (' + $plDays[$di] + '): ' + $Themes[$t].pl) } else { $parts += ('dziś (' + $plDays[$di] + '): wybór ręczny') }
  if ($cfg.schedule.hourlyCountry) {
    $hl = @($cfg.themes)
  $hc = if ($hl -contains 'random' -or $hl.Count -eq 0) { 'random' } else { [string]$hl[0] }
  $cc = Get-HourlyCountry $hc @(Get-FilterCountries $cfg)
    if ($cc) { $cfg.country = $cc; $cfg.countries = @($cc); $cfg.continents = @(); $parts += ('kraj tej godziny: ' + (Get-CountryPl $cc)) }
  }
  $cfg.schedNote = 'Harmonogram aktywny: ' + ($parts -join ', ')
}
function Get-CountryName($cc) { if ($script:Polish) { return (Get-CountryPl $cc) } else { return (Get-CountryEn $cc) } }

$script:Countries = $null
function Get-Countries {
  if (-not $script:Countries) {
    $h = @{}
    foreach ($l in [System.IO.File]::ReadLines((Join-Path $DataDir 'countries.txt'), [System.Text.Encoding]::UTF8)) {
      $p = $l.Split('|'); if ($p.Length -ge 3) { $h[$p[0]] = @($p[1], $p[2]) }
    }
    $script:Countries = $h
  }
  return $script:Countries
}
# continents (GeoNames continent codes; Central America and the Caribbean are in North America)
$ContinentOrder = @('EU','AS','AF','NA','SA','OC','AN')
$ContinentNames = [ordered]@{ EU='Europa'; AS='Azja'; AF='Afryka'; NA='Ameryka Północna'; SA='Ameryka Południowa'; OC='Oceania'; AN='Antarktyda' }
$script:ContMap = $null
function Get-ContinentMap {
  if (-not $script:ContMap) {
    $h = @{}
    $f = Join-Path $DataDir 'continents.txt'
    if (Test-Path $f) { foreach ($l in [System.IO.File]::ReadLines($f, [System.Text.Encoding]::UTF8)) { $p = $l.Split('|'); if ($p.Length -ge 2) { $h[$p[0]] = $p[1] } } }
    $script:ContMap = $h
  }
  return $script:ContMap
}
function Get-ContinentOf($cc) { $m = Get-ContinentMap; if ($m.ContainsKey($cc)) { return $m[$cc] } else { return '' } }
# effective country set = individually selected countries + all countries of the selected continents (empty = whole world)
function Get-FilterCountries($cfg) {
  $out = New-Object System.Collections.ArrayList
  foreach ($x in @($cfg.countries)) { if ($x -and -not $out.Contains([string]$x)) { [void]$out.Add([string]$x) } }
  $conts = @(@($cfg.continents) | Where-Object { $_ })
  if ($conts.Count -gt 0) {
    $m = Get-ContinentMap
    foreach ($k in ($m.Keys | Sort-Object)) { if ($conts -contains $m[$k] -and -not $out.Contains($k)) { [void]$out.Add($k) } }
  }
  return [string[]]$out.ToArray()
}
function Get-CountryEn($cc) { $c = Get-Countries; if ($c.ContainsKey($cc)) { return $c[$cc][0] } else { return $cc } }
function Get-CountryPl($cc) { $c = Get-Countries; if ($c.ContainsKey($cc)) { return $c[$cc][1] } else { return $cc } }

$script:CacheKey = $null; $script:CacheRows = $null
$script:MinPop = 100000
$PopSteps = @(15000, 25000, 50000, 100000, 250000, 500000, 1000000, 5000000)
$PopLabels = @('15 tys.', '25 tys.', '50 tys.', '100 tys.', '250 tys.', '500 tys.', '1 mln', '5 mln')
function Set-MinPop($cfg) { if ($cfg -and $cfg.minPop) { $script:MinPop = [int]$cfg.minPop } }
# city rows: lat|lon|cc|zoom|name|sub|namePl|population ; rows without population are kept
function Filter-Cities($rows, $minPop) {
  $out = New-Object System.Collections.Generic.List[object]
  foreach ($r in $rows) {
    if ($r.Length -lt 8 -or -not $r[7]) { $out.Add($r); continue }
    $p = 0; if ([int]::TryParse($r[7], [ref]$p) -and $p -ge $minPop) { $out.Add($r) }
  }
  return ,$out.ToArray()
}
function Get-ThemeRows($key) {
  if ($script:CacheKey -ne $key) {
    $list = New-Object System.Collections.Generic.List[object]
    $file = if ($key -eq 'pool') { 'pool.txt' } else { $Themes[$key].file }
    foreach ($l in [System.IO.File]::ReadLines((Join-Path $DataDir $file), [System.Text.Encoding]::UTF8)) {
      $p = $l.Split('|')
      if ($key -eq 'pool') { if ($p.Length -ge 3) { $list.Add($p) } } elseif ($p.Length -ge 6) { $list.Add($p) }
    }
    $script:CacheRows = $list.ToArray(); $script:CacheKey = $key
  }
  return ,$script:CacheRows
}
# pool rows are cc|lat|lon ; theme rows are lat|lon|cc|zoom|name|sub
function Get-MatchCount($theme, $cc, $minPop = 0) {
  $set = @(@($cc) | ForEach-Object { [string]$_ } | Where-Object { $_ })
  if ($theme -eq 'random') {
    if ($set.Count -eq 0) { return -1 }
    $rows = Get-ThemeRows 'pool'
    return @($rows | Where-Object { $set -contains $_[0] }).Count
  }
  $rows = Get-ThemeRows $theme
  if ($theme -eq 'cities' -and $minPop -gt 0) { $rows = Filter-Cities $rows $minPop }
  if ($set.Count -eq 0) { return $rows.Count }
  return @($rows | Where-Object { $set -contains $_[2] }).Count
}
# Polish country list for notes: "Polska, Czechy i Słowacja"
function Format-CountryList($ccs) {
  $n = @(@($ccs) | ForEach-Object { Get-CountryPl $_ })
  if ($n.Count -gt 6) { return (($n[0..4] -join ', ') + ' i ' + ($n.Count - 5) + ' innych') }
  if ($n.Count -le 1) { return ($n -join '') }
  return (($n[0..($n.Count-2)] -join ', ') + ' i ' + $n[$n.Count-1])
}

$script:Recent = New-Object System.Collections.ArrayList
function Pick-Row($rows) {
  $r = $null
  for ($t = 0; $t -lt 8; $t++) {
    $r = $rows[$rng.Next($rows.Count)]
    $k = $r[0] + ',' + $r[1]
    if (-not $script:Recent.Contains($k)) { break }
  }
  [void]$script:Recent.Add($r[0] + ',' + $r[1])
  if ($script:Recent.Count -gt 60) { $script:Recent.RemoveAt(0) }
  return $r
}

$script:UA = 'SatWallpaper/1.1 (personal desktop wallpaper rotator)'
function Get-Reverse($lat, $lon) {
  $url = 'https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=10&accept-language={2}&lat={0}&lon={1}' -f $lat.ToString('F5', $inv), $lon.ToString('F5', $inv), $script:Lang
  $res = $null
  try { $res = Invoke-RestMethod -Uri $url -UserAgent $script:UA -TimeoutSec 15 } catch { Write-Log ('geocode error: ' + $_.Exception.Message) }
  Start-Sleep -Milliseconds 1100   # Nominatim: max 1 request/second
  if ($res -and $res.address -and $res.address.country) { return $res.address }
  return $null
}
function Format-PlaceName($a, $withCountry) {
  $local = $null
  foreach ($k in 'city','town','village','municipality','hamlet','suburb','county','state_district') { if ($a.$k) { $local = $a.$k; break } }
  $parts = @()
  if ($local) { $parts += $local }
  if ($a.state -and ($a.state -ne $local)) { $parts += $a.state }
  if ($withCountry) { $parts += $a.country }
  return ($parts -join ', ')
}

# rough land boxes for world-random mode: lonMin, lonMax, latMin, latMax
$script:Boxes = @( @(-168,-55,25,70), @(-118,-83,14,32), @(-81,-35,-55,12), @(-10,40,36,70), @(-17,50,-34,35), @(40,140,5,70), @(114,153,-39,-11) )
$script:BoxAreas = @(); $script:BoxTot = 0.0
foreach ($b in $script:Boxes) { $a = ($b[1]-$b[0]) * ($b[3]-$b[2]); $script:BoxAreas += $a; $script:BoxTot += $a }
function Get-RandomPoint {
  $r = $rng.NextDouble() * $script:BoxTot
  $pick = $script:Boxes[$script:Boxes.Count-1]
  for ($i = 0; $i -lt $script:Boxes.Count; $i++) {
    if ($r -lt $script:BoxAreas[$i]) { $pick = $script:Boxes[$i]; break }
    $r -= $script:BoxAreas[$i]
  }
  return @(($pick[2] + $rng.NextDouble() * ($pick[3]-$pick[2])), ($pick[0] + $rng.NextDouble() * ($pick[1]-$pick[0])))
}
function New-Target($lat, $lon, $zoom, $caption, $cc, $note, $theme) {
  return [pscustomobject]@{ Lat = $lat; Lon = $lon; Zoom = $zoom; Caption = $caption; CC = $cc; Note = $note; Theme = $theme }
}
function Select-WorldRandom($note) {
  for ($i = 0; $i -lt 8; $i++) {
    if ((Get-Mode) -ne 'sat') { return $null }
    $pt = Get-RandomPoint
    $a = Get-Reverse $pt[0] $pt[1]
    if ($a) {
      $z = 10 + $rng.NextDouble() * 32
      return (New-Target $pt[0] $pt[1] $z (Format-PlaceName $a $true) ([string]$a.country_code).ToUpper() $note 'random')
    }
  }
  return $null
}
function Select-CountryRandom($cc, $note) {
  $rows = @((Get-ThemeRows 'pool') | Where-Object { $_[0] -eq $cc })
  if ($rows.Count -eq 0) { return $null }
  $big = $rows.Count -ge 100
  $j = if ($big) { 0.25 } else { 0.05 }
  $z = 10 + $rng.NextDouble() * 32
  for ($i = 0; $i -lt 4; $i++) {
    if ((Get-Mode) -ne 'sat') { return $null }
    $r = Pick-Row $rows
    $lat = [double]::Parse($r[1], $inv) + ($rng.NextDouble() - 0.5) * 2 * $j
    $lon = [double]::Parse($r[2], $inv) + ($rng.NextDouble() - 0.5) * 2 * $j / [math]::Max(0.2, [math]::Cos($lat * [math]::PI / 180))
    $a = Get-Reverse $lat $lon
    if ($a -and (([string]$a.country_code).ToUpper() -eq $cc)) {
      return (New-Target $lat $lon $z (Format-PlaceName $a $true) $cc $note 'random')
    }
  }
  # fallback: the unjittered pool point is inside the country by construction
  $r = Pick-Row $rows
  return (New-Target ([double]::Parse($r[1], $inv)) ([double]::Parse($r[2], $inv)) $z (Get-CountryName $cc) $cc $note 'random')
}
function Select-Target($cfg) {
  $ccs = @(Get-FilterCountries $cfg)
  if ($ccs.Count -eq 0 -and $null -eq $cfg.countries -and $cfg.country) { $ccs = @([string]$cfg.country) }
  # one of the selected countries, equal chance per country
  $cc = if ($ccs.Count -gt 0) { [string]$ccs[$rng.Next($ccs.Count)] } else { '' }
  $note = ''
  Set-MinPop $cfg
  $sel = @($cfg.themes | Where-Object { $_ -and $Themes.Contains([string]$_) })
  if ($sel.Count -eq 0) { $sel = @([string]$cfg.theme) }
  # equal weight per selected theme; avoid picking the same theme twice in a row when there is a choice
  $theme = [string]$sel[$rng.Next($sel.Count)]
  if ($sel.Count -gt 1) {
    for ($k = 0; $k -lt 4 -and $theme -eq $script:LastTheme; $k++) { $theme = [string]$sel[$rng.Next($sel.Count)] }
  }
  $script:LastTheme = $theme
  if ($theme -ne 'random') {
    $rows = Get-ThemeRows $theme
    if ($theme -eq 'cities') { $rows = Filter-Cities $rows $script:MinPop }
    if ($ccs.Count -gt 0) {
      $f = @($rows | Where-Object { $ccs -contains $_[2] })
      if ($f.Count -eq 0) {
        # none in this country: try the other selected themes before falling back to random places in the country
        $alt = @($sel | Where-Object { $_ -ne $theme -and $_ -ne 'random' } | Sort-Object { $rng.Next() })
        $found = $false
        foreach ($a in $alt) {
          $ar = Get-ThemeRows $a
          if ($a -eq 'cities') { $ar = Filter-Cities $ar $script:MinPop }
          $af = @($ar | Where-Object { $ccs -contains $_[2] })
          if ($af.Count -gt 0) { $theme = $a; $rows = $af; $found = $true; break }
        }
        if (-not $found) {
          if ($ccs.Count -gt 1) { $note = ("Brak miejsc typu '{0}' w wybranych krajach: {1}. Pokazuję losowe miejsca z tych krajów." -f $Themes[$theme].pl, (Format-CountryList $ccs)) }
          else { $note = ("Brak miejsc typu '{0}' w kraju: {1}. Pokazuję losowe miejsca z tego kraju." -f $Themes[$theme].pl, (Get-CountryPl $cc)) }
          $theme = 'random'
        }
      } else { $rows = $f }
    }
    if ($theme -ne 'random') {
      $r = Pick-Row $rows
      $lat = [double]::Parse($r[0], $inv); $lon = [double]::Parse($r[1], $inv)
      $rcc = $r[2]; $zoom = [double]::Parse($r[3], $inv) * (0.85 + 0.3 * $rng.NextDouble())
      $jit = [double]$Themes[$theme].jit
      if ($jit -gt 0) {
        $lat += ($rng.NextDouble() - 0.5) * 2 * $jit * $zoom / 111.32 * 0.5625
        $lon += ($rng.NextDouble() - 0.5) * 2 * $jit * $zoom / (111.32 * [math]::Max(0.2, [math]::Cos($lat * [math]::PI / 180)))
      }
      $name = $r[4]; $sub = $r[5]
      if ($script:Polish -and $r.Length -ge 7 -and $r[6]) { $name = $r[6] }
      if ($name) {
        $cap = $name
        if ($sub -and -not $name.Contains($sub)) { $cap += ' (' + $sub + ')' }
        $cap += ', ' + (Get-CountryName $rcc)
      } else {
        $a = Get-Reverse $lat $lon
        if ($a) { $cap = Format-PlaceName $a $true } else { $lbl = if ($script:Polish) { $Themes[$theme].pl } else { $Themes[$theme].en }; $cap = $lbl + ', ' + (Get-CountryName $rcc) }
      }
      $t = New-Target $lat $lon $zoom $cap $rcc $note $theme
      $t | Add-Member -NotePropertyName Title -NotePropertyValue $r[4] -Force
      $t | Add-Member -NotePropertyName RowKey -NotePropertyValue ($r[0] + '|' + $r[1]) -Force
      $t | Add-Member -NotePropertyName Sub -NotePropertyValue $r[5] -Force
      $t | Add-Member -NotePropertyName TitlePl -NotePropertyValue $(if ($r.Length -ge 7) { $r[6] } else { '' }) -Force
      return $t
    }
  }
  if ($cc) {
    $t = Select-CountryRandom $cc $note
    if (-not $t -and $ccs.Count -gt 1) {
      foreach ($o in @($ccs | Where-Object { $_ -ne $cc } | Sort-Object { $rng.Next() })) { $t = Select-CountryRandom $o $note; if ($t) { break } }
    }
    if ($t) { return $t }
    if ($ccs.Count -gt 1) { $note = ("Brak danych dla wybranych krajów: {0}. Pokazuję losowe miejsca ze świata." -f (Format-CountryList $ccs)) }
    else { $note = ("Brak danych dla kraju: {0}. Pokazuję losowe miejsca ze świata." -f (Get-CountryPl $cc)) }
  }
  return (Select-WorldRandom $note)
}
