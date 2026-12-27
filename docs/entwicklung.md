# Entwicklung: Technik, Fallen, Tests

## Technik

- C#, .NET 8 Windows Forms, eine Datei (`PublishSingleFile`, framework-abhängig). `RollForward=Major`:
  läuft auch auf Rechnern, die nur .NET 9/10 mit Windows-Desktop-Laufzeit haben.
- `WinExe`: Ein Doppelklick öffnet das Fenster ohne Konsole. Aus cmd/PowerShell gestartet wartet die
  Konsole nicht; Ausgabe erscheint trotzdem, Rückgabewert und Ergebnis stehen in `sync.log`.
- Nur ein Abgleich gleichzeitig (Mutex `Global\TeamsSyncHermes`, Rückgabewert 3).
- `token.json` im Format `authorized_user`; eine neue Anmeldung legt das alte Token als `token.json.alt` ab.
- `teams-sync.json` wird ersetzt statt neu geschrieben: unbekannte Schlüssel bleiben, Vorversion → `.alt`.
- Fingerabdruck je Google-Termin in `extendedProperties.private.tsHash`. Er umfasst auch die Erinnerung –
  wer die Vorgabe ändert, löst einmalig das Neuschreiben aller betroffenen Termine aus (gemessen:
  548 Termine + 20 Einzeltermine aus Serien in rund 5 Minuten).
- Zeitzonen aus Outlook (z. B. „W. Europe Standard Time“) werden auf IANA-Namen abgebildet. Die Namen sind
  Windows-Kennungen und auf jedem Windows gleich, unabhängig von der Anzeigesprache.
- **Sprache (ab 1.4):** Deutsche Texte stehen im Quelltext als `T("…{0}…", wert)`, die englischen Entsprechungen in der
  Tabelle in `Sprache.cs` (`{0|event|events}` wählt Einzahl/Mehrzahl). Vorrang: `--sprache` vor Feld `sprache` vor
  Windows-Anzeigesprache. Die Hilfe (`--hilfe`) hat zwei eigene Fassungen in `Program.cs`.
- **Nie durch `T(…)`:** alles, was in `Koerper`, `Hash` und `tsHash` steckt, die JSON-Feldnamen, der Aufgabenname
  „Teams-Sync“. Ein übersetzter Wert im Termin-Körper würde den Fingerabdruck ändern und alles neu schreiben.
- Auf englischem Windows ist auch `sync.log` englisch (`errors=0` statt `fehler=0`). Wertet ein Skript das Log aus,
  `"sprache": "de"` in `teams-sync.json` festlegen.

## Fallen

- **Exchange veröffentlicht keine Erinnerungen.** Ein echter Outlook-Feed (Dezember 2026) hatte 0 `VALARM`
  bei 568 `VEVENT`; das ist bei veröffentlichten Kalendern immer so
  ([Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/5138479/published-calendar-missing-reminders-valarm)).
  Die echte Erinnerung je Termin gäbe es nur über Microsoft Graph (`isReminderOn`,
  `reminderMinutesBeforeStart`, Berechtigung `Calendars.Read`). Das braucht eine App-Freigabe im
  Firmen-Tenant und ist deshalb nicht eingebaut; stattdessen die feste Vorgabe `erinnerungMinuten`.
- **Google-API, `recurrence`:** Die Regel braucht das Präfix `RRULE:`, sonst HTTP 400 „Invalid recurrence
  rule“. `UNTIL` als Datum allein (`UNTIL=20250102`) wird abgelehnt, nötig ist `UNTIL=20250102T000000Z`.
- **Google-API, Erinnerungen:** höchstens 5 je Termin, höchstens 40320 Minuten, keine nach Terminbeginn.
- **Outlook setzt `DTSTAMP` bei jedem Abruf neu** – als Änderungsmerkmal unbrauchbar, daher der Inhalts-Hash.
- **Kalender mit sehr vielen Terminen löschen:** `DELETE` liefert HTTP 503, entfernt aber je Versuch einige
  tausend Termine. Wiederholen, bis `GET` 404 liefert.
- **Release-EXE erst nach dem Commit bauen:** `ProductVersion` trägt den Commit-Hash (`1.3.0+<sha>`).
- **UI-Test:** Ein Klick per `InvokePattern` auf einen Knopf, der eine `MessageBox` öffnet, findet das
  Meldungsfenster per UI Automation nicht zuverlässig. Der Test klickt deshalb per `BM_CLICK` (asynchron) und
  sucht das Fenster (`#32770`) über `EnumWindows` mit der Prozess-ID.

## Unterschiede zum PowerShell-Vorgänger

