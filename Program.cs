// teams-sync.exe – Outlook/Teams-ICS-Feed in einen Google-Kalender spiegeln.
// Nachfolger eines früheren PowerShell-Skripts (teams-sync.ps1).
//
// Unterschiede zum PowerShell-Skript:
//  * Vergleich über einen Inhalts-Hash, der am Google-Termin selbst hängt
//    (extendedProperties.private.tsHash). Das Skript verglich SEQUENCE|DTSTAMP –
//    Outlook setzt DTSTAMP aber bei jedem Abruf neu, daher wurde jeder Lauf alles neu geschrieben.
//  * Terminliste wird vollständig geblättert (nextPageToken), auch gelöschte Termine.
//  * Ratenbegrenzung (403 rateLimitExceeded / 429 / 5xx): Wartezeit und Wiederholung statt
//    „Minimal-Fallback“, der Beschreibung und Ort weggeworfen hat.
//  * Minimal-Fallback behält iCalUID (sonst entstehen Duplikate).
//  * Serien: Hauptermin statt zufälliger Ausnahme, EXDATE wird übernommen,
//    geänderte/abgesagte Einzeltermine (RECURRENCE-ID) werden als Ausnahme gesetzt.
//  * VALARM-Unterblöcke überschreiben keine Termin-Felder mehr.
//  * Löschschutz bei leerem oder stark geschrumpftem Feed, Sperre gegen Doppelstart,
//    Log-Rotation ab 5 MB, Trockenlauf (--trocken) ohne Schreibzugriff.
//  * Ab 1.1: Löschen nur von Terminen, die die Synchronisierung selbst angelegt hat
//    (tsHash vorhanden) – eigene Termine im Zielkalender bleiben (außer --aufraeumen).
//    Oberfläche (Fenster.cs) und Google-Anmeldung (GoogleKonto.cs), Einstieg in Einstieg.cs.
//  * Ab 1.2: Erinnerungen. VALARM aus dem Feed wird übernommen; Termine ohne VALARM bekommen die
//    Vorgabe aus teams-sync.json (erinnerungMinuten / erinnerungGanztagMinuten). Der von Outlook
//    veröffentlichte Kalender enthält keine VALARM-Blöcke – dort hilft nur die Vorgabe.

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

using static TeamsSync.Sprache;

namespace TeamsSync;

record Prop(string Name, string Params, string Value);

sealed class VEvent
{
    public readonly List<Prop> Props = new();
    /// VALARM-Blöcke des Termins, je Block seine Eigenschaften (ACTION, TRIGGER, …).
    public readonly List<List<Prop>> Alarme = new();
    public Prop? Get(string n) => Props.FirstOrDefault(p => p.Name == n);
    public string Val(string n) => Get(n)?.Value ?? "";
    public IEnumerable<Prop> All(string n) => Props.Where(p => p.Name == n);
    public string Uid => Val("UID");
    public bool IsOverride => Get("RECURRENCE-ID") != null;
    public bool IsCancelled => Val("STATUS").Equals("CANCELLED", StringComparison.OrdinalIgnoreCase);
}

static class Ics
{
    public static List<VEvent> Parse(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && lines.Count > 0) lines[^1] += raw[1..];
            else lines.Add(raw);
        }
        var list = new List<VEvent>();
        VEvent? cur = null;
        List<Prop>? alarm = null;
        int nested = 0;
        foreach (var l in lines)
        {
            if (l == "BEGIN:VEVENT") { cur = new VEvent(); nested = 0; alarm = null; continue; }
            if (cur == null) continue;
            if (l == "END:VEVENT") { if (cur.Uid != "") list.Add(cur); cur = null; continue; }
            if (l.StartsWith("BEGIN:", StringComparison.Ordinal))
            {
                nested++;
                if (nested == 1 && l.Equals("BEGIN:VALARM", StringComparison.OrdinalIgnoreCase)) alarm = new();
                continue;
            }
            if (l.StartsWith("END:", StringComparison.Ordinal))
            {
                if (nested > 0) nested--;
                if (nested == 0 && alarm != null) { cur.Alarme.Add(alarm); alarm = null; }
                continue;
            }
            // Unterblöcke überschreiben keine Termin-Felder; VALARM-Felder werden getrennt gesammelt.
            if (nested > 0)
            {
                if (nested == 1 && alarm != null && ParseLine(l) is { } ap) alarm.Add(ap);
                continue;
            }
            var p = ParseLine(l);
            if (p != null) cur.Props.Add(p);
        }
        return list;
    }

    static Prop? ParseLine(string l)
    {
        bool q = false; int colon = -1;
        for (int i = 0; i < l.Length; i++)
        {
            if (l[i] == '"') q = !q;
            else if (l[i] == ':' && !q) { colon = i; break; }
        }
        if (colon <= 0) return null;
        var head = l[..colon];
        int semi = head.IndexOf(';');
        var name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
        return new Prop(name, semi < 0 ? "" : head[(semi + 1)..], l[(colon + 1)..]);
    }

    public static string Param(string pars, string key)
    {
        foreach (var part in SplitUnquoted(pars, ';'))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && part[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return part[(eq + 1)..].Trim().Trim('"');
        }
        return "";
    }

    static IEnumerable<string> SplitUnquoted(string s, char sep)
    {
        var sb = new StringBuilder(); bool q = false;
        foreach (var c in s)
        {
            if (c == '"') q = !q;
            if (c == sep && !q) { yield return sb.ToString(); sb.Clear(); }
            else sb.Append(c);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    static readonly Regex DauerMuster = new(
        @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// RFC-5545-Dauer (z. B. -PT15M, P1W, -P1DT2H) → TimeSpan; null, wenn nicht lesbar.
    public static TimeSpan? Dauer(string v)
    {
        var m = DauerMuster.Match(v.Trim());
        if (!m.Success || !Enumerable.Range(2, 5).Any(i => m.Groups[i].Success)) return null;
        int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        var t = new TimeSpan(G(2) * 7 + G(3), G(4), G(5), G(6));
        return m.Groups[1].Value == "-" ? -t : t;
    }

    public static string Unescape(string v)
    {
        var sb = new StringBuilder(v.Length);
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] == '\\' && i + 1 < v.Length)
            {
                char n = v[++i];
                sb.Append(n is 'n' or 'N' ? '\n' : n);
            }
            else sb.Append(v[i]);
        }
        return sb.ToString();
    }
}

