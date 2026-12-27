// Sprache der Anzeige: Deutsch oder Englisch. Die deutschen Texte stehen im Quelltext – T("…") –, hier die
// englischen Entsprechungen. tests\sprache-test.ps1 prüft, dass keine fehlt.
// Nur Anzeige und Protokoll: Was in den Google-Kalender geschrieben oder zum Wiedererkennen verwendet wird
// (Program.cs: Koerper, Hash, tsHash), darf nie durch T(…) laufen – sonst würden Termine neu geschrieben.
//
// Einzahl/Mehrzahl im Englischen: {0|event|events} wählt nach dem Wert von Platzhalter 0.

using System.Globalization;
using System.Text.RegularExpressions;

namespace TeamsSync;

static class Sprache
{
    public static bool Englisch { get; private set; }

    /// "de" oder "en"; alles andere (auch null und "auto") folgt der Anzeigesprache von Windows.
    public static void Setze(string? wahl) => Englisch = wahl?.Trim().ToLowerInvariant() switch
    {
        "de" => false,
        "en" => true,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de"
    };

    public static string T(string deutsch) => Englisch && Tabelle.TryGetValue(deutsch, out var en) ? en : deutsch;

    public static string T(string deutsch, params object?[] werte)
    {
        var muster = T(deutsch);
        if (Englisch)
            muster = Mehrzahl.Replace(muster, m =>
                werte[int.Parse(m.Groups[1].Value)] is 1 ? m.Groups[2].Value : m.Groups[3].Value);
        return string.Format(CultureInfo.InvariantCulture, muster, werte);
    }

    static readonly Regex Mehrzahl = new(@"\{(\d+)\|([^|{}]*)\|([^|{}]*)\}", RegexOptions.Compiled);