| PowerShell-Skript | EXE |
|---|---|
| Vergleich `SEQUENCE\|DTSTAMP` – Outlook setzt `DTSTAMP` bei jedem Abruf neu, daher nie gleich | Inhalts-Hash am Google-Termin, keine `state.json` |
| Terminliste nur erste Seite (max. 2500) | vollständig geblättert, gelöschte Termine eingeschlossen |
| Ausweichstufe ohne `iCalUID` → Google vergibt neue UID → jeder Lauf erzeugt Duplikate (ein Kalender wuchs so auf über 50.000 Einträge) | Ausweichstufe behält `iCalUID`, nur bei HTTP 400 |
| Ratenbegrenzung (403) → Ausweichstufe, Beschreibung und Ort weg | Wartezeit + bis zu 6 Wiederholungen |
| Zufällige Ausnahme überschreibt den Serien-Haupttermin | Haupttermin bleibt; `RECURRENCE-ID` wird Ausnahme bzw. Absage |
| `EXDATE` ignoriert | `EXDATE`/`RDATE` übernommen (Ausweichstufe ohne bei HTTP 400) |
| `VALARM`-Felder überschreiben `DESCRIPTION` | Unterblöcke werden getrennt gelesen |
| Umlaute kaputt (PowerShell 5.1 dekodiert den Feed falsch) | UTF-8 korrekt |
| Log wächst unbegrenzt | Rotation ab 5 MB nach `sync.log.1` |
| kein Schutz bei leerem Feed | Löschschutz: leerer Feed oder < 50 % der Google-Termine → keine Löschung |

## Aktualisieren auf einem Server

- Die laufende EXE lässt sich umbenennen bzw. verschieben. Warten muss man nur auf Prozesse der geplanten
  Aufgabe (Sitzung 0); ein in einer Benutzersitzung offenes Fenster stört den Tausch nicht.
- Ablauf: neue Datei als `teams-sync.exe.neu` hochladen, alte mit `Move-Item` nach `alt\teams-sync-<version>.exe`
  (`Rename-Item` kann nicht in einen anderen Ordner), `.neu` umbenennen, SHA-256 vergleichen.
- Nach dem Tausch den nächsten planmäßigen Lauf in `sync.log` prüfen: `fehler=0`, ohne geänderte Vorgaben
  `geändert=0`.

## Tests

- **Sprache (ab 1.4):** `powershell -ExecutionPolicy Bypass -File tests\sprache-test.ps1` – jeder verwendete Text hat eine
  englische Entsprechung, gleiche Platzhalter, keine verwaisten Einträge, keine Texte mit Umlauten außerhalb von `T(…)`.
- **Gleicher Inhalt in Google (1.4.0):** 1.3.0 und 1.4.0 gegen eine örtliche Attrappe von Feed und Google-API mit
  10 Kunst-Terminen (Zeitzonen, Serie, Ausnahmen, Ganztag, VALARM, Ausweichstufe). Die geschriebenen Anfragen waren bytegleich
  unter de-DE, en-US, th-TH und fi-FI; ein englischer Lauf nach einem Lauf mit 1.3.0 schrieb nichts.
- **Oberfläche (ab 1.3):** `powershell -ExecutionPolicy Bypass -File tests\oberflaeche-test.ps1 [-Sprache de|en]` – startet die
  EXE in Wegwerf-Ordnern (ohne Google), 27 Prüfungen: Laden, Häkchen aus → `[]`, Ziffernfilter
  („12a34“ → 123), 0, leeres Feld (Hinweis, Meldung, Datei unverändert), alte Datei ohne Schlüssel,
  Liste und Ganztags-Wert bleiben erhalten, Sprachwechsel im Fenster. Ergebnis 1.3.0: 21/21,
  1.4.0: 27/27 in beiden Sprachen.
- **Trockenlauf** gegen echten Feed und echten Kalender: `teams-sync.exe --sync --trocken` schreibt nichts.
  Bei unveränderter Konfiguration muss nach einem Update `unverändert=<alle>` kommen, sonst würde das Update
  alles neu schreiben (so geprüft für 1.1.0 und 1.2.0).
- **Löschregel (1.1.0):** Trockenlauf gegen einen Kalender mit 26 fremden Terminen → 0 löschen,
  „26 … bleiben unangetastet“; mit `--aufraeumen` 26 löschen.
- **Anmeldung (1.1.0):** Browser-Adresse mit PKCE und Loopback; ein gefälschter Code liefert `invalid_grant`,
  das vorhandene Token bleibt unverändert.
- **Erinnerungen (1.2.0):** Kunst-Feed mit 9 Terminen und 10 `VALARM`-Varianten in einen Wegwerf-Kalender
  geschrieben; Google zeigte genau die erwarteten `reminders` (15; 60 + E-Mail 1440; nach Beginn → Vorgabe;
  absolut 120; ganztägig ohne → keine; ganztägig `-PT15H` → 900; `-P1W` → 10080; Serie und Ausnahme getrennt).
  Der zweite Lauf schrieb nichts. Testkalender danach gelöscht.