sealed class Zonen
{
    public readonly string Default;
    readonly HashSet<string> gemeldet = new();
    readonly Action<string> log;
    public Zonen(string def, Action<string> log) { Default = def; this.log = log; }

    public string Map(string tzid)
    {
        if (string.IsNullOrWhiteSpace(tzid)) return Default;
        if (tzid.Contains('/') && TimeZoneInfo.TryConvertIanaIdToWindowsId(tzid, out _)) return tzid;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(tzid, out var iana) && iana != null) return iana;
        if (tzid.StartsWith("W. Europe", StringComparison.OrdinalIgnoreCase)) return "Europe/Berlin";
        if (tzid.StartsWith("India", StringComparison.OrdinalIgnoreCase)) return "Asia/Kolkata";
        if (gemeldet.Add(tzid)) log(T("unbekannte Zeitzone '{0}' -> {1}", tzid, Default));
        return Default;
    }

    public DateTime ToUtc(DateTime local, string iana)
    {
        try { return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.FindSystemTimeZoneById(iana)); }
        catch { return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.FindSystemTimeZoneById(Default)); }
    }
}

sealed class Config
{
    public static Config AusJson(JsonObject j)
    {
        var c = new Config();
        string S(string k, string d) => j[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : d;
        int I(string k, int d) => j[k] is JsonValue v && v.TryGetValue<int>(out var x) ? x : d;
        c.IcsUrl = S("icsUrl", "");
        c.KalenderId = S("kalenderId", "");
        c.Zeitzone = S("zeitzone", c.Zeitzone);
        c.Token = S("token", c.Token);
        c.ClientSecret = S("clientSecret", c.ClientSecret);
        c.Log = S("log", c.Log);
        c.LoeschSchutzProzent = I("loeschSchutzProzent", c.LoeschSchutzProzent);
        c.PauseMs = I("pauseMs", c.PauseMs);
        c.ErinnerungMinuten = Minuten(j["erinnerungMinuten"], "erinnerungMinuten");
        c.ErinnerungGanztagMinuten = Minuten(j["erinnerungGanztagMinuten"], "erinnerungGanztagMinuten");
        if (j["erinnerungenAusFeed"] is JsonValue af && af.TryGetValue<bool>(out var b)) c.ErinnerungenAusFeed = b;
        return c;
    }

    /// Zahl oder Liste von Zahlen (Minuten vor Beginn). Fehlt der Schlüssel oder ist er null → null.
    static List<int>? Minuten(JsonNode? n, string name)
    {
        if (n == null) return null;
        var werte = n is JsonArray a ? a.ToList() : new List<JsonNode?> { n };
        var r = new List<int>();
        foreach (var w in werte)
        {
            if (w is JsonValue v && v.TryGetValue<int>(out var x) && x is >= 0 and <= 40320) r.Add(x);
            else throw new FatalException(T("{0}: nur ganze Minuten von 0 bis 40320 (4 Wochen), als Zahl oder Liste", name));
        }
        return r.Distinct().OrderBy(x => x).ToList();
    }

    public string IcsUrl = "";
    public string KalenderId = "";
    public string Zeitzone = "Europe/Berlin";
    public string Token = "token.json";
    public string ClientSecret = "client_secret.json";
    public string Log = "sync.log";
    public int LoeschSchutzProzent = 50;
    public int PauseMs = 150;
    /// Erinnerungen (Minuten vor Beginn) für Termine ohne VALARM im Feed. null = Standard des
    /// Google-Kalenders, leere Liste = ausdrücklich keine Erinnerung.
    public List<int>? ErinnerungMinuten;
    public List<int>? ErinnerungGanztagMinuten;
    /// VALARM-Blöcke aus dem Feed als Erinnerung übernehmen.
    public bool ErinnerungenAusFeed = true;
}

sealed class FatalException(string m) : Exception(m);

static class Sync
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(120) };
    static string accessToken = "";
    static string logPath = "";
    static bool trocken;
    static bool aufraeumen;
    static bool kontingentErschoepft;
    static Zonen zonen = null!;
    static Config cfg = null!;
    static string basisUrl = "";
    static Action<string>? ausgabe;

    static void Log(string m)
    {
        var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + m;
        if (ausgabe != null) ausgabe(line); else Console.WriteLine(line);
        if (trocken || logPath == "") return;
        try { File.AppendAllText(logPath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
    }

    public static string Hilfe => Englisch ? HilfeEn : HilfeDe;

    const string HilfeDe = """
        teams-sync.exe – ICS-Feed (Outlook/Teams) in einen Google-Kalender spiegeln

          teams-sync.exe                     Oberfläche (bei Aufruf durch SYSTEM/Aufgabe: Abgleich)
          teams-sync.exe --gui               Oberfläche erzwingen
          teams-sync.exe --sync              Abgleich ohne Oberfläche
          teams-sync.exe [--ordner <Pfad>] [--trocken] [--aufraeumen] [--sprache auto|de|en]

          --ordner      Ordner mit teams-sync.json, Token und Log (Standard: Ordner der exe)
          --trocken     nur lesen und anzeigen, was geändert würde (kein Schreiben, kein Log)
          --aufraeumen  Löschschutz aus: alles im Zielkalender löschen, was nicht im Feed steht
                        (auch Termine, die nicht von der Synchronisierung stammen)
          --sprache     Sprache von Oberfläche, Ausgabe und Log (Standard: Feld sprache, sonst Windows)
          Englische Schreibweisen gehen auch: --folder, --dry-run, --cleanup, --language, --help

        teams-sync.json:
          { "icsUrl": "...", "kalenderId": "...@group.calendar.google.com",
            "zeitzone": "Europe/Berlin", "token": "token.json",
            "clientSecret": "client_secret.json", "log": "sync.log",
            "loeschSchutzProzent": 50, "pauseMs": 150,
            "erinnerungMinuten": 15, "erinnerungGanztagMinuten": [], "erinnerungenAusFeed": true,
            "sprache": "auto" }

        Erinnerungen: VALARM-Blöcke im Feed werden übernommen (Hinweis, Ton → Benachrichtigung,
        E-Mail → E-Mail; höchstens 5, nichts nach Beginn). Ohne VALARM gilt erinnerungMinuten
        bzw. für ganztägige Termine erinnerungGanztagMinuten: Zahl oder Liste (Minuten vor Beginn),
        [] = keine Erinnerung, Schlüssel weglassen = Standard des Google-Kalenders.
        Outlook/Exchange veröffentlicht Kalender ohne VALARM – dort zählt nur die Vorgabe.
        Oberfläche (ab 1.3): „Vor Termin benachrichtigen“ setzt erinnerungMinuten (0–999,
        aus = []); ganztägige Termine und Listen nur in teams-sync.json.

        Exit-Code: 0 = ok, 1 = Einzelfehler, 2 = Abbruch, 3 = läuft schon.
        """;

    const string HilfeEn = """
        teams-sync.exe – mirror an ICS feed (Outlook/Teams) into a Google calendar

          teams-sync.exe                     window (when run by SYSTEM/a scheduled task: sync)
          teams-sync.exe --gui               always open the window
          teams-sync.exe --sync              sync without a window
          teams-sync.exe [--folder <path>] [--dry-run] [--cleanup] [--language auto|de|en]

          --folder      folder with teams-sync.json, token, and log (default: folder of the exe)
          --dry-run     only read and show what would change (writes nothing, no log)
          --cleanup     turns off delete protection: deletes everything in the target calendar
                        that is not in the feed (including events not created by teams-sync)
          --language    language of window, output, and log (default: "sprache" field, then Windows)
          The German spellings work too: --ordner, --trocken, --aufraeumen, --sprache, --hilfe

        teams-sync.json (field names are German in every language):
          { "icsUrl": "...", "kalenderId": "...@group.calendar.google.com",
            "zeitzone": "America/New_York", "token": "token.json",
            "clientSecret": "client_secret.json", "log": "sync.log",
            "loeschSchutzProzent": 50, "pauseMs": 150,
            "erinnerungMinuten": 15, "erinnerungGanztagMinuten": [], "erinnerungenAusFeed": true,
            "sprache": "auto" }

        Reminders: VALARM blocks in the feed are copied (display, audio → notification,
        email → email; at most 5, none after the start). Without VALARM, erinnerungMinuten applies,
        or erinnerungGanztagMinuten for all-day events: a number or a list (minutes before the start),
        [] = no reminder, leave the field out = default of the Google calendar.
        Outlook/Exchange publishes calendars without VALARM, so only these settings count there.
        Window (since 1.3): "Notify before events" sets erinnerungMinuten (0–999, off = []);
        all-day events and lists can only be set in teams-sync.json.

        Exit code: 0 = OK, 1 = some events failed, 2 = aborted, 3 = already running.
        """;

    /// Ein Abgleich. vorgabe: Einstellungen aus der Oberfläche statt teams-sync.json,
    /// zeile: Ausgabeziel statt Konsole (Log-Datei wird trotzdem geschrieben, außer trocken).
    public static int Ausfuehren(string ordner, bool trockenlauf, bool aufraeumenModus,
                                 Config? vorgabe = null, Action<string>? zeile = null)
    {
        trocken = trockenlauf; aufraeumen = aufraeumenModus; kontingentErschoepft = false;
        accessToken = ""; logPath = ""; ausgabe = zeile;

        using var mutex = new Mutex(false, @"Global\TeamsSyncHermes");
        bool haveLock;
        try { haveLock = mutex.WaitOne(0); } catch (AbandonedMutexException) { haveLock = true; }
        if (!haveLock)
        {
            if (zeile != null) zeile(T("teams-sync läuft bereits (z. B. die geplante Aufgabe) – später erneut versuchen."));
            else Console.Error.WriteLine(T("teams-sync läuft bereits – beendet."));
            return 3;
        }

        try
        {
            cfg = vorgabe ?? LadeConfig(ordner);
            if (cfg.IcsUrl == "" || cfg.KalenderId == "") throw new FatalException(T("icsUrl und kalenderId müssen gesetzt sein"));
            logPath = Pfad(ordner, cfg.Log);
            RotiereLog();
            zonen = new Zonen(cfg.Zeitzone, Log);
            basisUrl = $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(cfg.KalenderId)}/events";
            if (trocken) Log(T("TROCKENLAUF – es wird nichts geschrieben"));
            return Lauf(ordner).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Log(T("ABBRUCH: {0}", ex is FatalException ? ex.Message : ex.ToString()));
            return 2;
        }
        finally { if (haveLock) mutex.ReleaseMutex(); ausgabe = null; }
    }

    public static string Pfad(string ordner, string p) => Path.IsPathRooted(p) ? p : Path.Combine(ordner, p);

    static Config LadeConfig(string ordner)
    {
        var f = Path.Combine(ordner, "teams-sync.json");
        if (!File.Exists(f)) throw new FatalException(T("Konfiguration fehlt: {0} (siehe --hilfe)", f));
        var c = Config.AusJson(JsonNode.Parse(File.ReadAllText(f))!.AsObject());
        if (c.IcsUrl == "" || c.KalenderId == "") throw new FatalException(T("icsUrl und kalenderId müssen in teams-sync.json stehen"));
        return c;
    }

    static void RotiereLog()
    {
        try
        {
            if (!trocken && File.Exists(logPath) && new FileInfo(logPath).Length > 5 * 1024 * 1024)
                File.Move(logPath, logPath + ".1", true);
        }
        catch { }
    }

    // ---------------- OAuth ----------------
    static async Task HoleToken(string ordner) =>
        accessToken = await GoogleKonto.AccessToken(Pfad(ordner, cfg.Token), Pfad(ordner, cfg.ClientSecret), Log);

    // ---------------- HTTP mit Wiederholung ----------------
    static async Task<(int Status, string Body)> Api(HttpMethod m, string url, JsonNode? body = null)
    {
        for (int versuch = 0; ; versuch++)
        {
            int status; string txt; TimeSpan? retryAfter = null;
            try
            {
                using var req = new HttpRequestMessage(m, url);
                req.Headers.Authorization = new("Bearer", accessToken);
                if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                using var res = await Http.SendAsync(req);
                status = (int)res.StatusCode;
                txt = await res.Content.ReadAsStringAsync();
                retryAfter = res.Headers.RetryAfter?.Delta;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (versuch >= 4) return (0, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3 * (versuch + 1)));
                continue;
            }

            bool rate = status == 429 || status >= 500 ||
                        (status == 403 && (txt.Contains("rateLimitExceeded") || txt.Contains("userRateLimitExceeded")));
            if (rate && versuch < 6)
            {
                var warte = retryAfter ?? TimeSpan.FromSeconds(Math.Pow(2, versuch + 1) + Random.Shared.NextDouble());
                if (versuch >= 2) Log(T("HTTP {0} (Ratenbegrenzung), warte {1:0} s", status, warte.TotalSeconds));
                await Task.Delay(warte);
                continue;
            }
            if (status == 403 && (txt.Contains("quotaExceeded") || txt.Contains("usageLimits")))
                kontingentErschoepft = true;
            return (status, txt);
        }
    }

    internal static string Kurz(string s)
    {
        try
        {
            var j = JsonNode.Parse(s);
            if (j?["error_description"] is JsonValue d) return $"{j["error"]}: {d}";
            var msg = j?["error"]?["message"]?.GetValue<string>();
            if (msg != null) return msg;
        }
        catch { }
        s = s.Replace('\n', ' ').Replace('\r', ' ');
        return s.Length > 300 ? s[..300] + "…" : s;
    }

    static bool Ok(int s) => s is >= 200 and < 300;

    // ---------------- Termin-Körper ----------------
    static (DateTime Dt, bool IsDate, bool Utc, string Tz)? ParseDt(Prop? p)
    {
        if (p == null) return null;
        var v = p.Value.Trim();
        if (v.Contains(',')) v = v[..v.IndexOf(',')];
        bool isDate = Ics.Param(p.Params, "VALUE").Equals("DATE", StringComparison.OrdinalIgnoreCase) || (v.Length == 8 && v.All(char.IsDigit));
        if (isDate && DateTime.TryParseExact(v[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return (d, true, false, "");
        bool utc = v.EndsWith('Z');
        var core = utc ? v[..^1] : v;
        if (DateTime.TryParseExact(core, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return (dt, false, utc, utc ? "" : zonen.Map(Ics.Param(p.Params, "TZID")));
        return null;
    }

    static JsonObject GZeit((DateTime Dt, bool IsDate, bool Utc, string Tz) t)
    {
        if (t.IsDate) return new JsonObject { ["date"] = t.Dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        var iso = t.Dt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        return t.Utc
            ? new JsonObject { ["dateTime"] = iso + "Z", ["timeZone"] = zonen.Default }
            : new JsonObject { ["dateTime"] = iso, ["timeZone"] = t.Tz };
    }

    static ((DateTime Dt, bool IsDate, bool Utc, string Tz) S, (DateTime Dt, bool IsDate, bool Utc, string Tz) E)? ZeitRoh(VEvent e)
    {
        var s = ParseDt(e.Get("DTSTART"));
        if (s == null) return null;
        var en = ParseDt(e.Get("DTEND"));
        if (en == null)
        {
            var st = s.Value;
            TimeSpan dauer = st.IsDate ? TimeSpan.FromDays(1) : TimeSpan.Zero;
            var dur = e.Val("DURATION");
            if (dur != "" && Ics.Dauer(dur) is { } d) dauer = d;
            en = (st.Dt + dauer, st.IsDate, st.Utc, st.Tz);
        }
        return (s.Value, en.Value);
    }

    static (JsonObject Start, JsonObject End)? StartEnde(VEvent e) =>
        ZeitRoh(e) is { } z ? (GZeit(z.S), GZeit(z.E)) : null;

    static DateTime AlsUtc((DateTime Dt, bool IsDate, bool Utc, string Tz) t) =>
        t.Utc ? t.Dt : zonen.ToUtc(t.Dt, t.IsDate ? zonen.Default : t.Tz);

    // ---------------- Erinnerungen ----------------
    const int MaxErinnerungen = 5;        // Grenze der Google-API je Termin
    const int MaxMinuten = 40320;         // 4 Wochen, Grenze der Google-API

    /// VALARM-Blöcke → (Methode, Minuten vor Beginn). Nicht Darstellbares (Erinnerung nach Beginn,
    /// unbekannte ACTION, unlesbarer TRIGGER) fällt weg.
    static List<(string Methode, int Minuten)> FeedErinnerungen(VEvent e)
    {
        var r = new List<(string, int)>();
        if (e.Alarme.Count == 0 || ZeitRoh(e) is not { } z) return r;
        var startUtc = AlsUtc(z.S);
        var endeUtc = AlsUtc(z.E);
        foreach (var a in e.Alarme)
        {
            var action = (a.FirstOrDefault(p => p.Name == "ACTION")?.Value ?? "").Trim().ToUpperInvariant();
            string? methode = action switch { "DISPLAY" or "AUDIO" => "popup", "EMAIL" => "email", _ => null };
            var trig = a.FirstOrDefault(p => p.Name == "TRIGGER");
            if (methode == null || trig == null) continue;
            var wert = trig.Value.Trim();
            double vorher;
            if (Ics.Param(trig.Params, "VALUE").Equals("DATE-TIME", StringComparison.OrdinalIgnoreCase) ||
                (wert.Length > 0 && char.IsDigit(wert[0])))
            {
                // absolute Zeit, laut RFC 5545 immer UTC
                if (!DateTime.TryParseExact(wert.TrimEnd('Z', 'z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture,
                                            DateTimeStyles.None, out var abs)) continue;
                vorher = (startUtc - abs).TotalMinutes;
            }
            else
            {
                if (Ics.Dauer(wert) is not { } d) continue;
                var bezug = Ics.Param(trig.Params, "RELATED").Equals("END", StringComparison.OrdinalIgnoreCase) ? endeUtc : startUtc;
                vorher = (startUtc - (bezug + d)).TotalMinutes;
            }
            int min = (int)Math.Round(vorher);
            if (min < 0) continue; // Google kennt keine Erinnerung nach Beginn
            r.Add((methode, Math.Min(min, MaxMinuten)));
        }
        return r;
    }

    /// reminders-Feld für Google oder null (= Standard des Zielkalenders, wie bis 1.1.1).
    static JsonObject? Erinnerungen(VEvent e)
    {
        var liste = cfg.ErinnerungenAusFeed ? FeedErinnerungen(e) : new();
        if (liste.Count == 0)
        {
            bool ganztag = ZeitRoh(e)?.S.IsDate ?? false;
            var vorgabe = ganztag ? cfg.ErinnerungGanztagMinuten : cfg.ErinnerungMinuten;
            if (vorgabe == null) return null;
            liste = vorgabe.Select(m => ("popup", m)).ToList();
        }
        var overrides = liste.Distinct().OrderBy(x => x.Minuten).ThenBy(x => x.Methode, StringComparer.Ordinal)
            .Take(MaxErinnerungen)
            .Select(x => (JsonNode?)new JsonObject { ["method"] = x.Methode, ["minutes"] = x.Minuten })
            .ToArray();
        return new JsonObject { ["useDefault"] = false, ["overrides"] = new JsonArray(overrides) };
    }

    static readonly Regex UntilDatum = new(@"UNTIL=(\d{8})(?=;|$)", RegexOptions.Compiled);
    static readonly Regex UntilOhneZ = new(@"UNTIL=(\d{8}T\d{6})(?=;|$)", RegexOptions.Compiled);

    static List<string> Wiederholung(VEvent e, bool mitAusnahmen)
    {
        var r = new List<string>();
        foreach (var p in e.All("RRULE"))
        {
            var rule = UntilDatum.Replace(p.Value, "UNTIL=$1T235959Z");
            rule = UntilOhneZ.Replace(rule, "UNTIL=$1Z");
            r.Add("RRULE:" + rule);
        }
        if (r.Count == 0 || !mitAusnahmen) return r;
        foreach (var name in new[] { "EXDATE", "RDATE" })
            foreach (var p in e.All(name))
            {
                var werte = p.Value.Trim();
                if (werte == "") continue;
                string par;
                if (Ics.Param(p.Params, "VALUE").Equals("DATE", StringComparison.OrdinalIgnoreCase) || (werte.Length == 8 && werte.All(char.IsDigit))) par = ";VALUE=DATE";
                else if (werte.EndsWith('Z')) par = "";
                else par = ";TZID=" + zonen.Map(Ics.Param(p.Params, "TZID"));
                r.Add($"{name}{par}:{werte}");
            }
        return r;
    }

    enum Stufe { Voll, OhneAusnahmen, OhneSerie, Minimal }

    /// Nur für die Anzeige.
    static string StufenName(Stufe s) => s switch
    {
        Stufe.OhneAusnahmen => T("OhneAusnahmen"), Stufe.OhneSerie => T("OhneSerie"), Stufe.Minimal => T("Minimal"), _ => T("Voll")
    };

    static JsonObject? Koerper(VEvent e, Stufe stufe, bool istInstanz)
    {
        var se = StartEnde(e);
        if (se == null) return null;
        var b = new JsonObject { ["summary"] = Ics.Unescape(e.Val("SUMMARY")) };
        if (stufe != Stufe.Minimal)
        {
            b["location"] = Ics.Unescape(e.Val("LOCATION"));
            b["description"] = Ics.Unescape(e.Val("DESCRIPTION"));
            bool frei = e.Val("TRANSP").Equals("TRANSPARENT", StringComparison.OrdinalIgnoreCase)
                        || e.Val("X-MICROSOFT-CDO-BUSYSTATUS").Equals("FREE", StringComparison.OrdinalIgnoreCase);
            b["transparency"] = frei ? "transparent" : "opaque";
            if (e.Val("CLASS").Equals("PRIVATE", StringComparison.OrdinalIgnoreCase)) b["visibility"] = "private";
            // Ohne Feld (null) bleibt es beim Standard des Zielkalenders – Fingerabdruck wie bis 1.1.1.
            if (Erinnerungen(e) is { } rem) b["reminders"] = rem;
        }
        b["start"] = se.Value.Start;
        b["end"] = se.Value.End;
        b["status"] = "confirmed";
        if (!istInstanz)
        {
            b["iCalUID"] = e.Uid;
            if (stufe is Stufe.Voll or Stufe.OhneAusnahmen)
            {
                var rec = Wiederholung(e, stufe == Stufe.Voll);
                if (rec.Count > 0) b["recurrence"] = new JsonArray(rec.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            }
        }
        return b;
    }

    static string Hash(JsonObject b)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(b.ToJsonString()));
        return Convert.ToHexString(bytes)[..20];
    }

    static void SetzeHash(JsonObject b, string h) =>
        b["extendedProperties"] = new JsonObject { ["private"] = new JsonObject { ["tsHash"] = h } };

    static string? HashVon(JsonNode item) => item["extendedProperties"]?["private"]?["tsHash"]?.GetValue<string>();

    static async Task Pause() { if (cfg.PauseMs > 0) await Task.Delay(cfg.PauseMs); }

    /// Schreibt einen Termin mit Ausweichstufen. Liefert die Google-ID oder null.
    static async Task<string?> Schreibe(HttpMethod m, string url, VEvent e, bool istInstanz, string hash, string was)
    {
        var stufen = istInstanz ? new[] { Stufe.Voll, Stufe.Minimal }
                                : new[] { Stufe.Voll, Stufe.OhneAusnahmen, Stufe.OhneSerie, Stufe.Minimal };
        string letzter = "";
        foreach (var st in stufen)
        {
            if (st == Stufe.OhneAusnahmen && !e.All("EXDATE").Any() && !e.All("RDATE").Any()) continue;
            if (st == Stufe.OhneSerie && e.Get("RRULE") == null) continue;
            var b = Koerper(e, st, istInstanz);
            if (b == null) { Log(T("FEHLER {0} {1}: DTSTART nicht lesbar", was, e.Uid)); return null; }
            SetzeHash(b, hash);
            var (s, txt) = await Api(m, url, b);
            await Pause();
            if (Ok(s))
            {
                if (st != Stufe.Voll) Log(T("{0} nur in Stufe {1} übernommen: {2} (vorher: {3})", was, StufenName(st), e.Uid, letzter));
                try { return JsonNode.Parse(txt)?["id"]?.GetValue<string>() ?? ""; } catch { return ""; }
            }
            letzter = $"HTTP {s} {Kurz(txt)}";
            // Nur Inhaltsfehler (400) rechtfertigen eine abgespeckte Fassung.
            if (s != 400) break;
        }
        Log(T("FEHLER {0} {1}: {2}", was, e.Uid, letzter));
        return null;
    }

    static string InstanzStempel(VEvent ov)
    {
        var r = ParseDt(ov.Get("RECURRENCE-ID"))!.Value;
        if (r.IsDate) return r.Dt.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var utc = r.Utc ? r.Dt : zonen.ToUtc(r.Dt, r.Tz);
        return utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
    }

    // ---------------- Hauptlauf ----------------
    static async Task<int> Lauf(string ordner)
    {
        await HoleToken(ordner);

        // ICS laden
        string ics = "";
        for (int v = 0; ; v++)
        {
            try
            {
                using var res = await Http.GetAsync(cfg.IcsUrl);
                ics = await res.Content.ReadAsStringAsync();
                if (res.IsSuccessStatusCode && ics.Contains("BEGIN:VCALENDAR")) break;
                if (v >= 2) throw new FatalException(T("ICS HTTP {0}, kein VCALENDAR", (int)res.StatusCode));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (v >= 2) throw new FatalException(T("ICS nicht ladbar: {0}", ex.Message));
            }
            await Task.Delay(TimeSpan.FromSeconds(10 * (v + 1)));
        }

        var alle = Ics.Parse(ics);
        Log(T("ICS geladen: {0} VEVENTs", alle.Count));

        // Hauptermine und Ausnahmen trennen
        var master = new Dictionary<string, VEvent>();
        var ausnahmen = new List<VEvent>();
        int ohneDtstart = 0;
        foreach (var e in alle)
        {
            if (e.Get("DTSTART") == null) { ohneDtstart++; continue; }
            if (e.IsOverride) { ausnahmen.Add(e); continue; }
            master[e.Uid] = e;
        }
        // Ausnahmen ohne Hauptermin im Feed werden als eigenständige Termine behandelt
        foreach (var ov in ausnahmen.Where(o => !master.ContainsKey(o.Uid)).ToList())
        {
            if (!ov.IsCancelled) master[ov.Uid] = ov;
            ausnahmen.Remove(ov);
        }
        var abgesagt = master.Values.Where(e => e.IsCancelled).Select(e => e.Uid).ToList();
        foreach (var u in abgesagt) master.Remove(u);
        Log(T("Hauptermine: {0}, Serien-Ausnahmen: {1}, abgesagt: {2}", master.Count, ausnahmen.Count, abgesagt.Count) + (ohneDtstart > 0 ? T(", ohne DTSTART: {0}", ohneDtstart) : ""));
        int mitAlarm = master.Values.Concat(ausnahmen).Count(e => e.Alarme.Count > 0);
        string V(List<int>? l) => l == null ? T("Kalender-Standard") : l.Count == 0 ? T("keine") : string.Join("/", l) + " min";
        Log(T("Erinnerungen: VALARM im Feed bei {0} Terminen", mitAlarm) + (cfg.ErinnerungenAusFeed ? "" : T(" (ignoriert)")) +
            T(", sonst Termine: {0}, ganztägig: {1}", V(cfg.ErinnerungMinuten), V(cfg.ErinnerungGanztagMinuten)));

        // Vorhandene Google-Termine vollständig lesen
        var items = new List<JsonNode>();
        string? page = null;
        do
        {
            var url = $"{basisUrl}?maxResults=2500&showDeleted=true" + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var (s, txt) = await Api(HttpMethod.Get, url);
            if (!Ok(s)) throw new FatalException(T("Terminliste HTTP {0}: {1}", s, Kurz(txt)));
            var j = JsonNode.Parse(txt)!;
            foreach (var it in j["items"]?.AsArray() ?? new JsonArray()) if (it != null) items.Add(it);
            page = j["nextPageToken"]?.GetValue<string>();
        } while (page != null);

        var gMaster = new Dictionary<string, List<JsonNode>>();
        var gById = new Dictionary<string, JsonNode>();
        foreach (var it in items)
        {
            var id = it["id"]?.GetValue<string>() ?? "";
            gById[id] = it;
            if (it["recurringEventId"] != null) continue;
            var uid = it["iCalUID"]?.GetValue<string>();
            if (uid == null) continue;
            if (!gMaster.TryGetValue(uid, out var l)) gMaster[uid] = l = new();
            l.Add(it);
        }
        static bool Aktiv(JsonNode it) => it["status"]?.GetValue<string>() != "cancelled";
        int gAktiv = gMaster.Values.Count(l => l.Any(Aktiv));
        Log(T("Google: {0} Einträge, davon {1} aktive Hauptermine", items.Count, gAktiv));

        int neu = 0, upd = 0, gleich = 0, del = 0, err = 0, ausn = 0;
        var masterIds = new Dictionary<string, string>();
        var neuGeschrieben = new HashSet<string>();
        var duplikate = new List<JsonNode>();

        foreach (var e in master.Values)
        {
            if (kontingentErschoepft) break;
            var full = Koerper(e, Stufe.Voll, false);
            if (full == null) { err++; Log(T("FEHLER {0}: DTSTART nicht lesbar", e.Uid)); continue; }
            var h = Hash(full);
            gMaster.TryGetValue(e.Uid, out var vorhanden);
            var ziel = vorhanden?.FirstOrDefault(Aktiv) ?? vorhanden?.FirstOrDefault();
            if (vorhanden != null) duplikate.AddRange(vorhanden.Where(x => x != ziel && Aktiv(x)));

            if (ziel != null)
            {
                var gid = ziel["id"]!.GetValue<string>();
                masterIds[e.Uid] = gid;
                if (Aktiv(ziel) && HashVon(ziel) == h) { gleich++; continue; }
                if (trocken) { upd++; Log(T("würde ändern: {0}", Kurz1(e)) + (Aktiv(ziel) ? "" : T(" (wiederherstellen)"))); continue; }
                var r = await Schreibe(HttpMethod.Put, $"{basisUrl}/{Uri.EscapeDataString(gid)}", e, false, h, T("Ändern"));
                if (r != null) { upd++; neuGeschrieben.Add(e.Uid); } else err++;
            }
            else
            {
                if (trocken) { neu++; Log(T("würde anlegen: {0}", Kurz1(e))); continue; }
                var r = await Schreibe(HttpMethod.Post, basisUrl, e, false, h, T("Anlegen"));
                if (r != null) { neu++; neuGeschrieben.Add(e.Uid); if (r != "") masterIds[e.Uid] = r; } else err++;
            }
        }

        // Serien-Ausnahmen (geänderte oder abgesagte Einzeltermine)
        foreach (var ov in ausnahmen)
        {
            if (kontingentErschoepft) break;
            if (!masterIds.TryGetValue(ov.Uid, out var mid) || ParseDt(ov.Get("RECURRENCE-ID")) == null) continue;
            var iid = $"{mid}_{InstanzStempel(ov)}";
            var url = $"{basisUrl}/{Uri.EscapeDataString(iid)}";
            gById.TryGetValue(iid, out var gi);
            bool serieNeu = neuGeschrieben.Contains(ov.Uid);

            if (ov.IsCancelled)
            {
                if (gi != null && !Aktiv(gi) && !serieNeu) { gleich++; continue; }
                if (trocken) { ausn++; Log(T("würde Einzeltermin absagen: {0} [{1}]", Kurz1(ov), iid)); await PruefeInstanz(url, iid); continue; }
                var (s, txt) = await Api(HttpMethod.Delete, url);
                await Pause();
                if (Ok(s) || s is 404 or 410) ausn++;
                else { err++; Log(T("FEHLER Absage {0}: HTTP {1} {2}", iid, s, Kurz(txt))); }
                continue;
            }

            var body = Koerper(ov, Stufe.Voll, true);
            if (body == null) { err++; continue; }
            var h = Hash(body);
            if (gi != null && Aktiv(gi) && HashVon(gi) == h && !serieNeu) { gleich++; continue; }
            if (trocken) { ausn++; Log(T("würde Einzeltermin setzen: {0} [{1}]", Kurz1(ov), iid)); await PruefeInstanz(url, iid); continue; }
            var rr = await Schreibe(HttpMethod.Put, url, ov, true, h, T("Einzeltermin"));
            if (rr != null) ausn++; else err++;
        }

        // Löschen: Termine, die nicht mehr im Feed stehen, und Duplikate – aber nur solche,
        // die diese Synchronisierung angelegt hat (tsHash). Eigene Termine bleiben, außer --aufraeumen.
        var kandidaten = gMaster.Where(kv => !master.ContainsKey(kv.Key)).SelectMany(kv => kv.Value).Where(Aktiv).ToList();
        kandidaten.AddRange(duplikate);
        var weg = kandidaten.Where(it => aufraeumen || HashVon(it) != null).ToList();
        if (kandidaten.Count > weg.Count)
            Log(T("{0} Termine ohne Sync-Kennung im Zielkalender bleiben unangetastet", kandidaten.Count - weg.Count));
        int grenze = gAktiv * cfg.LoeschSchutzProzent / 100;
        if (weg.Count > 0 && master.Count == 0)
        {
            Log(T("LÖSCHSCHUTZ: Feed ist leer – {0} Löschungen ausgelassen", weg.Count));
            err++;
        }
        else if (weg.Count > 0 && master.Count < grenze && !aufraeumen)
        {
            Log(T("LÖSCHSCHUTZ: Feed hat nur {0} Termine bei {1} in Google – {2} Löschungen ausgelassen", master.Count, gAktiv, weg.Count));
            err++;
        }
        else
        {
            if (weg.Count > 0) Log(T("zu löschen: {0}", weg.Count) + (aufraeumen ? T(" (Aufräumlauf)") : ""));
            foreach (var it in weg)
            {
                if (kontingentErschoepft) break;
                var gid = it["id"]!.GetValue<string>();
                var titel = it["summary"]?.GetValue<string>() ?? "";
                if (trocken) { del++; if (del <= 25) Log(T("würde löschen: {0} ({1})", titel, it["start"]?["dateTime"] ?? it["start"]?["date"])); continue; }
                var (s, txt) = await Api(HttpMethod.Delete, $"{basisUrl}/{Uri.EscapeDataString(gid)}");
                await Pause();
                if (Ok(s) || s is 404 or 410) { del++; if (del % 1000 == 0) Log(T("… {0} gelöscht", del)); }
                else { err++; Log(T("LÖSCHFEHLER {0}: HTTP {1} {2}", it["iCalUID"], s, Kurz(txt))); }
            }
        }

        if (kontingentErschoepft) { err++; Log(T("Google-Kontingent erschöpft (quotaExceeded) – Rest im nächsten Lauf")); }
        Log(T("fertig: neu={0} geändert={1} unverändert={2} einzeltermine={3} gelöscht={4} fehler={5}", neu, upd, gleich, ausn, del, err));
        return err > 0 ? 1 : 0;
    }

    static async Task PruefeInstanz(string url, string iid)
    {
        var (s, _) = await Api(HttpMethod.Get, url);
        Log(Ok(s) ? T("  Instanz {0} vorhanden", iid) : T("  Instanz {0} nicht gefunden (HTTP {1})", iid, s));
    }

    static string Kurz1(VEvent e)
    {
        var t = Ics.Unescape(e.Val("SUMMARY"));
        var d = e.Val("RECURRENCE-ID") != "" ? e.Val("RECURRENCE-ID") : e.Val("DTSTART");
        return $"{t} ({d})";
    }
}
