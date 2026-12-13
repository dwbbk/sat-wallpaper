. "$PSScriptRoot\common.ps1"
. "$PSScriptRoot\targets.ps1"
$PrepMode = [bool]$env:SATWP_PREP
if (-not $env:SATWP_TEST -and -not $PrepMode) {
  $created = $false
  $mx = New-Object System.Threading.Mutex($true, 'Local\SatWallpaperRotator', [ref]$created)
  if (-not $created) { exit }
  $PID | Set-Content -Path $PidFile -Encoding ASCII
}
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
[void][Sat.Win]::SetProcessDPIAware()
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

function Write-Status($caption, $note, $theme, $sched) {
  try {
    $o = [ordered]@{ caption = $caption; note = $note; theme = $theme; sched = $sched; time = (Get-Date -Format 'HH:mm:ss'); pid = $PID }
    ($o | ConvertTo-Json) | Set-Content -Path $StatusFile -Encoding UTF8
  } catch {}
}
function Format-Coord($lat, $lon) {
  $ns = if ($lat -ge 0) { 'N' } else { 'S' }
  $ew = if ($lon -ge 0) { 'E' } else { 'W' }
  $deg = [string][char]0xB0
  return ('{0}{3} {1}, {2}{3} {4}' -f [math]::Abs($lat).ToString('F4',$inv), $ns, [math]::Abs($lon).ToString('F4',$inv), $deg, $ew)
}
function Test-Night($n) {
  $now = (Get-Date).TimeOfDay
  $s = [TimeSpan]::Parse($n.start); $e = [TimeSpan]::Parse($n.end)
  if ($s -le $e) { return ($now -ge $s -and $now -lt $e) }
  return ($now -ge $s -or $now -lt $e)
}
# --- Wikipedia fact (pl first, then en); silent on failure
function Get-TitleExtract($lang, $title) {
  if (-not $title) { return '' }
  try {
    $u = "https://$lang.wikipedia.org/w/api.php?action=query&format=json&redirects=1&prop=extracts&exintro=1&explaintext=1&exsentences=1&titles=" + [uri]::EscapeDataString($title)
    $r = Invoke-RestMethod -Uri $u -UserAgent $script:UA -TimeoutSec 8
    foreach ($p in $r.query.pages.PSObject.Properties) {
      $x = [string]$p.Value.extract
      if ($x.Length -gt 20 -and $x -notmatch 'may refer to|może oznaczać|może dotyczyć') { return $x }
    }
  } catch {}
  return ''
}
function Short-Fact($x) {
  for ($i = 0; $i -lt 3; $i++) { $x = [regex]::Replace($x, '\s*[\(\[][^\(\)\[\]]*[\)\]]', '') }
  $x = ($x -replace '\s+', ' ').Trim()
  if ($x.Length -gt 110) { $cut = $x.Substring(0, 110); $sp = $cut.LastIndexOf(' '); if ($sp -gt 60) { $cut = $cut.Substring(0, $sp) }; $x = $cut.TrimEnd(',', ';', ':', ' ') + [string][char]0x2026 }
  return $x
}
function Get-Fact($lat, $lon, $title, $titlePl) {
  # 1) article named like the place (dataset places), 2) nearest article (geosearch)
  $x = Get-TitleExtract 'pl' $titlePl
  if (-not $x -and $title -and $title -ne $titlePl) { $x = Get-TitleExtract 'pl' $title }
  if (-not $x) { $x = Get-TitleExtract 'en' $title }
  if ($x) { return (Short-Fact $x) }
  foreach ($lang in 'pl','en') {
    try {
      $u = "https://$lang.wikipedia.org/w/api.php?action=query&format=json&generator=geosearch&ggscoord={0}%7C{1}&ggsradius=10000&ggslimit=6&prop=extracts%7Ccoordinates&exintro=1&explaintext=1&exsentences=1&exlimit=6" -f $lat.ToString('F5',$inv), $lon.ToString('F5',$inv)
      $r = Invoke-RestMethod -Uri $u -UserAgent $script:UA -TimeoutSec 8
      if (-not $r.query -or -not $r.query.pages) { continue }
      $pages = @($r.query.pages.PSObject.Properties | ForEach-Object { $_.Value } | Where-Object { $_.extract -and $_.extract.Length -gt 20 })
      if ($pages.Count -eq 0) { continue }
      $best = $null
      if ($title) { $best = $pages | Where-Object { $title.Contains([string]$_.title) -or ([string]$_.title).Contains($title) } | Select-Object -First 1 }
      if (-not $best) { $best = $pages | Sort-Object { [int]$_.index } | Select-Object -First 1 }
      $x = [string]$best.extract
      for ($i = 0; $i -lt 3; $i++) { $x = [regex]::Replace($x, '\s*[\(\[][^\(\)\[\]]*[\)\]]', '') }
      $x = ($x -replace '\s+', ' ').Trim()
      if ($x.Length -gt 110) { $cut = $x.Substring(0, 110); $sp = $cut.LastIndexOf(' '); if ($sp -gt 60) { $cut = $cut.Substring(0, $sp) }; $x = $cut.TrimEnd(',', ';', ':', ' ') + [string][char]0x2026 }
      return $x
    } catch {}
  }
  return ''
}
function Add-History($t) {
  try {
    $now = [DateTimeOffset]::Now.ToUnixTimeSeconds()
    $list = @()
    if (Test-Path $script:HistoryFile) { $list = @((Get-Content $script:HistoryFile -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object { $_ }) }
    $list = @($list | Where-Object { $_ -and $_.ts -and ($now - [long]$_.ts) -le 300 })
    $list += [pscustomobject]@{ ts = $now; time = (Get-Date -Format 'HH:mm:ss'); caption = $t.Caption; lat = [math]::Round($t.Lat, 5); lon = [math]::Round($t.Lon, 5); zoom = [math]::Round($t.Zoom, 1); theme = $t.Theme }
    (ConvertTo-Json -InputObject @($list) -Depth 3) | Set-Content -Path $script:HistoryFile -Encoding UTF8
  } catch { Write-Log ('history error: ' + $_.Exception.Message) }
}

# ================= place info (Informacje o miejscu) =================
$script:CityInfo = $null; $script:CityList = $null; $script:CountryInfo = $null; $script:TzMap = $null
$script:WdCache = @{}
$nfi = New-Object System.Globalization.NumberFormatInfo
$nfi.NumberGroupSeparator = ' '; $nfi.NumberDecimalSeparator = ','; $nfi.NumberGroupSizes = @(3)
function Fmt-Int($n) { return ([math]::Round([double]$n)).ToString('#,0', $nfi) }
function Fmt-Dec($n, $d) { return ([double]$n).ToString('#,0.' + ('0' * $d), $nfi) }
function Load-InfoData {
  if ($script:CityInfo) { return }
  $ci = @{}; $list = New-Object System.Collections.Generic.List[object]
  foreach ($l in [System.IO.File]::ReadLines((Join-Path $DataDir 'cityinfo.txt'), [System.Text.Encoding]::UTF8)) {
    $p = $l.Split('|'); if ($p.Length -lt 9) { continue }
    $ci[$p[0] + '|' + $p[1]] = $p
    $list.Add(@([double]::Parse($p[0], $inv), [double]::Parse($p[1], $inv), $p[8]))
  }
  $script:CityInfo = $ci; $script:CityList = $list.ToArray()
  $co = @{}
  foreach ($l in [System.IO.File]::ReadLines((Join-Path $DataDir 'countryinfo.txt'), [System.Text.Encoding]::UTF8)) { $p = $l.Split('|'); if ($p.Length -ge 8) { $co[$p[0]] = $p } }
  $script:CountryInfo = $co
  $tm = @{}
  foreach ($l in [System.IO.File]::ReadLines((Join-Path $DataDir 'tzmap.txt'))) { $p = $l.Split('|'); if ($p.Length -ge 2) { $tm[$p[0]] = $p[1] } }
  $script:TzMap = $tm
}
function Get-WikiQid($lat, $lon, $caption) {
  $name = ([string]$caption).Split(',')[0].Trim()
  if (-not $name) { return $null }
  try {
    $u = "https://en.wikipedia.org/w/api.php?action=query&format=json&generator=geosearch&ggscoord={0}%7C{1}&ggsradius=6000&ggslimit=10&prop=pageprops&ppprop=wikibase_item" -f $lat.ToString('F5',$inv), $lon.ToString('F5',$inv)
    $r = Invoke-RestMethod -Uri $u -UserAgent $script:UA -TimeoutSec 8
    if (-not $r.query) { return $null }
    foreach ($p in $r.query.pages.PSObject.Properties) {
      $ti = [string]$p.Value.title; $q = [string]$p.Value.pageprops.wikibase_item
      if (-not $q) { continue }
      if ($ti.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $name.IndexOf($ti, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $q }
    }
  } catch {}
  return $null
}
function Get-WdClaims($qid) {
  if ($script:WdCache.ContainsKey($qid)) { return $script:WdCache[$qid] }
  $res = @{}
  try {
    $r = Invoke-RestMethod -Uri "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=claims&ids=$qid" -UserAgent $script:UA -TimeoutSec 8
    $cl = $r.entities.$qid.claims
    if ($cl.P1082) {
      $best = $null; $bt = ''
      foreach ($s in $cl.P1082) {
        $t = ''; if ($s.qualifiers.P585) { $t = [string]$s.qualifiers.P585[0].datavalue.value.time }
        if (-not $best -or $t -gt $bt) { $best = $s; $bt = $t }
      }
      $res.pop = [double]($best.mainsnak.datavalue.value.amount); if ($bt) { $res.popy = $bt.Substring(1, 4) }
    }
    if ($cl.P2046) {
      $v = $cl.P2046[0].mainsnak.datavalue.value; $a = [double]$v.amount; $unit = ([string]$v.unit).Split('/')[-1]
      switch ($unit) { 'Q712226' { } 'Q25343' { $a = $a / 1e6 } 'Q35852' { $a = $a / 100 } 'Q232291' { $a = $a * 2.58999 } default { $a = $null } }
      if ($a) { $res.area = $a }
    }
    if ($cl.P2044) { $v = $cl.P2044[0].mainsnak.datavalue.value; if (([string]$v.unit).EndsWith('Q11573')) { $res.elev = [double]$v.amount } }
    if ($cl.P571) { $tm = [string]$cl.P571[0].mainsnak.datavalue.value.time; if ($tm -match '^([+-])0*(\d+)-') { $res.inc = $(if ($Matches[1] -eq '-') { '-' } else { '' }) + $Matches[2] } }
  } catch {}
  $script:WdCache[$qid] = $res
  return $res
}
function Get-OpenMeteoElev($lat, $lon) {
  try {
    $r = Invoke-RestMethod -Uri ("https://api.open-meteo.com/v1/elevation?latitude={0}&longitude={1}" -f $lat.ToString('F4',$inv), $lon.ToString('F4',$inv)) -UserAgent $script:UA -TimeoutSec 8
    if ($r.elevation) { return [double]@($r.elevation)[0] }
  } catch {}
  return $null
}
function Get-LocalTimeText($lat, $lon, $iana) {
  $win = $null
  if ($iana -and $script:TzMap.ContainsKey($iana)) { $win = $script:TzMap[$iana] }
  elseif (-not $iana) {
    $bd = 400.0
    foreach ($c in $script:CityList) {
      $dy = ($c[0] - $lat) * 111.32; $dx = ($c[1] - $lon) * 111.32 * [math]::Cos($lat * [math]::PI / 180)
      $d = [math]::Sqrt($dx*$dx + $dy*$dy)
      if ($d -lt $bd) { $bd = $d; $iana = $c[2] }
    }
    if ($iana -and $script:TzMap.ContainsKey($iana)) { $win = $script:TzMap[$iana] }
  }
  try {
    if ($win) {
      $tz = [TimeZoneInfo]::FindSystemTimeZoneById($win)
      $now = [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $tz)
      $off = $tz.GetUtcOffset([DateTime]::UtcNow)
      $sg = if ($off.TotalMinutes -ge 0) { '+' } else { '-' }
      $o = [math]::Abs($off.Hours).ToString() + $(if ($off.Minutes -ne 0) { ':' + [math]::Abs($off.Minutes).ToString('00') } else { '' })
      return ('{0} (UTC{1}{2})' -f $now.ToString('HH:mm'), $sg, $o)
    }
  } catch {}
  # fallback: approximate from longitude
  $h = [math]::Round($lon / 15.0)
  $now = [DateTime]::UtcNow.AddHours($h)
  return ('{0} (UTC{1}{2}, w przybliżeniu)' -f $now.ToString('HH:mm'), $(if ($h -ge 0) { '+' } else { '-' }), [math]::Abs($h))
}
function Get-PlaceInfo($t, $cfg) {
  $f = $cfg.info.fields
  $out = New-Object System.Collections.ArrayList
  try {
    Load-InfoData
    $city = $null
    if ($t.RowKey -and $t.Theme -eq 'cities' -and $script:CityInfo.ContainsKey($t.RowKey)) { $city = $script:CityInfo[$t.RowKey] }
    $pop = $null; $popy = ''; $area = $null; $elev = $null; $inc = ''; $mayor = ''; $iana = ''
    if ($city) {
      if ($city[2]) { $pop = [double]$city[2] }; $popy = $city[3]
      if ($city[4]) { $area = [double]::Parse($city[4], $inv) }
      if ($city[5]) { $elev = [double]::Parse($city[5], $inv) }
      $inc = $city[6]; $mayor = $city[7]; $iana = $city[8]
    } elseif ($f.pop -or $f.density -or $f.area -or $f.founded -or $f.elev) {
      $qid = Get-WikiQid $t.Lat $t.Lon $t.Caption
      if ($qid) {
        $wd = Get-WdClaims $qid
        if ($wd.pop) { $pop = $wd.pop; $popy = [string]$wd.popy }
        if ($wd.area) { $area = $wd.area }
        if ($wd.elev) { $elev = $wd.elev }
        if ($wd.inc) { $inc = $wd.inc }
      }
    }
    if ($null -eq $elev -and $f.elev) {
      if ([string]$t.Sub -match '^(\d+) m$') { $elev = [double]$Matches[1] } else { $elev = Get-OpenMeteoElev $t.Lat $t.Lon }
    }
    if ($f.pop -and $pop) { $s = Fmt-Int $pop; if ($popy -and $popy -ne '0000') { $s += " ($popy)" }; [void]$out.Add(@('Ludność', $s)) }
    if ($f.density -and $pop -and $area -and $area -gt 0) { [void]$out.Add(@('Gęstość zaludnienia', ((Fmt-Int ($pop / $area)) + ' os./km' + [string][char]0xB2))) }
    if ($f.area -and $area) { $d = if ($area -lt 10) { 1 } else { 0 }; [void]$out.Add(@('Powierzchnia', ((Fmt-Dec $area $d) + ' km' + [string][char]0xB2))) }
    if ($f.elev -and $null -ne $elev) { [void]$out.Add(@('Wysokość n.p.m.', ((Fmt-Int $elev) + ' m'))) }
    if ($f.time) { [void]$out.Add(@('Czas lokalny', (Get-LocalTimeText $t.Lat $t.Lon $iana))) }
    if ($f.founded -and $inc) { $yy = [int]$inc; $s = if ($yy -lt 0) { ([string](-$yy)) + ' p.n.e.' } else { [string]$yy }; [void]$out.Add(@('Rok założenia', $s)) }
    if ($f.mayor -and $mayor) { [void]$out.Add(@('Burmistrz / zarządca', $mayor)) }
    $cc = [string]$t.CC
    if ($cc -and $script:CountryInfo.ContainsKey($cc)) {
      $ci = $script:CountryInfo[$cc]
      if ($f.capital -and $ci[1]) { [void]$out.Add(@('Stolica kraju', $ci[1])) }
      if ($f.gdp -and $ci[2]) { $s = (Fmt-Int $ci[2]) + ' USD'; if ($ci[3]) { $s += " ($($ci[3]))" }; [void]$out.Add(@('PKB per capita (kraj)', $s)) }
      if ($f.hdi -and $ci[4]) { $s = ([double]::Parse($ci[4], $inv)).ToString('0.000', $nfi); if ($ci[5]) { $s += " ($($ci[5]))" }; [void]$out.Add(@('HDI (kraj)', $s)) }
      if ($f.homicide -and $ci[6]) { $s = (Fmt-Dec ([double]::Parse($ci[6], $inv)) 1) + '/100 tys.'; if ($ci[7]) { $s += " ($($ci[7]))" }; [void]$out.Add(@('Zabójstwa (kraj)', $s)) }
    }
  } catch { Write-Log ('info error: ' + $_.Exception.Message) }
  return ,@($out)
}

$script:MapImg = $null
function Get-MapImage {
  if (-not $script:MapImg) { $p = Join-Path $DataDir 'worldmap.png'; if (Test-Path $p) { $script:MapImg = [System.Drawing.Image]::FromFile($p) } }
  return $script:MapImg
}

# returns $true when a new wallpaper was set
function New-Wallpaper($t, $cfg) {
  $scr = [System.Windows.Forms.Screen]::PrimaryScreen
  $W = $scr.Bounds.Width; $H = $scr.Bounds.Height
  $aspect = $W / $H
  $night = $cfg.night.enabled -and (Test-Night $cfg.night)
  $bm = $night -and ($cfg.night.mode -eq 'blackmarble')
  $bytes = $null; $src = 'esri'
  if ($bm) {
    # Black Marble is ~500 m/px: use a wide view so it is not pixelated
    $wkm = 320 + $rng.NextDouble() * 200
    $dLon = $wkm / (111.32 * [math]::Max(0.2, [math]::Cos($t.Lat * [math]::PI / 180))); $dLat = ($wkm / $aspect) / 111.32
    $u = "https://gibs.earthdata.nasa.gov/wms/epsg4326/best/wms.cgi?SERVICE=WMS&REQUEST=GetMap&VERSION=1.3.0&LAYERS=VIIRS_Black_Marble&STYLES=&CRS=EPSG:4326&BBOX={0},{1},{2},{3}&WIDTH=$W&HEIGHT=$H&FORMAT=image/jpeg" -f ($t.Lat-$dLat/2).ToString('F5',$inv), ($t.Lon-$dLon/2).ToString('F5',$inv), ($t.Lat+$dLat/2).ToString('F5',$inv), ($t.Lon+$dLon/2).ToString('F5',$inv)
    try {
      $resp = Invoke-WebRequest -Uri $u -UserAgent $script:UA -UseBasicParsing -TimeoutSec 40
      if (([string]$resp.Headers['Content-Type']) -like 'image/*' -and $resp.Content.Length -gt 3000) { $bytes = $resp.Content; $src = 'blackmarble' }
    } catch { Write-Log ('black marble error: ' + $_.Exception.Message) }
    if (-not $bytes) { $bm = $false }
  }
  if (-not $bytes) {
    $wkm = [math]::Max(3.0, $t.Zoom)
    $dLon = $wkm / (111.32 * [math]::Cos($t.Lat * [math]::PI / 180))
    $dLat = ($wkm / $aspect) / 111.32
    $bbox = '{0},{1},{2},{3}' -f ($t.Lon-$dLon/2).ToString('F6',$inv), ($t.Lat-$dLat/2).ToString('F6',$inv), ($t.Lon+$dLon/2).ToString('F6',$inv), ($t.Lat+$dLat/2).ToString('F6',$inv)
    $url = "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/export?bbox=$bbox&bboxSR=4326&imageSR=3857&size=$W,$H&format=jpg&f=image"
    $resp = Invoke-WebRequest -Uri $url -UserAgent $script:UA -UseBasicParsing -TimeoutSec 30
    $ct = [string]$resp.Headers['Content-Type']
    $bytes = $resp.Content
    if (($ct -notlike 'image/*') -or ($bytes.Length -lt 30000)) { Write-Log ("bad imagery response ($ct, $($bytes.Length) bytes) for $bbox"); return $false }
  }
  $infoRows = @()
  if ($cfg.info.enabled) { $infoRows = Get-PlaceInfo $t $cfg }
  $fact = ''
  if ($cfg.fact) { $fact = Get-Fact $t.Lat $t.Lon ([string]$t.Title) ([string]$t.TitlePl) }

  $ms = New-Object System.IO.MemoryStream(,$bytes)
  $img = [System.Drawing.Image]::FromStream($ms)
  $bmp = New-Object System.Drawing.Bitmap($W, $H)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  try {
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.DrawImage($img, 0, 0, $W, $H)
    if ($night -and -not $bm) {
      $dk = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(125, 0, 0, 12))
      $g.FillRectangle($dk, 0, 0, $W, $H); $dk.Dispose()
    }
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $mult = @{ s = 0.8; m = 1.0; l = 1.35 }[$cfg.caption.size]
    $s = ($H / 1080.0) * $mult
    $sf = [System.Drawing.StringFormat]::GenericTypographic
    $sf.FormatFlags = $sf.FormatFlags -bor [System.Drawing.StringFormatFlags]::MeasureTrailingSpaces
    $fName  = New-Object System.Drawing.Font('Segoe UI', [single](21*$s), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $fCoord = New-Object System.Drawing.Font('Segoe UI Semibold', [single](15*$s), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $fFact  = New-Object System.Drawing.Font('Segoe UI Semibold', [single](13.5*$s), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $fLab   = New-Object System.Drawing.Font('Segoe UI Semibold', [single](14*$s), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $fVal   = New-Object System.Drawing.Font('Segoe UI', [single](14*$s), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $cWhite = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $cDim   = [System.Drawing.Color]::FromArgb(255, 214, 220, 228)
    $cLabel = [System.Drawing.Color]::FromArgb(255, 190, 198, 208)
    $bWhite = New-Object System.Drawing.SolidBrush($cWhite)
    $bDim   = New-Object System.Drawing.SolidBrush($cDim)
    $bLabel = New-Object System.Drawing.SolidBrush($cLabel)

    # ---- caption content
    $t1 = $t.Caption
    $t2 = Format-Coord $t.Lat $t.Lon
    if ($src -eq 'blackmarble') { $t2 += '   ' + [string][char]0x00B7 + '   NASA Black Marble' }
    $factLines = @()
    if ($fact) {
      # wrap fact into at most 2 lines of limited width
      $maxFw = 430 * $s
      $words = $fact -split '\s+'; $cur = ''
      foreach ($w in $words) {
        $try = if ($cur) { $cur + ' ' + $w } else { $w }
        if ($cur -and $g.MeasureString($try, $fFact, [System.Drawing.PointF]::Empty, $sf).Width -gt $maxFw) { $factLines += $cur; $cur = $w } else { $cur = $try }
      }
      if ($cur) { $factLines += $cur }
      if ($factLines.Count -gt 2) { $factLines = @($factLines[0], ($factLines[1] + ' ' + (($factLines[2..($factLines.Count-1)]) -join ' '))) }
    }
    $mName = $g.MeasureString($t1, $fName, [System.Drawing.PointF]::Empty, $sf)
    $hName = $fName.GetHeight($g) * 0.98
    $hCoord = $fCoord.GetHeight($g) * 1.0
    $hFact = $fFact.GetHeight($g) * 1.02
    $tw = [math]::Max($mName.Width, $g.MeasureString($t2, $fCoord, [System.Drawing.PointF]::Empty, $sf).Width)
    foreach ($fl0 in $factLines) { $tw = [math]::Max($tw, $g.MeasureString($fl0, $fFact, [System.Drawing.PointF]::Empty, $sf).Width) }
    $th = $hName + $hCoord * 1.08 + $(if ($factLines.Count) { 4*$s + $factLines.Count * $hFact } else { 0 })
    $padX = 16 * $s; $padY = 12 * $s
    $map = if ($cfg.minimap) { Get-MapImage } else { $null }
    $mapW = 0; $mapH = 0
    if ($map) { $mapH = [math]::Max($th, 50 * $s); $mapW = $mapH * 2 }
    $capW = $tw + 2*$padX + $(if ($map) { $mapW + 14*$s } else { 0 })
    $capH = [math]::Max($th, $mapH) + 2*$padY

    # ---- info rows: strict two-column grid
    $labW = 0.0; $valW = 0.0; $infoW = 0.0; $infoH = 0.0
    $rowH = $fVal.GetHeight($g) * 1.32
    $colGap = 18 * $s
    if ($infoRows.Count -gt 0) {
      foreach ($r in $infoRows) {
        $labW = [math]::Max($labW, $g.MeasureString($r[0] + ':', $fLab, [System.Drawing.PointF]::Empty, $sf).Width)
        $valW = [math]::Max($valW, $g.MeasureString($r[1], $fVal, [System.Drawing.PointF]::Empty, $sf).Width)
      }
      $infoW = 2*$padX + $labW + $colGap + $valW
      $infoH = 2*$padY * 0.85 + $infoRows.Count * $rowH
    }
    $right = $cfg.caption.corner -in 'br','tr'
    $bw = $capW   # caption card hugs its own content
    $gap = 7 * $s

    $wa = $scr.WorkingArea; $bd = $scr.Bounds; $mg = 40 * ($H / 1080.0)
    $c = $cfg.caption.corner; $c0 = $c
    $x = if ($c -in 'bl','tl') { ($wa.Left - $bd.Left) + $mg } else { ($wa.Right - $bd.Left) - $mg - $bw }
    # info card: fit to content, flush with the outer edge of the caption card
    $ix = if ($right) { $x + $bw - $infoW } else { $x }
    $stackH = $capH + $(if ($infoRows.Count) { $infoH + $gap } else { 0 })
    $sy = if ($c -in 'tl','tr') { ($wa.Top - $bd.Top) + $mg } else { ($wa.Bottom - $bd.Top) - $mg - $stackH }
    if ($c -in 'tl','tr') { $y = $sy; $iy = $sy + $capH + $gap } else { $iy = $sy; $y = $sy + $(if ($infoRows.Count) { $infoH + $gap } else { 0 }) }

    $alpha = [int][math]::Round($cfg.caption.opacity * 2.55)
    $rad = 11 * $s
    function New-RR($x, $y, $w, $h, $r) {
      $p = New-Object System.Drawing.Drawing2D.GraphicsPath
      $d = [single](2 * $r)
      $p.AddArc([single]$x, [single]$y, $d, $d, 180, 90)
      $p.AddArc([single]($x + $w - $d), [single]$y, $d, $d, 270, 90)
      $p.AddArc([single]($x + $w - $d), [single]($y + $h - $d), $d, $d, 0, 90)
      $p.AddArc([single]$x, [single]($y + $h - $d), $d, $d, 90, 90)
      $p.CloseFigure(); return $p
    }
    function Draw-Card($x, $y, $w, $h) {
      for ($i = 3; $i -ge 1; $i--) {
        $sh = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb([int](22), 0, 0, 0))
        $pp = New-RR ($x - $i*$s) ($y - $i*$s + 2*$s) ($w + 2*$i*$s) ($h + 2*$i*$s) ($rad + $i*$s)
        $g.FillPath($sh, $pp); $pp.Dispose(); $sh.Dispose()
      }
      $fill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb($alpha, 8, 10, 14))
      $pp = New-RR $x $y $w $h $rad
      $g.FillPath($fill, $pp)
      $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(46, 255, 255, 255), [single][math]::Max(1, 1.1*$s))
      $g.DrawPath($pen, $pp)
      $pen.Dispose(); $pp.Dispose(); $fill.Dispose()
    }

    # ---- caption card
    Draw-Card $x $y $bw $capH
    $tx = $x + $padX
    $mapX = $x + $padX
    if ($map -and $right) { $mapX = $x + $bw - $padX - $mapW }
    if ($map) {
      $my = $y + ($capH - $mapH) / 2
      $mp = New-RR $mapX $my $mapW $mapH (5 * $s)
      $st = $g.Save(); $g.SetClip($mp)
      $g.DrawImage($map, [single]$mapX, [single]$my, [single]$mapW, [single]$mapH)
      $g.Restore($st)
      $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(120, 255, 255, 255), [single][math]::Max(1, $s))
      $g.DrawPath($pen, $mp); $pen.Dispose(); $mp.Dispose()
      $dx = $mapX + ($t.Lon + 180) / 360 * $mapW; $dy = $my + (90 - $t.Lat) / 180 * $mapH
      $rr = [math]::Max(3, 4.5 * $s)
      $g.FillEllipse([System.Drawing.Brushes]::White, [single]($dx-$rr-1.5*$s), [single]($dy-$rr-1.5*$s), [single](2*$rr+3*$s), [single](2*$rr+3*$s))
      $halo = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 70, 60))
      $g.FillEllipse($halo, [single]($dx-$rr), [single]($dy-$rr), [single](2*$rr), [single](2*$rr)); $halo.Dispose()
      if (-not $right) { $tx += $mapW + 14*$s }
    }
    # right-hand corners: text is right-aligned, ending at the map's left edge (or the card's right padding)
    $tRight = if ($map) { $mapX - 14*$s } else { $x + $bw - $padX }
    function TX($text, $font) {
      if ($right) { return $tRight - $g.MeasureString($text, $font, [System.Drawing.PointF]::Empty, $sf).Width }
      return $tx
    }
    $ty = $y + ($capH - $th) / 2
    $g.DrawString($t1, $fName, $bWhite, [single](TX $t1 $fName), [single]$ty, $sf)
    $g.DrawString($t2, $fCoord, $bDim, [single](TX $t2 $fCoord), [single]($ty + $hName + 1*$s), $sf)
    if ($factLines.Count) {
      $fy = $ty + $hName + $hCoord * 1.08 + 4*$s
      foreach ($fl0 in $factLines) { $g.DrawString($fl0, $fFact, $bLabel, [single](TX $fl0 $fFact), [single]$fy, $sf); $fy += $hFact }
    }

    # ---- info card
    if ($infoRows.Count -gt 0) {
      Draw-Card $ix $iy $infoW $infoH
      if ($right) {
        # right-aligned grid: values share a right edge at the right padding, labels are right-aligned against the values column
        $vRight = $ix + $infoW - $padX
        $lRight = $vRight - $valW - $colGap
      } else {
        $lx = $ix + $padX
        $vx = $lx + $labW + $colGap
      }
      $ry = $iy + $padY * 0.85
      foreach ($r in $infoRows) {
        $lab = $r[0] + ':'
        if ($right) {
          $lxp = $lRight - $g.MeasureString($lab, $fLab, [System.Drawing.PointF]::Empty, $sf).Width
          $vxp = $vRight - $g.MeasureString($r[1], $fVal, [System.Drawing.PointF]::Empty, $sf).Width
        } else { $lxp = $lx; $vxp = $vx }
        $g.DrawString($lab, $fLab, $bLabel, [single]$lxp, [single]($ry + ($rowH - $fLab.GetHeight($g)) / 2), $sf)
        $g.DrawString($r[1], $fVal, $bWhite, [single]$vxp, [single]($ry + ($rowH - $fVal.GetHeight($g)) / 2), $sf)
        $ry += $rowH
      }
    }
    $bWhite.Dispose(); $bDim.Dispose(); $bLabel.Dispose()
    $fName.Dispose(); $fCoord.Dispose(); $fFact.Dispose(); $fLab.Dispose(); $fVal.Dispose()

  } finally { $g.Dispose(); $img.Dispose(); $ms.Dispose() }

  $prefix = if ($PrepMode) { 'pf_' } else { 'wp_' }
  $file = Join-Path $Dir ('{0}{1}.jpg' -f $prefix, (Get-Date -Format 'yyyyMMddHHmmssfff'))
  $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
  $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
  $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter -ArgumentList @([System.Drawing.Imaging.Encoder]::Quality, [long]90)
  $bmp.Save($file, $codec, $ep)
  $bmp.Dispose()
  if ((Get-Mode) -ne 'sat') { Remove-Item $file -Force -ErrorAction SilentlyContinue; return $false }
  if (-not $env:SATWP_TEST -and -not $PrepMode) { Set-Wallpaper $file }
  $extra = @()
  if ($night) { $extra += ('night:' + $src) }
  if ($cfg.minimap) { $extra += 'minimap' }
  if ($infoRows.Count -gt 0) { $extra += ('info: ' + (($infoRows | ForEach-Object { $_[0] }) -join ', ')) }
  if ($fact) { $extra += ('fact: ' + $fact) }
  $script:LastRender = @{ target = $t; file = $file; extra = ($extra -join ' | '); wkm = $wkm; night = $night }
  if ($PrepMode) { return $true }
  Register-Shown $script:LastRender 'live'
  return $true
}

