// Google: Token erneuern, Anmeldung (OAuth 2.0 für Desktop-Apps mit Loopback + PKCE),
// Kalenderliste und neuen Kalender anlegen. Ohne Google-Bibliotheken, nur HttpClient.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using static TeamsSync.Sprache;

namespace TeamsSync;

sealed record ClientDaten(string Id, string Secret, bool IstWeb);

sealed record KalenderEintrag(string Id, string Name, string Rolle, bool Primaer, string Zeitzone)
{
    /// Platzhalter für einen Kalender aus der Konfiguration, der (noch) nicht in der geladenen Liste steht.
    public enum Art { AusListe, Gespeichert, Fehlt }
    public Art Herkunft { get; init; } = Art.AusListe;

    public override string ToString() => Herkunft switch
    {
        Art.Gespeichert => T("(gespeichert) {0}", Name),
        Art.Fehlt => T("(nicht in der Liste) {0}", Name),
        _ => Primaer ? T("{0}  (Hauptkalender)", Name) : Name
    };
}

static class GoogleKonto
{
    public const string Scope = "https://www.googleapis.com/auth/calendar";
    const string StdTokenUri = "https://oauth2.googleapis.com/token";
    const string Api = "https://www.googleapis.com/calendar/v3";

    static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(60) };

    static string? Str(JsonNode? n, string k) => n?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static JsonNode? LeseJson(string pfad)
    {
        if (!File.Exists(pfad)) return null;
        try { return JsonNode.Parse(File.ReadAllText(pfad)); } catch { return null; }
    }

    /// client_secret.json aus der Google Cloud Console (Typ „installed“ = Desktop-App, oder „web“).
    public static ClientDaten? AusClientDatei(string pfad)
    {
        var s = LeseJson(pfad);
        if (s == null) return null;
        var inst = s["installed"] ?? s["web"] ?? s;
        var id = Str(inst, "client_id");
        var sec = Str(inst, "client_secret");
        return id != null && sec != null ? new ClientDaten(id, sec, s["installed"] == null && s["web"] != null) : null;
    }

    /// Token-Dateien im Format „authorized_user“ enthalten die Client-Daten selbst.
    public static ClientDaten? AusToken(string pfad)
    {
        var t = LeseJson(pfad);
        var id = Str(t, "client_id");
        var sec = Str(t, "client_secret");
        return id != null && sec != null ? new ClientDaten(id, sec, false) : null;
    }

    public static bool HatToken(string pfad) => Str(LeseJson(pfad), "refresh_token") != null;

    public static string? Konto(string tokenPfad)
    {
        var a = Str(LeseJson(tokenPfad), "account");
        return string.IsNullOrWhiteSpace(a) ? null : a;
    }

    // ---------------- Token erneuern ----------------
    public static async Task<string> AccessToken(string tokenPfad, string secretPfad, Action<string>? log = null)
    {
        if (!File.Exists(tokenPfad)) throw new FatalException(T("Nicht bei Google angemeldet (Token fehlt: {0})", tokenPfad));
        var tok = LeseJson(tokenPfad) ?? throw new FatalException(T("Token-Datei nicht lesbar: {0}", tokenPfad));
        var refresh = Str(tok, "refresh_token") ?? throw new FatalException(T("Token enthält kein refresh_token – neu anmelden"));
        var client = AusToken(tokenPfad) ?? AusClientDatei(secretPfad)
                     ?? throw new FatalException(T("Client-Daten fehlen (weder im Token noch in {0})", secretPfad));
        var tokenUri = Str(tok, "token_uri") ?? StdTokenUri;

        for (int versuch = 0; ; versuch++)
        {
            try
            {
                using var res = await Http.PostAsync(tokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token", ["refresh_token"] = refresh,
                    ["client_id"] = client.Id, ["client_secret"] = client.Secret
                }));
                var txt = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode)
                {
                    if ((int)res.StatusCode >= 500 && versuch < 3) { await Task.Delay(5000 * (versuch + 1)); continue; }
                    if (txt.Contains("invalid_grant"))
                        throw new FatalException(T("Google-Anmeldung abgelaufen oder widerrufen (invalid_grant) – in der Oberfläche neu anmelden"));
                    throw new FatalException(T("Token-Erneuerung HTTP {0}: {1}", (int)res.StatusCode, Sync.Kurz(txt)));
                }
                return Str(JsonNode.Parse(txt), "access_token") ?? throw new FatalException(T("Token-Antwort ohne access_token"));
            }
            catch (HttpRequestException ex) when (versuch < 3)
            {
                log?.Invoke(T("Token: Netzfehler ({0}), neuer Versuch", ex.Message));
                await Task.Delay(5000 * (versuch + 1));
            }
        }
    }

    // ---------------- Anmeldung ----------------
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// Öffnet den Browser zur Google-Anmeldung, wartet auf die Rückleitung an 127.0.0.1 und
    /// speichert das Token (Format authorized_user). Liefert die E-Mail-Adresse des Kontos.
    public static async Task<string> Anmelden(ClientDaten client, string tokenPfad, Action<string> hinweis, CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string redirect = $"http://127.0.0.1:{port}/";
            string verifier = B64(RandomNumberGenerator.GetBytes(48));
            string challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            string state = B64(RandomNumberGenerator.GetBytes(16));
            var query = new Dictionary<string, string>
            {
                ["client_id"] = client.Id, ["redirect_uri"] = redirect, ["response_type"] = "code",
                ["scope"] = Scope, ["access_type"] = "offline", ["prompt"] = "consent select_account",
                ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["state"] = state
            };
            var url = "https://accounts.google.com/o/oauth2/v2/auth?" +
                      string.Join("&", query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
            hinweis(T("Browser wird geöffnet. Falls nicht, diese Adresse im Browser öffnen:"));
            hinweis(url);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { hinweis(T("Browser ließ sich nicht öffnen: {0}", ex.Message)); }

            string code = await WarteAufRueckleitung(listener, state, ct);

            using var res = await Http.PostAsync(StdTokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code, ["client_id"] = client.Id, ["client_secret"] = client.Secret,
                ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier
            }), ct);
            var txt = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new FatalException(T("Token-Austausch HTTP {0}: {1}", (int)res.StatusCode, Sync.Kurz(txt)));
            var j = JsonNode.Parse(txt);
            var erteilt = Str(j, "scope") ?? "";
            if (!erteilt.Split(' ').Contains(Scope))
                throw new FatalException(T("Der Zugriff auf Google Kalender wurde nicht erlaubt – bei der Anmeldung den Haken für den Kalender setzen"));
            var refresh = Str(j, "refresh_token")
                          ?? throw new FatalException(T("Google hat kein refresh_token geliefert – unter myaccount.google.com/permissions den Zugriff entfernen und neu anmelden"));
            var access = Str(j, "access_token") ?? "";

            string konto = "";
            try
            {
                var (s, body) = await Get(access, $"{Api}/users/me/calendarList/primary");
                if (s == 200) konto = Str(JsonNode.Parse(body), "id") ?? "";
            }
            catch { }

            var neu = new JsonObject
            {
                ["type"] = "authorized_user",
                ["client_id"] = client.Id,
                ["client_secret"] = client.Secret,
                ["refresh_token"] = refresh,
                ["token_uri"] = StdTokenUri,
                ["scopes"] = new JsonArray(Scope),
                ["account"] = konto,
                ["angemeldet"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };
            if (File.Exists(tokenPfad)) File.Copy(tokenPfad, tokenPfad + ".alt", true);
            Datei.Schreiben(tokenPfad, neu.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return konto;
        }
        finally { listener.Stop(); }
    }

    static async Task<string> WarteAufRueckleitung(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = client.GetStream();
            string kopf;
            // Browser öffnen gern Vorab-Verbindungen ohne Anfrage: nicht ewig darauf warten.
            using (var lese = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                lese.CancelAfter(TimeSpan.FromSeconds(3));
                try { kopf = await LeseKopf(stream, lese.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { continue; }
            }
            var teile = kopf.Split("\r\n")[0].Split(' ');
            if (teile.Length < 2) continue;
            var ziel = teile[1];
            int q = ziel.IndexOf('?');
            var p = new Dictionary<string, string>();
            if (q >= 0)
                foreach (var paar in ziel[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = paar.IndexOf('=');
                    string k = eq < 0 ? paar : paar[..eq], v = eq < 0 ? "" : paar[(eq + 1)..];
                    p[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                }

            if (!p.ContainsKey("code") && !p.ContainsKey("error")) { await Antwort(stream, 404, T("Nicht gefunden")); continue; }
            if (p.TryGetValue("error", out var fehler))
            {
                await Antwort(stream, 200, Seite(T("Anmeldung abgebrochen"), T("Google meldet: {0}. Dieses Fenster kann geschlossen werden.", WebUtility.HtmlEncode(fehler))));
                throw new FatalException(T("Google-Anmeldung abgebrochen: {0}", fehler));
            }
            if (p.GetValueOrDefault("state") != state)
            {
                await Antwort(stream, 400, Seite(T("Anmeldung ungültig"), T("Die Antwort passt nicht zu dieser Anmeldung.")));
                throw new FatalException(T("Anmeldung: Prüfwert (state) passt nicht – abgebrochen"));
            }
            await Antwort(stream, 200, Seite(T("Anmeldung empfangen"), T("Zurück zu Teams-Sync: Dort steht, ob die Verbindung mit Google geklappt hat. Dieses Fenster kann geschlossen werden.")));
            return p["code"];
        }
    }

    static async Task<string> LeseKopf(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[16384];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(n), ct);
            if (r == 0) break;
            n += r;
            if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break;
        }
        return Encoding.ASCII.GetString(buf, 0, n);
    }

    static string Seite(string titel, string text) =>
        $"<!doctype html><html lang=\"{(Englisch ? "en" : "de")}\"><meta charset=\"utf-8\"><title>{titel}</title>" +
        $"<body style=\"font-family:Segoe UI,sans-serif;margin:3em\"><h2>{titel}</h2><p>{text}</p></body></html>";

    static async Task Antwort(NetworkStream s, int status, string html)
    {
        var body = Encoding.UTF8.GetBytes(html);
        var kopf = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(kopf);
        await s.WriteAsync(body);
        await s.FlushAsync();
    }

    // ---------------- Kalender ----------------
    static async Task<(int Status, string Body)> Get(string at, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new("Bearer", at);
        using var res = await Http.SendAsync(req);
        return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    /// Alle Kalender, in die das Konto schreiben darf.
    public static async Task<List<KalenderEintrag>> Kalender(string at)
    {
        var liste = new List<KalenderEintrag>();
        string? page = null;
        do
        {
            var url = $"{Api}/users/me/calendarList?minAccessRole=writer&maxResults=250" +
                      (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var (s, txt) = await Get(at, url);
            if (s != 200) throw new FatalException(T("Kalenderliste HTTP {0}: {1}", s, Sync.Kurz(txt)));
            var j = JsonNode.Parse(txt);
            foreach (var it in j?["items"]?.AsArray() ?? new JsonArray())
            {
                var id = Str(it, "id");
                if (id == null) continue;
                bool prim = it?["primary"] is JsonValue pv && pv.TryGetValue<bool>(out var b) && b;
                liste.Add(new KalenderEintrag(id, Str(it, "summaryOverride") ?? Str(it, "summary") ?? id,
                                              Str(it, "accessRole") ?? "", prim, Str(it, "timeZone") ?? ""));
            }
            page = Str(j, "nextPageToken");
        } while (page != null);
        return liste.OrderByDescending(k => k.Primaer)
                    .ThenBy(k => k.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static async Task<KalenderEintrag> NeuerKalender(string at, string name, string zeitzone)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/calendars")
        {
            Content = new StringContent(new JsonObject { ["summary"] = name, ["timeZone"] = zeitzone }.ToJsonString(),
                                        Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new("Bearer", at);
        using var res = await Http.SendAsync(req);
        var txt = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new FatalException(T("Kalender anlegen HTTP {0}: {1}", (int)res.StatusCode, Sync.Kurz(txt)));
        var id = Str(JsonNode.Parse(txt), "id") ?? throw new FatalException(T("Antwort ohne Kalender-ID"));
        return new KalenderEintrag(id, name, "owner", false, zeitzone);
    }
}

static class Datei
{
    /// Erst in eine Nachbardatei schreiben, dann ersetzen – die Aufgabe liest nie eine halbe Datei.
    public static void Schreiben(string pfad, string inhalt)
    {
        var tmp = pfad + ".neu";
        File.WriteAllText(tmp, inhalt, new UTF8Encoding(false));
        File.Move(tmp, pfad, true);
    }
}
