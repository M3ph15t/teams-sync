# teams-sync

Spiegelt einen Outlook/Teams-Kalender (veröffentlichter ICS-Link) in einen Google-Kalender.
Kommandozeilenprogramm in C# (.NET 8), eine Datei, rund 200 KB. Gedacht für einen Lauf alle
paar Minuten per Aufgabenplanung.

## Bauen

```
dotnet publish -c Release -o dist
```

`RollForward=Major` ist gesetzt, die EXE läuft also auch mit neueren .NET-Laufzeiten.

## Aufruf

```
teams-sync.exe [--ordner <Pfad>] [--trocken] [--aufraeumen]
```

- `--ordner`: Ordner mit `teams-sync.json`, Token und Log (Standard: Ordner der EXE)
- `--trocken`: nur lesen und anzeigen, was passieren würde; schreibt weder in Google noch ins Log
- `--aufraeumen`: Löschschutz aus – alles im Zielkalender löschen, was nicht im Feed steht
- Rückgabewert: 0 ok, 1 Einzelfehler, 2 Abbruch, 3 läuft schon (Mutex)

## Einrichten

1. ICS-Link des Kalenders in Outlook veröffentlichen (Einstellungen → Kalender → Freigegebene
   Kalender → Kalender veröffentlichen).
2. Google-Kalender anlegen und seine ID notieren (Kalendereinstellungen → Kalender integrieren).
3. In der Google Cloud Console einen OAuth-Client (Desktop-App) mit der Calendar-API anlegen und
   `client_secret.json` herunterladen. Mit einem beliebigen OAuth-Werkzeug einmal anmelden und das
   Ergebnis (mit `refresh_token`) als `token.json` ablegen.
4. `teams-sync.beispiel.json` nach `teams-sync.json` kopieren und ausfüllen:

| Feld | Bedeutung |
|---|---|
| `icsUrl` | veröffentlichter ICS-Link |
| `kalenderId` | ID des Google-Kalenders |
| `zeitzone` | z. B. `Europe/Berlin` |
| `token`, `clientSecret`, `log` | Dateinamen, relativ zum Ordner oder absolut |
| `loeschSchutzProzent` | unter diesem Anteil (Feed gegenüber Google) wird nichts gelöscht |
| `pauseMs` | Pause zwischen Schreibaufrufen |

`token.json` darf `client_id`/`client_secret` selbst enthalten, sonst wird `client_secret.json`
gelesen (Format `installed` oder `web`). **Token, Client-Secret und `teams-sync.json` gehören nie
ins Repository** – sie stehen in `.gitignore`.

## Wie abgeglichen wird

- Jeder Google-Termin trägt einen Inhalts-Hash (`extendedProperties.private.tsHash`); nur geänderte
  Termine werden geschrieben. Outlook setzt `DTSTAMP` bei jedem Abruf neu, darauf kann man sich
  nicht verlassen.
- Die Terminliste wird vollständig geblättert, gelöschte Termine eingeschlossen.
- Serien: Haupttermin bleibt Haupttermin, `RECURRENCE-ID` wird als Ausnahme gesetzt bzw. abgesagt,
  `EXDATE`/`RDATE` werden übernommen.
- Ratenbegrenzung (403/429/5xx): Wartezeit und bis zu sechs Wiederholungen.
- Löschschutz: Ist der Feed leer oder deutlich kleiner als der Google-Kalender, wird nichts gelöscht.
- Log mit Rotation ab 5 MB (`sync.log.1`).

Hinweis zur Google-API: Im Feld `recurrence` muss `RRULE:` vorangestellt sein, `UNTIL` als
`…T000000Z`. Ein Kalender mit sehr vielen Terminen lässt sich oft erst nach mehreren DELETE-Aufrufen
löschen (HTTP 503, aber jeder Versuch entfernt einige tausend Termine).

## Lizenz

MIT, siehe [LICENSE](LICENSE).