# ---------- timing / prefetch bookkeeping ----------
$script:LastShown = $null
$script:LastRender = $null
function Write-ShownLog($r, $how) {
  $t = $r.target
  $now = Get-Date
  $tm = ''
  if ($script:LastShown) {
    $gap = ($now - $script:LastShown).TotalSeconds
    $tm = ' | timing: {0:F1} s since previous (interval {1} s)' -f $gap, $script:CurInterval
  }
  $script:LastShown = $now
  Write-Log ("OK [{0}] {1} | {2} | zoom {3:F1} km | {4}{5} | {6}{7}" -f $t.Theme, $t.Caption, (Format-Coord $t.Lat $t.Lon), $r.wkm, (Split-Path $r.file -Leaf), $(if ($r.extra) { ' | ' + $r.extra } else { '' }), $how, $tm)
}
function Register-Shown($r, $how) {
  Write-ShownLog $r $how
  Get-ChildItem -Path $Dir -Filter 'wp_*.jpg' | Sort-Object Name -Descending | Select-Object -Skip 2 | Remove-Item -Force -ErrorAction SilentlyContinue
}

$script:CycleResult = $null
function Invoke-Cycle($cfg) {
  $script:CycleResult = $null
  $script:Polish = [bool]$cfg.caption.polish
  $script:Lang = if ($script:Polish) { 'pl' } else { 'en' }
  Set-MinPop $cfg
  Apply-Schedule $cfg
  for ($try = 0; $try -lt 3; $try++) {
    if ((Get-Mode) -ne 'sat') { return }
    $t = $null
    if (Test-Path $script:AgainFile) {
      try {
        $a = Get-Content $script:AgainFile -Raw -Encoding UTF8 | ConvertFrom-Json
        $t = New-Target ([double]$a.lat) ([double]$a.lon) ([double]$a.zoom) ([string]$a.caption) '' '' ([string]$a.theme)
      } catch {}
      Remove-Item $script:AgainFile -Force -ErrorAction SilentlyContinue
    }
    if (-not $t) { $t = Select-Target $cfg }
    if (-not $t) { Write-Log 'no target found, keeping old wallpaper'; Write-Status '' 'Nie udało się znaleźć miejsca (sprawdź połączenie z internetem).' $cfg.theme $cfg.schedNote; continue }
    $ok = $false
    try { $ok = New-Wallpaper $t $cfg } catch { Write-Log ('render error: ' + $_.Exception.Message) }
    if ($ok) {
      $script:CycleResult = @{ render = $script:LastRender; caption = $t.Caption; note = $t.Note; theme = $cfg.theme; sched = $cfg.schedNote; target = $t }
      if ($PrepMode) { return }
      Write-Status $t.Caption $t.Note $cfg.theme $cfg.schedNote
      if ($cfg.history) { Add-History $t }
      return
    }
  }
}

