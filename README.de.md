# teams-sync

[English](README.md) | **Deutsch**

<img src="icon/teams-sync-256.png" width="96" align="right" alt="Programmsymbol">

Spiegelt einen Outlook/Teams-Kalender (veröffentlichter ICS-Link) in einen Google-Kalender.
C# (.NET 8, Windows Forms), eine Datei, rund 500 KB. Mit Oberfläche zum Einrichten; den Abgleich
selbst erledigt eine geplante Aufgabe alle paar Minuten.

Fenster, Meldungen und Log gibt es auf Deutsch und Englisch (ab 1.4). Die Sprache folgt der Anzeigesprache von
Windows: Deutsch auf deutschem Windows, sonst Englisch.

## Oberfläche

Doppelklick auf `teams-sync.exe` öffnet das Fenster. Arbeitsordner ist der Ordner der EXE
(anderer Ordner: `--gui --ordner <Pfad>`).

- **Quelle:** ICS-Adresse eintragen; „Prüfen“ lädt den Feed und zählt Termine, Serien und Einzeltermine.
- **Google-Konto:** „Client-Datei …“ übernimmt die `client_secret.json` (OAuth-Client vom Typ
  „Desktop-App“). „Anmelden …“ öffnet den Browser und nimmt die Rückleitung auf
  `http://127.0.0.1:<freier Port>/` entgegen (Loopback mit PKCE). Das Ergebnis landet in `token.json`.
- **Zielkalender:** Auswahl aus allen beschreibbaren Kalendern des Kontos, „Neuer Kalender …“ legt
  einen an. Hauptkalender und Kalenderwechsel nur nach Rückfrage.
- **Automatik:** zeigt den Zustand der geplanten Aufgabe „Teams-Sync“; „Einrichten …“ legt sie per
  `schtasks` an (als SYSTEM, Intervall wählbar, fragt nach Adminrechten).
- **Erinnerung:** „Vor Termin benachrichtigen“ an = Benachrichtigung so viele Minuten vor Beginn wie im
  Feld steht (0–999, nur Ziffern, 0 = bei Beginn), aus = keine Erinnerung. Gilt für Termine mit Uhrzeit
  ohne Erinnerung im Feed (`erinnerungMinuten`); ganztägige Termine und Listen mehrerer Zeiten nur in
  `teams-sync.json` – stehen dort mehrere Werte, bleiben sie erhalten, solange das Feld unverändert bleibt.
- **Sprache / Language:** Automatisch, Deutsch oder English. Wirkt sofort und wird gleich gespeichert.
- **Trockenlauf** mit den Werten im Fenster, ohne zu speichern; **Jetzt synchronisieren** speichert vorher.
- `teams-sync.json` wird ersetzt statt neu geschrieben: unbekannte Schlüssel bleiben erhalten, die
  Vorversion liegt danach als `.alt` daneben.

## Aufruf ohne Oberfläche

```
teams-sync.exe --sync [--ordner <Pfad>] [--trocken] [--aufraeumen] [--sprache auto|de|en]
```

- Ohne Argumente läuft der Abgleich automatisch, wenn der Aufruf von SYSTEM oder aus einer nicht
  interaktiven Sitzung kommt (geplante Aufgabe, SSH). `--trocken` und `--aufraeumen` schalten
  ebenfalls in den Abgleich.
- `--ordner`: Ordner mit `teams-sync.json`, Token und Log (Standard: Ordner der EXE)
- `--trocken`: nur lesen und anzeigen, was passieren würde; schreibt weder in Google noch ins Log
- `--aufraeumen`: Löschschutz aus – alles im Zielkalender löschen, was nicht im Feed steht, auch
  Termine, die nicht von der Synchronisierung stammen
- `--sprache`: Sprache für diesen Lauf, geht dem Feld `sprache` vor
- Englische Schreibweisen gehen auch: `--folder`, `--dry-run`, `--cleanup`, `--language`, `--help`
- Rückgabewert: 0 ok, 1 Einzelfehler, 2 Abbruch, 3 läuft schon
- Die EXE ist eine Windows-Anwendung: Aus cmd/PowerShell gestartet wartet die Konsole nicht auf sie.
  Die Ausgabe erscheint trotzdem, Rückgabewert und Ergebnis stehen in `sync.log`.

## Einrichten

1. ICS-Link des Kalenders in Outlook veröffentlichen (Einstellungen → Kalender → Freigegebene
   Kalender → Kalender veröffentlichen).
2. In der Google Cloud Console ein Projekt mit der Google Calendar API anlegen, einen OAuth-Client
   vom Typ „Desktop-App“ erstellen und die `client_secret.json` herunterladen.
3. `teams-sync.exe` in einen eigenen Ordner legen, starten, Client-Datei laden, anmelden,
   Zielkalender wählen, „Einrichten …“ für die Automatik.

Ohne Oberfläche: `teams-sync.beispiel.json` nach `teams-sync.json` kopieren und ausfüllen.

| Feld | Bedeutung |
|---|---|
| `icsUrl` | veröffentlichter ICS-Link |
| `kalenderId` | ID des Google-Kalenders |
| `zeitzone` | z. B. `Europe/Berlin` |
| `token`, `clientSecret`, `log` | Dateinamen, relativ zum Ordner oder absolut |
| `loeschSchutzProzent` | unter diesem Anteil (Feed gegenüber Google) wird nichts gelöscht |
| `pauseMs` | Pause zwischen Schreibaufrufen |
| `erinnerungMinuten` | Erinnerung für Termine ohne VALARM im Feed, Minuten vor Beginn (Zahl oder Liste, `[]` = keine, fehlt = Standard des Google-Kalenders) |
| `erinnerungGanztagMinuten` | dasselbe für ganztägige Termine |
| `erinnerungenAusFeed` | VALARM-Blöcke aus dem Feed übernehmen (Standard `true`) |
| `sprache` | Sprache: `auto` (Standard), `de` oder `en` |

