# Sprachtest: Jeder im Quelltext verwendete Text T("…") braucht eine englische Entsprechung in Sprache.cs.
#   powershell -ExecutionPolicy Bypass -File tests\sprache-test.ps1
# Prüft außerdem: gleiche Platzhalter, keine verwaisten Einträge, nur feste Texte als Schlüssel,
# keine deutschen Texte mit Umlauten außerhalb von T(…). Startet das Programm nicht.
$ErrorActionPreference = 'Stop'
$wurzel = Join-Path $PSScriptRoot '..'
$fehler = [System.Collections.Generic.List[string]]::new()
$text = '"((?:[^"\\]|\\.)*)"'

$tabelle = [System.Collections.Generic.Dictionary[string, string]]::new()
foreach ($m in [regex]::Matches([IO.File]::ReadAllText("$wurzel\Sprache.cs"), "(?m)^\s+\[$text\] = $text,")) {
  $tabelle.Add($m.Groups[1].Value, $m.Groups[2].Value)   # doppelte Schlüssel werfen hier einen Fehler
}
function Platzhalter($s) { (([regex]::Matches($s, '\{\d+[:}]') | ForEach-Object { $_.Value -replace '\D' } | Sort-Object -Unique) -join ',') }
foreach ($k in $tabelle.Keys) {
  $en = $tabelle[$k]
  if ((Platzhalter $k) -ne (Platzhalter $en)) { $fehler.Add("Platzhalter verschieden: $k") }
  if ($en -match '[äöüÄÖÜß„“]') { $fehler.Add("Deutsch im englischen Text: $en") }
}

$benutzt = [System.Collections.Generic.HashSet[string]]::new()
foreach ($datei in Get-ChildItem $wurzel -Filter *.cs | Where-Object Name -ne 'Sprache.cs') {
  $quelle = [IO.File]::ReadAllText($datei.FullName)
  $quelle = [regex]::Replace($quelle, '(?s)"""\r?\n.*?"""', '""')          # Hilfe (eigene Fassung je Sprache), PowerShell-Skript
  $quelle = [regex]::Replace($quelle, '(?m)(^|\s)//.*$', '')
  foreach ($m in [regex]::Matches($quelle, '(?<![\w.])T\((?!\?)')) {
    $rest = [regex]::Match($quelle.Substring($m.Index), "\AT\($text")
    if (-not $rest.Success) { $fehler.Add("$($datei.Name): kein fester Text: " + $quelle.Substring($m.Index, 50)); continue }
    $k = $rest.Groups[1].Value
    [void]$benutzt.Add($k)
    if (-not $tabelle.ContainsKey($k)) { $fehler.Add("$($datei.Name): ohne Übersetzung: $k") }
  }
  $ohneT = [regex]::Replace($quelle, "(?<![\w.])T\($text", 'T(')
  foreach ($m in [regex]::Matches($ohneT, $text)) {
    if ($m.Value -match '[äöüÄÖÜß„“]') { $fehler.Add("$($datei.Name): deutscher Text ohne T(): $($m.Value)") }
  }
}
foreach ($k in $tabelle.Keys) { if (-not $benutzt.Contains($k)) { $fehler.Add("nicht mehr verwendet: $k") } }

$fehler
"{0} Texte verwendet, {1} übersetzt, {2} Fehler" -f $benutzt.Count, $tabelle.Count, $fehler.Count
if ($fehler.Count -or $benutzt.Count -lt 100) { exit 1 }