function Get-ConfigStamp { try { return [System.IO.File]::GetLastWriteTimeUtc($ConfigFile).Ticks } catch { return 0 } }
function Get-NightKey($cfg) {
  if (-not $cfg.night.enabled) { return 'off' }
  if (Test-Night $cfg.night) { return 'night:' + $cfg.night.mode } else { return 'day' }
}
# settings that change what a prepared image looks like or shows
function Get-PrepKey($cfg) {
  try { return (($cfg | Select-Object * -ExcludeProperty saved | ConvertTo-Json -Depth 6 -Compress) + '|' + (Get-NightKey $cfg)) } catch { return [string](Get-Random) }
}

if ($PrepMode) {
  # background worker: prepare ONE image (target, download, render) into pf_*.jpg, write the result, exit. Never sets the wallpaper.
  $out = $env:SATWP_PREP
  try {
    $cfg = Get-Config
    $script:Polish = [bool]$cfg.caption.polish
    $res = [ordered]@{ ok = $false; key = (Get-PrepKey $cfg) }
    try { Invoke-Cycle $cfg } catch { Write-Log ('prefetch error: ' + $_.Exception.Message) }
    if ($script:CycleResult) {
      $r = $script:CycleResult; $t = $r.target
      $res.ok = $true; $res.file = $r.render.file; $res.extra = $r.render.extra; $res.wkm = $r.render.wkm
      $res.caption = $r.caption; $res.note = $r.note; $res.theme = $r.theme; $res.sched = $r.sched
      $res.target = $t
    }
    ($res | ConvertTo-Json -Depth 5) | Set-Content -Path ($out + '.tmp') -Encoding UTF8
    Move-Item ($out + '.tmp') $out -Force
  } catch { try { Write-Log ('prefetch worker error: ' + $_.Exception.Message) } catch {} }
  exit
}

