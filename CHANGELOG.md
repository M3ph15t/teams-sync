# Changelog / Änderungen

## 1.4.0 – 27.12.2026

**English**

- Window, messages, console output, log, and sign-in pages are now available in English. The language follows Windows
  (German, otherwise English) and can be set in the window ("Sprache / Language"), with `"sprache"` in `teams-sync.json`,
  or with `--language auto|de|en`.
- English command-line spellings: `--folder`, `--dry-run`, `--cleanup`, `--language`. The German ones still work.
- New setups start with the time zone of Windows instead of always `Europe/Berlin`.
- What is written to Google is unchanged; existing events are neither rewritten nor duplicated.
- Fixed: at the smallest window size, part of the reminder row was cut off. Timestamps in the log no longer depend on the regional format.
- The README is now in English; the German one is [README.de.md](README.de.md). Entries before 1.4.0 are in German only.

**Deutsch**

- Fenster, Meldungen, Konsolenausgabe, Log und Anmeldeseiten gibt es jetzt auch auf Englisch. Die Sprache folgt Windows
  (Deutsch, sonst Englisch) und lässt sich im Fenster („Sprache / Language“), mit `"sprache"` in `teams-sync.json` oder mit
  `--sprache auto|de|en` festlegen.
- Englische Schreibweisen der Schalter: `--folder`, `--dry-run`, `--cleanup`, `--language`. Die deutschen gelten weiter.
- Eine neue Einrichtung beginnt mit der Zeitzone von Windows statt immer mit `Europe/Berlin`.
- Was in Google geschrieben wird, bleibt gleich; vorhandene Termine werden weder neu geschrieben noch doppelt angelegt.
- Behoben: Beim kleinsten Fenster war die Zeile „Erinnerung“ abgeschnitten. Zeitstempel im Log hängen nicht mehr vom Regionsformat ab.

## 1.3.0 – 21.12.2026

- Oberfläche: neue Zeile **„Vor Termin benachrichtigen“** (an/aus) mit Minutenfeld (0–999, nur Ziffern,
  0 = bei Beginn). Sie setzt `erinnerungMinuten` in `teams-sync.json`, aus = `[]` (keine Erinnerung).
- Häkchen an und leeres Feld: roter Hinweis im Fenster und Meldung beim Speichern, die Datei bleibt unverändert.
- Der Schlüssel wird nur geschrieben, wenn im Fenster etwas geändert wurde. Listen mehrerer Zeiten und
  `erinnerungGanztagMinuten` bleiben erhalten und lassen sich weiter nur in der Datei einstellen.
- Am Abgleich ändert sich nichts gegenüber 1.2.0.
- Test: `tests/oberflaeche-test.ps1` (21 Prüfungen, siehe [docs/entwicklung.md](docs/entwicklung.md#tests)).

## 1.2.0 – 21.12.2026

- **Erinnerungen.** Outlook/Exchange veröffentlicht Kalender ohne `VALARM`; bis 1.1.1 kam deshalb in Google
  keine Erinnerung an (Standard des Zielkalenders, bei neuen Kalendern leer).
- Neue Schlüssel `erinnerungMinuten` und `erinnerungGanztagMinuten` (Zahl oder Liste, `[]` = keine) für
  Termine ohne Erinnerung im Feed; `erinnerungenAusFeed` (Standard `true`) übernimmt vorhandene `VALARM`.
- Ohne die neuen Schlüssel verhält sich 1.2.0 wie 1.1.1 (kein Neuschreiben).
- Behoben: `DURATION` in Wochen (`P1W`) wurde als Tage gelesen.

## 1.1.1 – 18.12.2026

- Programmsymbol (16–256 px), eingebunden per `<ApplicationIcon>`.

## 1.1.0 – 18.12.2026

- Oberfläche zum Einrichten: Quelle prüfen, Google-Anmeldung (OAuth Loopback + PKCE), Zielkalender wählen
  oder anlegen, geplante Aufgabe einrichten, Trockenlauf.
- Löschregel: Gelöscht werden nur Termine, die die Synchronisierung selbst angelegt hat (`tsHash`); fremde
  Termine im Zielkalender bleiben, außer mit `--aufraeumen`.
- Ohne Argumente startet der Abgleich, wenn der Aufruf von SYSTEM oder aus einer nicht interaktiven Sitzung
  kommt; sonst öffnet sich das Fenster.

## 1.0.0 – 18.12.2026

- Erste Fassung als EXE, Nachfolger eines PowerShell-Skripts. Unterschiede und Gründe:
  [docs/entwicklung.md](docs/entwicklung.md#unterschiede-zum-powershell-vorgänger).