    static readonly Dictionary<string, string> Tabelle = new()
    {
        // ---------------- Einstieg ----------------
        ["Unbekanntes Argument: {0} (siehe --hilfe)"] = "Unknown argument: {0} (see --help)",

        // ---------------- Abgleich: Meldungen und Protokoll ----------------
        ["unbekannte Zeitzone '{0}' -> {1}"] = "unknown time zone '{0}' -> {1}",
        ["{0}: nur ganze Minuten von 0 bis 40320 (4 Wochen), als Zahl oder Liste"] = "{0}: only whole minutes from 0 to 40320 (4 weeks), as a number or a list",
        ["teams-sync läuft bereits (z. B. die geplante Aufgabe) – später erneut versuchen."] = "teams-sync is already running (for example, the scheduled task) – try again later.",
        ["teams-sync läuft bereits – beendet."] = "teams-sync is already running – exiting.",
        ["icsUrl und kalenderId müssen gesetzt sein"] = "icsUrl and kalenderId must be set",
        ["TROCKENLAUF – es wird nichts geschrieben"] = "DRY RUN – nothing will be written",
        ["ABBRUCH: {0}"] = "ABORTED: {0}",
        ["Konfiguration fehlt: {0} (siehe --hilfe)"] = "Configuration missing: {0} (see --help)",
        ["icsUrl und kalenderId müssen in teams-sync.json stehen"] = "teams-sync.json must contain icsUrl and kalenderId",
        ["HTTP {0} (Ratenbegrenzung), warte {1:0} s"] = "HTTP {0} (rate limit), waiting {1:0} s",
        ["FEHLER {0} {1}: DTSTART nicht lesbar"] = "ERROR {0} {1}: cannot read DTSTART",
        ["{0} nur in Stufe {1} übernommen: {2} (vorher: {3})"] = "{0}: only accepted at level \"{1}\": {2} (before: {3})",
        ["FEHLER {0} {1}: {2}"] = "ERROR {0} {1}: {2}",
        ["Voll"] = "full",
        ["OhneAusnahmen"] = "without exception dates",
        ["OhneSerie"] = "without recurrence",
        ["Minimal"] = "minimal",
        ["ICS HTTP {0}, kein VCALENDAR"] = "ICS HTTP {0}, no VCALENDAR",
        ["ICS nicht ladbar: {0}"] = "Cannot load ICS feed: {0}",
        ["ICS geladen: {0} VEVENTs"] = "ICS feed loaded: {0} {0|VEVENT|VEVENTs}",
        ["Hauptermine: {0}, Serien-Ausnahmen: {1}, abgesagt: {2}"] = "Events: {0}, series exceptions: {1}, canceled: {2}",
        [", ohne DTSTART: {0}"] = ", without DTSTART: {0}",
        ["Kalender-Standard"] = "calendar default",
        ["keine"] = "none",
        ["Erinnerungen: VALARM im Feed bei {0} Terminen"] = "Reminders: VALARM in the feed for {0} {0|event|events}",
        [" (ignoriert)"] = " (ignored)",
        [", sonst Termine: {0}, ganztägig: {1}"] = ", otherwise timed events: {0}, all-day: {1}",
        ["Terminliste HTTP {0}: {1}"] = "Event list HTTP {0}: {1}",
        ["Google: {0} Einträge, davon {1} aktive Hauptermine"] = "Google: {0} {0|entry|entries}, {1} active {1|event|events}",
        ["FEHLER {0}: DTSTART nicht lesbar"] = "ERROR {0}: cannot read DTSTART",
        ["würde ändern: {0}"] = "would update: {0}",
        [" (wiederherstellen)"] = " (restore)",
        ["würde anlegen: {0}"] = "would create: {0}",
        ["Ändern"] = "Update",
        ["Anlegen"] = "Create",
        ["Einzeltermin"] = "Single occurrence",
        ["würde Einzeltermin absagen: {0} [{1}]"] = "would cancel single occurrence: {0} [{1}]",
        ["FEHLER Absage {0}: HTTP {1} {2}"] = "ERROR canceling {0}: HTTP {1} {2}",
        ["würde Einzeltermin setzen: {0} [{1}]"] = "would set single occurrence: {0} [{1}]",
        ["{0} Termine ohne Sync-Kennung im Zielkalender bleiben unangetastet"] = "{0} {0|event|events} without a sync mark in the target calendar left untouched",
        ["LÖSCHSCHUTZ: Feed ist leer – {0} Löschungen ausgelassen"] = "DELETE PROTECTION: feed is empty – skipped {0} {0|deletion|deletions}",
        ["LÖSCHSCHUTZ: Feed hat nur {0} Termine bei {1} in Google – {2} Löschungen ausgelassen"] = "DELETE PROTECTION: feed has only {0} {0|event|events}, Google has {1} – skipped {2} {2|deletion|deletions}",
        ["zu löschen: {0}"] = "to delete: {0}",
        [" (Aufräumlauf)"] = " (cleanup run)",
        ["würde löschen: {0} ({1})"] = "would delete: {0} ({1})",
        ["… {0} gelöscht"] = "… {0} deleted",
        ["LÖSCHFEHLER {0}: HTTP {1} {2}"] = "DELETE ERROR {0}: HTTP {1} {2}",
        ["Google-Kontingent erschöpft (quotaExceeded) – Rest im nächsten Lauf"] = "Google quota exhausted (quotaExceeded) – the rest follows in the next run",
        ["fertig: neu={0} geändert={1} unverändert={2} einzeltermine={3} gelöscht={4} fehler={5}"] = "done: new={0} updated={1} unchanged={2} occurrences={3} deleted={4} errors={5}",
        ["  Instanz {0} vorhanden"] = "  Instance {0} exists",
        ["  Instanz {0} nicht gefunden (HTTP {1})"] = "  Instance {0} not found (HTTP {1})",

        // ---------------- Google-Konto ----------------
        ["(gespeichert) {0}"] = "(saved) {0}",
        ["(nicht in der Liste) {0}"] = "(not in the list) {0}",
        ["{0}  (Hauptkalender)"] = "{0}  (primary calendar)",
        ["Nicht bei Google angemeldet (Token fehlt: {0})"] = "Not signed in to Google (token missing: {0})",
        ["Token-Datei nicht lesbar: {0}"] = "Cannot read token file: {0}",
        ["Token enthält kein refresh_token – neu anmelden"] = "The token contains no refresh_token – sign in again",
        ["Client-Daten fehlen (weder im Token noch in {0})"] = "Client data missing (neither in the token nor in {0})",
        ["Google-Anmeldung abgelaufen oder widerrufen (invalid_grant) – in der Oberfläche neu anmelden"] = "Google sign-in expired or revoked (invalid_grant) – sign in again in the Teams-Sync window",
        ["Token-Erneuerung HTTP {0}: {1}"] = "Token refresh HTTP {0}: {1}",
        ["Token-Antwort ohne access_token"] = "Token response without access_token",
        ["Token: Netzfehler ({0}), neuer Versuch"] = "Token: network error ({0}), retrying",
        ["Browser wird geöffnet. Falls nicht, diese Adresse im Browser öffnen:"] = "Opening your browser. If it does not open, go to this address:",
        ["Browser ließ sich nicht öffnen: {0}"] = "Could not open the browser: {0}",
        ["Token-Austausch HTTP {0}: {1}"] = "Token exchange HTTP {0}: {1}",
        ["Der Zugriff auf Google Kalender wurde nicht erlaubt – bei der Anmeldung den Haken für den Kalender setzen"] = "Access to Google Calendar was not granted – select the calendar checkbox when you sign in",
        ["Google hat kein refresh_token geliefert – unter myaccount.google.com/permissions den Zugriff entfernen und neu anmelden"] = "Google did not return a refresh_token – remove the access at myaccount.google.com/permissions and sign in again",
        ["Nicht gefunden"] = "Not found",
        ["Anmeldung abgebrochen"] = "Sign-in canceled",
        ["Google meldet: {0}. Dieses Fenster kann geschlossen werden."] = "Google says: {0}. You can close this window.",
        ["Google-Anmeldung abgebrochen: {0}"] = "Google sign-in canceled: {0}",
        ["Anmeldung ungültig"] = "Sign-in not valid",
        ["Die Antwort passt nicht zu dieser Anmeldung."] = "The response does not match this sign-in.",
        ["Anmeldung: Prüfwert (state) passt nicht – abgebrochen"] = "Sign-in: check value (state) does not match – canceled",
        ["Anmeldung empfangen"] = "Sign-in received",
        ["Zurück zu Teams-Sync: Dort steht, ob die Verbindung mit Google geklappt hat. Dieses Fenster kann geschlossen werden."] = "Go back to Teams-Sync to see whether the connection to Google worked. You can close this window.",
        ["Kalenderliste HTTP {0}: {1}"] = "Calendar list HTTP {0}: {1}",
        ["Kalender anlegen HTTP {0}: {1}"] = "Create calendar HTTP {0}: {1}",
        ["Antwort ohne Kalender-ID"] = "Response without a calendar ID",

        // ---------------- Fenster: feste Beschriftungen ----------------
        ["Quelle (ICS-Feed)"] = "Source (ICS feed)",
        ["Google-Konto"] = "Google account",
        ["Zielkalender"] = "Target calendar",
        ["Zeitzone"] = "Time zone",
        ["Erinnerung"] = "Reminder",
        ["Automatik"] = "Schedule",
        ["Automatisch"] = "Automatic",
        ["Prüfen"] = "Check",
        ["Anmelden …"] = "Sign in…",
        ["Anmeldung abbrechen"] = "Cancel sign-in",
        ["Client-Datei …"] = "Client file…",
        ["Aktualisieren"] = "Refresh",
        ["Neuer Kalender …"] = "New calendar…",
        ["Einrichten …"] = "Set up…",
        ["Speichern"] = "Save",
        ["Trockenlauf"] = "Dry run",
        ["Jetzt synchronisieren"] = "Sync now",
        ["Vor Termin benachrichtigen"] = "Notify before events",
        ["Minuten vorher"] = "minutes before",
        ["ICS-Adresse des Kalenders, z. B. aus Outlook im Web: Einstellungen → Kalender → Freigegebene Kalender → Kalender veröffentlichen"] = "ICS address of the calendar, for example from Outlook on the web: Settings → Calendar → Shared calendars → Publish a calendar",
        ["client_secret.json (OAuth-Client „Desktop-App“) aus der Google Cloud Console übernehmen"] = "Import client_secret.json (OAuth client of type \"Desktop app\") from the Google Cloud console",
        ["Nur lesen: zeigt, was angelegt, geändert und gelöscht würde – mit den Werten im Fenster, ohne zu speichern"] = "Read only: shows what would be created, updated, and deleted – uses the values in this window without saving them",
        ["Speichert die Einstellungen und gleicht sofort ab"] = "Saves the settings and syncs right away",
        ["Aus: Termine ohne Erinnerung im Feed bekommen in Google keine Benachrichtigung"] = "Off: events without a reminder in the feed get no notification in Google",
        ["Minuten vor Beginn, 0 bis 999 (0 = bei Beginn)"] = "Minutes before the start, 0 to 999 (0 = at the start)",
        ["Geplante Aufgabe „Teams-Sync“ anlegen oder ersetzen (läuft als SYSTEM, braucht Adminrechte)"] = "Create or replace the scheduled task \"Teams-Sync\" (runs as SYSTEM, needs administrator rights)",

        // ---------------- Fenster: Meldungen ----------------
        ["Der Abgleich läuft noch – bitte das Ende abwarten."] = "The sync is still running – please wait until it is done.",
        ["FEHLER: {0}"] = "ERROR: {0}",
        ["Sprache nicht gespeichert: {0}"] = "Language not saved: {0}",
        ["Noch keine Einstellungen – {0} wird beim Speichern angelegt."] = "No settings yet – {0} is created when you save.",
        ["teams-sync.json nicht lesbar ({0}) – startet leer."] = "Cannot read teams-sync.json ({0}) – starting with empty settings.",
        ["Teams-Sync {0} – Arbeitsordner {1}"] = "Teams-Sync {0} – working folder {1}",
        ["ICS-Adresse eintragen und „Prüfen“ drücken."] = "Enter the ICS address and click \"Check\".",
        ["„Prüfen“ lädt den Feed und zählt die Termine."] = "\"Check\" loads the feed and counts the events.",
        ["— letzte Einträge aus {0} —"] = "— latest entries from {0} —",
        ["Log nicht lesbar: {0}"] = "Cannot read log: {0}",
        ["Angemeldet als {0}"] = "Signed in as {0}",
        ["Angemeldet"] = "Signed in",
        ["Nicht angemeldet – „Anmelden …“ öffnet den Browser."] = "Not signed in – \"Sign in…\" opens your browser.",
        ["Nicht angemeldet. Zuerst die Client-Datei (client_secret.json) aus der Google Cloud Console laden."] = "Not signed in. First load the client file (client_secret.json) from the Google Cloud console.",
        ["Bitte eine vollständige http(s)-Adresse des ICS-Feeds eintragen."] = "Please enter the full http(s) address of the ICS feed.",
        ["lade …"] = "loading…",
        ["Kein Kalender unter dieser Adresse (HTTP {0})."] = "No calendar at this address (HTTP {0}).",
        ["OK – „{0}“: "] = "OK – \"{0}\": ",
        ["{0} Termine (davon {1} Serien), {2} geänderte Einzeltermine."] = "{0} {0|event|events} ({1} recurring), {2} changed {2|occurrence|occurrences}.",
        ["Feed geprüft: {0}"] = "Feed checked: {0}",
        ["{0} Min"] = "{0} min",
        ["Bitte eine Zahl von 0 bis 999 eintragen (0 = bei Beginn)."] = "Please enter a number from 0 to 999 (0 = at the start).",
        ["In teams-sync.json stehen {0} – das bleibt so, solange du hier nichts änderst."] = "teams-sync.json contains {0} – this stays as it is unless you change something here.",
        ["Bisher keine Vorgabe: Es gilt die Standard-Benachrichtigung des Google-Kalenders. Beim nächsten Speichern ohne Haken bleibt das so."] = "Not set yet: the default notification of the Google calendar applies. Saving without the check mark keeps it that way.",
        ["Termine mit Uhrzeit bekommen in Google keine Benachrichtigung."] = "Timed events get no notification in Google.",
        ["Benachrichtigung bei Beginn der Termine mit Uhrzeit."] = "Notification when timed events start.",
        ["Benachrichtigung {0} Minuten vor Beginn der Termine mit Uhrzeit."] = "Notification {0} {0|minute|minutes} before timed events start.",
        ["Ganztägige Termine: {0}."] = "All-day events: {0}.",
        ["Standard des Google-Kalenders"] = "default of the Google calendar",
        ["keine Benachrichtigung"] = "no notification",
        ["Geändert, noch nicht gespeichert – der nächste Abgleich schreibt die betroffenen Termine einmal neu."] = "Changed, not saved yet – the next sync rewrites the affected events once.",
        ["Es fehlen die Google-Client-Daten.\n\nIn der Google Cloud Console (APIs & Dienste → Anmeldedaten) einen OAuth-Client vom Typ „Desktop-App“ anlegen, die JSON-Datei herunterladen und mit „Client-Datei …“ übernehmen."] = "The Google client data is missing.\n\nIn the Google Cloud console (Google Auth platform → Clients), create an OAuth client of type \"Desktop app\", download the JSON file, and import it with \"Client file…\".",
        ["Die Client-Datei ist vom Typ „Webanwendung“. Die Anmeldung braucht normalerweise einen Client vom Typ „Desktop-App“. Trotzdem versuchen?"] = "The client file is of type \"Web application\". Sign-in normally needs a client of type \"Desktop app\". Try anyway?",
        ["Google-Anmeldung: im Browser das Konto wählen und den Kalenderzugriff erlauben (max. 5 Minuten) …"] = "Google sign-in: choose your account in the browser and allow calendar access (5 minutes at most)…",
        [" – Token gespeichert in {0}"] = " – token saved to {0}",
        ["Anmeldung abgebrochen oder Zeit abgelaufen."] = "Sign-in canceled or timed out.",
        ["client_secret.json aus der Google Cloud Console"] = "client_secret.json from the Google Cloud console",
        ["Alle Dateien"] = "All files",
        ["Die Datei enthält keine client_id/client_secret."] = "The file contains no client_id/client_secret.",
        ["Client-Datei übernommen nach {0}"] = "Client file copied to {0}",
        [" (Achtung: Typ Webanwendung)"] = " (note: type is Web application)",
        ["Erst bei Google anmelden."] = "Sign in to Google first.",
        ["{0} beschreibbare Kalender geladen."] = "Loaded {0} writable {0|calendar|calendars}.",
        ["Kalenderliste nicht ladbar: {0}"] = "Cannot load the calendar list: {0}",
        ["Kalender wählen oder „Neuer Kalender …“."] = "Choose a calendar or click \"New calendar…\".",
        ["Nach der Anmeldung erscheinen hier deine Kalender."] = "Your calendars appear here after you sign in.",
        ["Hauptkalender gewählt: Die Feed-Termine landen zwischen deinen eigenen. Eigene Termine löscht der Abgleich nicht, empfohlen ist aber ein eigener Kalender."] = "Primary calendar selected: feed events will be mixed with your own. The sync does not delete your own events, but a separate calendar is recommended.",
        ["   – geändert, noch nicht gespeichert"] = "   – changed, not saved yet",
        ["Neuer Kalender"] = "New calendar",
        ["Name des neuen Google-Kalenders:"] = "Name of the new Google calendar:",
        ["Kalender „{0}“ angelegt: {1}"] = "Calendar \"{0}\" created: {1}",
        ["Abbrechen"] = "Cancel",
        ["Bitte einen Zielkalender wählen."] = "Please choose a target calendar.",
        ["Unbekannte Zeitzone „{0}“ – z. B. Europe/Berlin."] = "Unknown time zone \"{0}\" – use a name like America/New_York.",
        ["Erinnerung: bitte die Minuten vor dem Termin als Zahl von 0 bis 999 eintragen."] = "Reminder: please enter the minutes before the event as a number from 0 to 999.",
        ["Wirklich in den Hauptkalender synchronisieren?\n\nAlle Feed-Termine landen dann zwischen deinen eigenen Terminen. Ein eigener Kalender (z. B. „Teams“) lässt sich am Handy getrennt ein- und ausblenden."] = "Really sync to your primary calendar?\n\nAll feed events will then be mixed with your own events. A separate calendar (for example, \"Teams\") can be shown and hidden on its own on your phone.",
        ["Zielkalender wechseln?\n\nIm neuen Kalender werden beim nächsten Abgleich alle Termine angelegt. Der bisherige Kalender bleibt, wie er ist (dort nichts mehr gelöscht oder aktualisiert)."] = "Change the target calendar?\n\nThe next sync creates all events in the new calendar. The previous calendar stays as it is (nothing is deleted or updated there anymore).",
        ["Gespeichert: {0}"] = "Saved: {0}",
        ["— Trockenlauf (es wird nichts geschrieben) —"] = "— Dry run (nothing will be written) —",
        ["— Abgleich —"] = "— Sync —",
        ["Ergebnis: OK"] = "Result: OK",
        ["Ergebnis: fertig, aber mit Einzelfehlern (siehe oben)"] = "Result: done, but some events failed (see above)",
        ["Ergebnis: abgebrochen (siehe oben)"] = "Result: aborted (see above)",
        ["Ergebnis: läuft gerade schon (geplante Aufgabe) – gleich noch einmal versuchen"] = "Result: already running (scheduled task) – try again in a moment",
        ["Ergebnis: Code {0}"] = "Result: code {0}",

        // ---------------- Geplante Aufgabe ----------------
        ["prüfe …"] = "checking…",
        ["Status nicht lesbar."] = "Cannot read the status.",
        ["Keine geplante Aufgabe „{0}“ – „Einrichten …“ legt sie an."] = "No scheduled task \"{0}\" – \"Set up…\" creates it.",
        ["Aufgabe nicht lesbar: {0}"] = "Cannot read the task: {0}",
        ["alle {0} Min"] = "every {0} min",
        ["mit Einzelfehlern"] = "some events failed",
        ["abgebrochen"] = "aborted",
        ["lief schon"] = "was already running",
        ["läuft gerade"] = "running now",
        ["noch nie gelaufen"] = "has not run yet",
        ["bereit"] = "ready",
        ["läuft"] = "running",
        ["AUS"] = "DISABLED",
        ["Aufgabe „{0}“: {1}, {2}, als {3}"] = "Task \"{0}\": {1}, {2}, as {3}",
        [", zuletzt {0} → {1}"] = ", last run {0} → {1}",
        ["Ruft eine andere Datei auf: {0}"] = "Runs a different file: {0}",
        ["Geplante Aufgabe"] = "Scheduled task",
        ["Aufgabe „{0}“ anlegen bzw. ersetzen: läuft als SYSTEM, auch ohne Anmeldung.\nAbstand in Minuten:"] = "Create or replace the task \"{0}\": runs as SYSTEM, even when nobody is signed in.\nInterval in minutes:",
        ["Bitte eine Minutenzahl zwischen 1 und 1439 eingeben."] = "Please enter a number of minutes from 1 to 1439.",
        ["Erst die Einstellungen speichern."] = "Save the settings first.",
        ["Pfad der exe unbekannt"] = "Path of the exe unknown",
        ["Pfad zu lang für die Aufgabenplanung (max. 261 Zeichen)."] = "Path too long for Task Scheduler (261 characters at most).",
        ["Einrichten abgebrochen (keine Adminrechte erteilt)."] = "Setup canceled (administrator rights not granted).",
        ["schtasks ließ sich nicht starten"] = "Could not start schtasks",
        ["schtasks meldet Fehler (Exit {0})."] = "schtasks reported an error (exit code {0}).",
        ["Aufgabe „{0}“ eingerichtet: alle {1} Min als SYSTEM → {2} --sync"] = "Task \"{0}\" set up: every {1} min as SYSTEM → {2} --sync",
    };
}