$script:Prep = $null   # @{ proc; out; started }
function Stop-Prep {
  if ($script:Prep) {
    try { if (-not $script:Prep.proc.HasExited) { $script:Prep.proc.Kill() } } catch {}
    foreach ($f in @($script:Prep.out, ($script:Prep.out + '.tmp'))) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
    $script:Prep = $null
  }
}
function Start-Prep {
  Stop-Prep
  if (Test-Path $script:AgainFile) { return }
  try {
    $out = Join-Path $Dir ('pf_' + (Get-Date -Format 'yyyyMMddHHmmssfff') + '.json')
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $psi.Arguments = '-NoProfile -NoLogo -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $Dir 'rotator.ps1') + '" -Prefetch' 
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables['SATWP_PREP'] = $out
    $psi.EnvironmentVariables.Remove('SATWP_TEST')
    $p = [System.Diagnostics.Process]::Start($psi)
    $script:Prep = @{ proc = $p; out = $out; started = Get-Date }
  } catch { Write-Log ('prefetch start error: ' + $_.Exception.Message); $script:Prep = $null }
}
function Test-PrepDone { return ($script:Prep -and ((Test-Path $script:Prep.out) -or $script:Prep.proc.HasExited)) }
# 'ready' (result returned), 'invalid' (finished but unusable / settings changed), 'running', 'none'
function Get-PrepState($cfg) {
  if (-not $script:Prep) { return 'none' }
  if (-not (Test-PrepDone)) {
    if (((Get-Date) - $script:Prep.started).TotalSeconds -gt 150) { Write-Log 'prefetch timed out'; Stop-Prep; return 'invalid' }
    return 'running'
  }
  $r = $null
  if (Test-Path $script:Prep.out) { try { $r = Get-Content $script:Prep.out -Raw -Encoding UTF8 | ConvertFrom-Json } catch {} }
  $valid = $r -and $r.ok -and ([string]$r.key -eq (Get-PrepKey $cfg)) -and (Test-Path ([string]$r.file)) -and -not (Test-Path $script:AgainFile)
  if (-not $valid) {
    if ($r -and $r.file) { Remove-Item ([string]$r.file) -Force -ErrorAction SilentlyContinue }
    Stop-Prep
    return 'invalid'
  }
  Remove-Item $script:Prep.out -Force -ErrorAction SilentlyContinue
  try { $script:Prep.proc.Dispose() } catch {}
  $script:Prep = $null
  $script:PrepReady = $r
  return 'ready'
}
function Show-Prepared($r, $cfg) {
  $new = Join-Path $Dir ('wp_{0}.jpg' -f (Get-Date -Format 'yyyyMMddHHmmssfff'))
  Move-Item ([string]$r.file) $new -Force
  if ((Get-Mode) -ne 'sat') { Remove-Item $new -Force -ErrorAction SilentlyContinue; return $false }
  Set-Wallpaper $new
  $t = $r.target
  $render = @{ target = [pscustomobject]@{ Theme = [string]$t.Theme; Caption = [string]$t.Caption; Lat = [double]$t.Lat; Lon = [double]$t.Lon }; file = $new; extra = [string]$r.extra; wkm = [double]$r.wkm }
  Register-Shown $render 'prefetched'
  Write-Status ([string]$r.caption) ([string]$r.note) ([string]$r.theme) ([string]$r.sched)
  if ($cfg.history) { Add-History $t }
  return $true
}
function Clear-PrepFiles {
  Get-ChildItem -Path $Dir -Filter 'pf_*' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
}