Bei `auto` nimmt die geplante Aufgabe die Anzeigesprache des SYSTEM-Kontos, die von der eigenen abweichen kann.
Wer das Log in einer bestimmten Sprache braucht, wählt sie im Fenster fest aus.

`token.json` darf `client_id`/`client_secret` selbst enthalten, sonst wird `client_secret.json`
gelesen (Format `installed` oder `web`). **Token, Client-Secret und `teams-sync.json` gehören nie
ins Repository** – sie stehen in `.gitignore`. Die EXE enthält selbst keine Zugangsdaten.

## Wie abgeglichen wird

- Jeder Google-Termin trägt einen Inhalts-Fingerabdruck (`extendedProperties.private.tsHash`); nur
  geänderte Termine werden geschrieben. Outlook setzt `DTSTAMP` bei jedem Abruf neu, darauf kann man
  sich nicht verlassen.
- **Gelöscht werden nur Termine, die die Synchronisierung selbst angelegt hat** und die nicht mehr im
  Feed stehen. Eigene Termine im Zielkalender bleiben unangetastet (außer mit `--aufraeumen`) – auch
  ein versehentlich gewählter Hauptkalender nimmt so keinen Schaden.
- Die Terminliste wird vollständig geblättert, gelöschte Termine eingeschlossen.
- Serien: Haupttermin bleibt Haupttermin, `RECURRENCE-ID` wird als Ausnahme gesetzt bzw. abgesagt,
  `EXDATE`/`RDATE` werden übernommen.
- Ratenbegrenzung (403/429/5xx): Wartezeit und bis zu sechs Wiederholungen.
- Löschschutz: Ist der Feed leer oder deutlich kleiner als der Google-Kalender, wird nichts gelöscht.
- Sprache und Ländereinstellung ändern nichts an dem, was in Google geschrieben wird: Ein Sprachwechsel schreibt keine
  Termine neu und legt keine doppelt an.
- Log mit Rotation ab 5 MB (`sync.log.1`).

## Erinnerungen (ab 1.2)

**Outlook/Exchange veröffentlicht Kalender ohne Erinnerungen** – der ICS-Link enthält keine
`VALARM`-Blöcke, egal was in Outlook eingestellt ist. Bis 1.1 setzte teams-sync deshalb gar keine
Erinnerung; Google nahm den Standard des Zielkalenders, und der ist bei neu angelegten Kalendern leer.

- Steht ein `VALARM` im Feed (andere Quellen als Outlook), wird er übernommen: DISPLAY/AUDIO →
  Benachrichtigung, EMAIL → E-Mail. `TRIGGER` relativ (auch `RELATED=END` und Wochen) oder absolut.
  Erinnerungen nach Terminbeginn kann Google nicht darstellen, sie fallen weg; höchstens 5 je Termin.
- Termine ohne `VALARM` bekommen `erinnerungMinuten` bzw. `erinnerungGanztagMinuten`, z. B.
  `"erinnerungMinuten": 15` (wie Outlooks Voreinstellung) und `"erinnerungGanztagMinuten": []`.
- Ohne diese Schlüssel verhält sich 1.2 wie 1.1: kein Neuschreiben, Standard des Google-Kalenders.
- Ab 1.3 lässt sich `erinnerungMinuten` auch in der Oberfläche setzen („Vor Termin benachrichtigen“).
- Die Erinnerung zählt zum Fingerabdruck: Nach einer Änderung der Vorgabe schreibt der nächste Lauf
  einmalig alle betroffenen Termine neu.

Hinweis zur Google-API: Im Feld `recurrence` muss `RRULE:` vorangestellt sein, `UNTIL` als
`…T000000Z`. Ein Kalender mit sehr vielen Terminen lässt sich oft erst nach mehreren DELETE-Aufrufen
löschen (HTTP 503, aber jeder Versuch entfernt einige tausend Termine).

## Dateien

| Datei | Inhalt |
|---|---|
| `Einstieg.cs` | Start: Oberfläche oder Abgleich |
| `Program.cs` | ICS-Parser und Abgleich |
| `GoogleKonto.cs` | Google-Anmeldung (OAuth Loopback + PKCE), Token erneuern, Kalenderliste, Kalender anlegen |
| `Fenster.cs` | Oberfläche |
| `Sprache.cs` | Sprachwahl und englische Texte |
| `icon/` | Programmsymbol (16–256 px, jede Größe eigens gezeichnet), erzeugt mit `python icon/erzeuge-icon.py` (Pillow) |

## Bauen

```
dotnet publish -c Release -o dist
```

`RollForward=Major` ist gesetzt, die EXE läuft auch mit neueren .NET-Laufzeiten (Windows-Desktop-Laufzeit nötig).

## Weitere Doku

- [CHANGELOG.md](CHANGELOG.md) – Änderungen je Version
- [docs/entwicklung.md](docs/entwicklung.md) – Technik, Fallen, Unterschiede zum PowerShell-Vorgänger, Aktualisieren auf einem Server, Tests
- `tests/oberflaeche-test.ps1` – Oberflächentest (ohne Google-Zugriffe); `tests/sprache-test.ps1` – prüft, dass alle Texte übersetzt sind

## Lizenz

MIT, siehe [LICENSE](LICENSE).
