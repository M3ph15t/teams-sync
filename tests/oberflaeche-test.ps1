# Oberflächentest „Vor Termin benachrichtigen“ (ab 1.3.0)
# Startet die EXE mit --gui in Wegwerf-Ordnern (keine Google-Zugriffe), bedient das Fenster per
# UI Automation und prüft, was in teams-sync.json landet.
#   powershell -ExecutionPolicy Bypass -File tests\oberflaeche-test.ps1 [-Exe dist\teams-sync.exe] [-Sprache de|en]
# Das Fenster muss kurz sichtbar sein; währenddessen nicht in die Fenster klicken.
param(
  [string]$Exe = (Join-Path $PSScriptRoot '..\dist\teams-sync.exe'),
  [string]$Basis = (Join-Path $env:TEMP 'teams-sync-test'),
  [ValidateSet('de', 'en')][string]$Sprache = 'de'
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static string Klasse(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
  public static string Text(IntPtr h) { var s = new StringBuilder(1024); GetWindowText(h, s, 1024); return s.ToString(); }
  // sichtbares Meldungsfenster (#32770) des Prozesses
  public static IntPtr Dialog(uint pid) {
    IntPtr f = IntPtr.Zero;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid && IsWindowVisible(h) && Klasse(h) == "#32770") { f = h; return false; } return true; }, IntPtr.Zero);
    return f;
  }
  public static List<IntPtr> Kinder(IntPtr d) {
    var k = new List<IntPtr>(); EnumChildWindows(d, (h, l) => { k.Add(h); return true; }, IntPtr.Zero); return k;
  }
}
"@
# Beschriftungen und Textmuster je Sprache
$X = @{
  de = @{ Benachrichtigen = 'Vor Termin benachrichtigen'; Speichern = 'Speichern'; Zahl = 'Bitte eine Zahl von 0 bis 999'; Bereich = '0 bis 999'
          Keine = 'Bisher keine Vorgabe'; Liste = 'In teams-sync.json stehen 5, 1440 Min'; Hinweise = 'Ganztägige|Bitte eine Zahl|In teams-sync.json stehen|Bisher keine Vorgabe' }
  en = @{ Benachrichtigen = 'Notify before events'; Speichern = 'Save'; Zahl = 'Please enter a number from 0 to 999'; Bereich = '0 to 999'
          Keine = 'Not set yet'; Liste = 'teams-sync.json contains 5, 1440 min'; Hinweise = 'All-day|Please enter a number|teams-sync.json contains|Not set yet' }
}
$L = $X[$Sprache]
$ergebnis = [System.Collections.Generic.List[string]]::new()
function Pruefe($name, $ok, $info) { $s = if ($ok) { 'OK  ' } else { 'FEHL' }; $ergebnis.Add("$s $name  [$info]") }

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$VP = [System.Windows.Automation.ValuePattern]::Pattern
function Finde($wurzel, $name) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
  for ($i = 0; $i -lt 50; $i++) { $e = $wurzel.FindFirst($TS::Descendants, $c); if ($e) { return $e }; Start-Sleep -Milliseconds 100 }
  throw "nicht gefunden: $name"
}
# Minutenfeld = Nachbar des Kontrollkästchens
function Feld($s, $name = $L.Benachrichtigen) { [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetNextSibling((Finde $s.F $name)) }
function Wert($e) { $e.GetCurrentPattern($VP).Current.Value }
function Sichtbar($e) { [W]::IsWindowVisible([IntPtr]$e.Current.NativeWindowHandle) }
function Starte($name, $json, $schalter = @('--sprache', $Sprache)) {
  $ordner = Join-Path $Basis $name
  if (Test-Path $ordner) { Remove-Item $ordner -Recurse -Force }
  New-Item -ItemType Directory $ordner | Out-Null
  [IO.File]::WriteAllText("$ordner\teams-sync.json", $json, (New-Object Text.UTF8Encoding($false)))
  $p = Start-Process $Exe -ArgumentList (@('--gui', '--ordner', "`"$ordner`"") + $schalter) -PassThru
  for ($i = 0; $i -lt 100 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 100; $p.Refresh() }
  Start-Sleep -Milliseconds 1500
  return @{ P = $p; F = $AE::FromHandle($p.MainWindowHandle); Ordner = $ordner }
}
function Datei($s) { Get-Content "$($s.Ordner)\teams-sync.json" -Raw -Encoding UTF8 }
function Json($s) { Datei $s | ConvertFrom-Json }
function Klick($s, $name) { (Finde $s.F $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 700 }
function Haken($s) { (Finde $s.F $L.Benachrichtigen).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern) }
function Tippe($e, $text) {
  # Feld leeren, dann Zeichen einzeln als WM_CHAR – so greift der Ziffernfilter des Feldes
  $e.GetCurrentPattern($VP).SetValue('')
  $h = [IntPtr]$e.Current.NativeWindowHandle
  foreach ($ch in $text.ToCharArray()) { [W]::PostMessage($h, 0x0102, [IntPtr][int]$ch, [IntPtr]1) | Out-Null }
  Start-Sleep -Milliseconds 400
}
function Hinweis($s) {
  $alle = $s.F.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  ($alle | Where-Object { $_.Current.Name -match $L.Hinweise } | Select-Object -First 1).Current.Name
}
function Ende($s) { $s.P.CloseMainWindow() | Out-Null; if (-not $s.P.WaitForExit(5000)) { $s.P.Kill() } }

$kopf = '"icsUrl": "https://example.invalid/kalender.ics", "kalenderId": "test@group.calendar.google.com", "zeitzone": "Europe/Berlin"'

# 1) 15 Minuten, ganztägig keine
$s = Starte 'fall1' "{ $kopf, `"erinnerungMinuten`": 15, `"erinnerungGanztagMinuten`": [] }"
try {
  $feld = Feld $s
  Pruefe '1 geladen: Häkchen an' ((Haken $s).Current.ToggleState -eq 'On') (Haken $s).Current.ToggleState
  Pruefe '1 geladen: Feld 15 sichtbar' ((Wert $feld) -eq '15' -and (Sichtbar $feld)) (Wert $feld)
  (Haken $s).Toggle(); Start-Sleep -Milliseconds 400
  Pruefe '1 Häkchen aus: Feld verborgen' (-not (Sichtbar $feld)) "sichtbar=$(Sichtbar $feld)"
  Klick $s $L.Speichern
  $j = Json $s
  Pruefe '1 aus gespeichert → []' ($j.erinnerungMinuten -is [array] -and $j.erinnerungMinuten.Count -eq 0) (ConvertTo-Json $j.erinnerungMinuten -Compress)
  Pruefe '1 Sicherung .alt' (Test-Path "$($s.Ordner)\teams-sync.json.alt") ''
  (Haken $s).Toggle(); Start-Sleep -Milliseconds 400
  Tippe $feld '12a34'
  Pruefe '1 Eingabe 12a34 → 123 (nur Ziffern, max. 3)' ((Wert $feld) -eq '123') (Wert $feld)
  Klick $s $L.Speichern
  $j = Json $s
  Pruefe '1 gespeichert 123' ($j.erinnerungMinuten -eq 123) (ConvertTo-Json $j.erinnerungMinuten -Compress)
  Pruefe '1 ganztägig unverändert []' ($j.erinnerungGanztagMinuten -is [array] -and $j.erinnerungGanztagMinuten.Count -eq 0) (ConvertTo-Json $j.erinnerungGanztagMinuten -Compress)
  Tippe $feld '0'
  Klick $s $L.Speichern
  Pruefe '1 gespeichert 0' ((Json $s).erinnerungMinuten -eq 0) (ConvertTo-Json (Json $s).erinnerungMinuten -Compress)

  # leeres Feld: roter Hinweis, Meldung, Datei bleibt
  Tippe $feld ''
  Pruefe '1 leeres Feld: Hinweis' ((Hinweis $s) -match $L.Zahl) (Hinweis $s)
  $vorher = Datei $s
  # Knopf per BM_CLICK (asynchron), sonst blockiert das modale Meldungsfenster den Test
  [W]::PostMessage([IntPtr](Finde $s.F $L.Speichern).Current.NativeWindowHandle, 0x00F5, [IntPtr]0, [IntPtr]0) | Out-Null
  $d = [IntPtr]::Zero
  for ($i = 0; $i -lt 50 -and $d -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 100; $d = [W]::Dialog([uint32]$s.P.Id) }
  $text = if ($d -ne [IntPtr]::Zero) { ([W]::Kinder($d) | ForEach-Object { [W]::Text($_) } | Where-Object { $_ }) -join ' | ' } else { '' }
  Pruefe '1 leeres Feld: Meldung' ($text -match $L.Bereich) $text
  if ($d -ne [IntPtr]::Zero) {
    $ok = [W]::Kinder($d) | Where-Object { [W]::Klasse($_) -eq 'Button' } | Select-Object -First 1
    [W]::PostMessage($ok, 0x00F5, [IntPtr]0, [IntPtr]0) | Out-Null
    for ($i = 0; $i -lt 30 -and [W]::Dialog([uint32]$s.P.Id) -ne [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 100 }
  }
  Pruefe '1 leeres Feld: Meldung geschlossen' ([W]::Dialog([uint32]$s.P.Id) -eq [IntPtr]::Zero) ''
  Pruefe '1 leeres Feld: Datei unverändert' ((Datei $s) -eq $vorher) ''
} finally { Ende $s }

# 2) ältere Datei ohne Schlüssel: Speichern ohne Änderung schreibt keinen Schlüssel
$s = Starte 'fall2' "{ $kopf }"
try {
  Pruefe '2 geladen: Häkchen aus' ((Haken $s).Current.ToggleState -eq 'Off') (Haken $s).Current.ToggleState
  Pruefe '2 Hinweis Kalender-Standard' ((Hinweis $s) -match $L.Keine) (Hinweis $s)
  Klick $s $L.Speichern
  $j = Json $s
  Pruefe '2 kein erinnerungMinuten geschrieben' (-not ($j.PSObject.Properties.Name -contains 'erinnerungMinuten')) (($j.PSObject.Properties.Name) -join ',')
  (Haken $s).Toggle(); Start-Sleep -Milliseconds 400
  $feld = Feld $s
  Pruefe '2 Häkchen an: Vorschlag 15' ((Wert $feld) -eq '15' -and (Sichtbar $feld)) (Wert $feld)
  Klick $s $L.Speichern
  Pruefe '2 gespeichert 15' ((Json $s).erinnerungMinuten -eq 15) (ConvertTo-Json (Json $s).erinnerungMinuten -Compress)
} finally { Ende $s }

# 3) Liste und Ganztags-Wert aus der Datei bleiben, solange das Feld unverändert ist
$s = Starte 'fall3' "{ $kopf, `"erinnerungMinuten`": [5, 1440], `"erinnerungGanztagMinuten`": 900 }"
try {
  Pruefe '3 Hinweis Liste' ((Hinweis $s) -match $L.Liste) (Hinweis $s)
  Klick $s $L.Speichern
  $j = Json $s
  Pruefe '3 Liste erhalten' (($j.erinnerungMinuten -join ',') -eq '5,1440') (ConvertTo-Json $j.erinnerungMinuten -Compress)
  Pruefe '3 ganztägig erhalten' ($j.erinnerungGanztagMinuten -eq 900) (ConvertTo-Json $j.erinnerungGanztagMinuten -Compress)
} finally { Ende $s }

# 4) Sprache: Auswahl stellt das Fenster sofort um und speichert nur das Feld „sprache“
function Waehle($s, $eintrag) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
  foreach ($k in $s.F.FindAll($TS::Descendants, $c)) {
    $muster = $k.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $bedingung = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $eintrag)
    $e = $null
    # Die Liste erscheint je nach Last verschieden schnell und klappt zu, wenn das Fenster den Fokus verliert
    for ($i = 0; $i -lt 8 -and -not $e; $i++) {
      if ($muster.Current.ExpandCollapseState -ne 'Expanded') { try { $s.F.SetFocus() } catch { }; $muster.Expand() }
      Start-Sleep -Milliseconds 250
      $e = $k.FindFirst($TS::Descendants, $bedingung)
    }
    if ($e) { $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    $muster.Collapse(); Start-Sleep -Milliseconds 500
    if ($e) { return }
  }
  throw "Auswahl nicht gefunden: $eintrag"
}
function Da($s, $name) { $null -ne $s.F.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
$s = Starte 'fall4' "{ $kopf, `"erinnerungMinuten`": 20, `"eigenes`": `"bleibt`", `"sprache`": `"de`" }" @()
try {
  Pruefe '4 Feld sprache=de: Fenster deutsch' (Da $s 'Speichern') ''
  $feld = Feld $s 'Vor Termin benachrichtigen'
  Tippe $feld '33'
  Waehle $s 'English'
  Pruefe '4 English gewählt: Fenster englisch' ((Da $s 'Save') -and (Da $s 'Notify before events') -and -not (Da $s 'Speichern')) ''
  $j = Json $s
  Pruefe '4 sprache=en gespeichert' ($j.sprache -eq 'en') $j.sprache
  Pruefe '4 übrige Felder unverändert' ($j.erinnerungMinuten -eq 20 -and $j.eigenes -eq 'bleibt' -and $j.icsUrl -eq 'https://example.invalid/kalender.ics') ''
  Pruefe '4 ungespeicherte Eingabe bleibt stehen' ((Wert $feld) -eq '33') (Wert $feld)
  Waehle $s 'Automatic'
  Pruefe '4 Automatisch: Feld entfernt' (-not ((Json $s).PSObject.Properties.Name -contains 'sprache')) ''
} finally { Ende $s }

$ergebnis
$okZahl = ($ergebnis | Where-Object { $_ -like 'OK*' }).Count
"{0} von {1} OK" -f $okZahl, $ergebnis.Count
if ($okZahl -ne $ergebnis.Count) { exit 1 }