if (-not $env:SATWP_TEST) {
Write-Log ('rotator started, pid ' + $PID + ' (prefetch timing)')
Clear-PrepFiles
# automatic update check (at most once a day; the updater itself checks the setting and the 24 h limit)
function Start-UpdateCheck {
  try {
    if ($env:SATWP_TEST -or $PrepMode) { return }
    $u = Join-Path $Dir 'updater.ps1'
    if (Test-Path $u) { Start-Process -FilePath 'powershell.exe' -ArgumentList ('-NoProfile -NoLogo -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $u + '" -Mode auto') -WindowStyle Hidden }
  } catch { Write-Log ('update start error: ' + $_.Exception.Message) }
}
$script:NextUpdCheck = (Get-Date).AddSeconds(45)
$shownAt = $null
$reason = 'start'
while ((Get-Mode) -eq 'sat') {
  if ((Get-Date) -ge $script:NextUpdCheck) { $script:NextUpdCheck = (Get-Date).AddHours(24); Start-UpdateCheck }
  $cfg = Get-Config
  $script:CurInterval = [int]$cfg.interval
  $stamp = Get-ConfigStamp
  if (-not $cfg.history -and (Test-Path $script:HistoryFile)) { Remove-Item $script:HistoryFile -Force -ErrorAction SilentlyContinue }

  # automatic change: never earlier than interval seconds after the previous image was actually set
  $forced = ($reason -ne 'timer')
  if ($shownAt -and -not $forced -and (Get-Date) -lt $shownAt.AddSeconds($cfg.interval)) { Start-Sleep -Milliseconds 100; continue }

  $shown = $false
  if ($forced) {
    # skip / settings change / start: show a fresh image right away
    Stop-Prep
    if (Test-Path $SkipFile) { Remove-Item $SkipFile -Force -ErrorAction SilentlyContinue }
    try { Invoke-Cycle $cfg } catch { Write-Log ('cycle error: ' + $_.Exception.Message) }
    if ($script:CycleResult) { $shown = $true }
  } else {
    $script:PrepReady = $null
    $st = Get-PrepState $cfg
    if ($st -eq 'ready') {
      try { $shown = Show-Prepared $script:PrepReady $cfg } catch { Write-Log ('show error: ' + $_.Exception.Message) }
    } elseif ($st -eq 'running') {
      Start-Sleep -Milliseconds 150; continue   # keep current image until the prepared one is ready
    } else {
      # no usable prepared image: prepare one now (shown late, but the next one will not come early)
      try { Invoke-Cycle $cfg } catch { Write-Log ('cycle error: ' + $_.Exception.Message) }
      if ($script:CycleResult) { $shown = $true }
    }
  }
  if ($shown) { $shownAt = Get-Date } else { $shownAt = (Get-Date).AddSeconds(-[math]::Max(0, $cfg.interval - 5)) }
  [GC]::Collect()
  Get-ChildItem -Path $Dir -Filter 'pf_*' -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -lt (Get-Date).AddMinutes(-3) } | Remove-Item -Force -ErrorAction SilentlyContinue

  # prepare the next image in the background while the current one is shown
  if ($shown) { Start-Prep }

  # wait; react to skip / settings change / mode change
  $reason = 'timer'
  while ($true) {
    Start-Sleep -Milliseconds 150
    if ((Get-Mode) -ne 'sat') { break }
    if (Test-Path $SkipFile) { $reason = 'skip'; break }
    if ((Get-ConfigStamp) -ne $stamp) { $reason = 'config'; break }
    if ($shownAt -and (Get-Date) -ge $shownAt.AddSeconds($cfg.interval)) { break }
  }
  if ($reason -ne 'timer') { Stop-Prep }
}
Stop-Prep
Clear-PrepFiles
Write-Log 'rotator exiting (mode no longer satellite)'
}
