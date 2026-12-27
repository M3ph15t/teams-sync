// Oberfläche: Quelle (ICS-Feed), Google-Anmeldung, Zielkalender, Zeitzone, Erinnerung, geplante Aufgabe,
// Trockenlauf und Abgleich. Schreibt teams-sync.json im Arbeitsordner (unbekannte Schlüssel bleiben).

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using static TeamsSync.Sprache;

namespace TeamsSync;

sealed class Fenster : Form
{
    const string AufgabenName = "Teams-Sync";

    readonly string ordner, konfigPfad;
    JsonObject konfig = new();
    string gespeicherteKalenderId = "";

    readonly TextBox txtUrl = new() { Dock = DockStyle.Fill };
    readonly Label lblFeed = Hinweis();
    readonly Label lblKonto = Hinweis(schwarz: true);
    readonly ComboBox cboKalender = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly Label lblKalender = Hinweis();
    readonly TextBox txtZone = new() { Width = 220, Anchor = AnchorStyles.Left };
    readonly Label lblAufgabe = Hinweis(schwarz: true);
    readonly CheckBox chkErinnerung = new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 10, 3)
    };
    readonly TextBox txtErinnerung = new() { Width = 46, MaxLength = 3, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left };
    readonly Label lblErinnerungEinheit = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
    readonly Label lblErinnerung = Hinweis();
    // Stand aus teams-sync.json – erinnerungMinuten wird nur geschrieben, wenn im Fenster etwas anders ist
    // (so bleiben z. B. mehrere Werte aus der Datei erhalten, solange niemand das Feld anfasst).
    bool geladenAktiv;
    string geladenMinuten = "";
    readonly TextBox txtLog = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
        Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), BackColor = SystemColors.Window
    };
    readonly Button btnPruefen = Knopf(), btnAnmelden = Knopf(), btnClient = Knopf(), btnKalLaden = Knopf(), btnKalNeu = Knopf(),
                    btnAufgabe = Knopf(), btnSpeichern = Knopf(), btnTrocken = Knopf(), btnSync = Knopf();
    readonly ComboBox cboSprache = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left };
    static readonly string[] Sprachen = { "auto", "de", "en" };
    bool spracheWirdGesetzt;
    // Aktueller Text je Steuerelement und Tooltip – beim Sprachwechsel wird alles neu geholt.
    readonly Dictionary<Control, Func<string>> texte = new(), tipps = new();
    readonly ToolTip tip = new();
    List<KalenderEintrag> kalenderListe = new();

    CancellationTokenSource? anmeldung;
    bool syncLaeuft;

    static Label Hinweis(bool schwarz = false) => new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6),
        ForeColor = schwarz ? SystemColors.ControlText : SystemColors.GrayText, MaximumSize = new Size(900, 0)
    };

    static Button Knopf() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(6, 1, 6, 1), Margin = new Padding(3), UseVisualStyleBackColor = true
    };

    string TokenPfad => Sync.Pfad(ordner, Str("token", "token.json"));
    string SecretPfad => Sync.Pfad(ordner, Str("clientSecret", "client_secret.json"));
    string LogPfad => Sync.Pfad(ordner, Str("log", "sync.log"));
    string Str(string k, string d) => konfig[k] is JsonValue v && v.TryGetValue<string>(out var s) && s != "" ? s : d;

    /// Beschriftung setzen und für den Sprachwechsel merken.
    void Zeige(Control c, Func<string> text) { texte[c] = text; c.Text = text(); }
    void Tipp(Control c, Func<string> text) { tipps[c] = text; tip.SetToolTip(c, text()); }

    /// Zeitzone, solange keine festgelegt ist: bei der Ersteinrichtung die von Windows, sonst wie der Abgleich.
    string VorgabeZone() =>
        !konfig.ContainsKey("icsUrl") && TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : "Europe/Berlin";

    public Fenster(string ordner)
    {
        this.ordner = ordner;
        konfigPfad = Path.Combine(ordner, "teams-sync.json");
        Text = "Teams-Sync – " + ordner;
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(980, 730);
        MinimumSize = new Size(800, 680);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(10) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        int zeile = 0;
        void Zeile(Func<string>? titel, Control mitte, params Control[] knoepfe)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (titel != null)
            {
                var l = new Label
                {
                    AutoSize = true, Anchor = AnchorStyles.Left,
                    Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 6, 14, 3)
                };
                Zeige(l, titel);
                t.Controls.Add(l, 0, zeile);
            }
            t.Controls.Add(mitte, 1, zeile);
            if (knoepfe.Length == 0) t.SetColumnSpan(mitte, 2);
            if (knoepfe.Length > 0)
            {
                var f = new FlowLayoutPanel
                {
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                    Margin = Padding.Empty, Anchor = AnchorStyles.Left
                };
                f.Controls.AddRange(knoepfe);
                t.Controls.Add(f, 2, zeile);
            }
            zeile++;
        }

        Zeile(() => T("Quelle (ICS-Feed)"), txtUrl, btnPruefen);
        Zeile(null, lblFeed);
        Zeile(() => T("Google-Konto"), lblKonto, btnAnmelden, btnClient);
        Zeile(() => T("Zielkalender"), cboKalender, btnKalLaden, btnKalNeu);
        Zeile(null, lblKalender);
        Zeile(() => T("Zeitzone"), txtZone);
        var erinnerung = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Margin = Padding.Empty, Anchor = AnchorStyles.Left
        };
        erinnerung.Controls.AddRange(new Control[] { chkErinnerung, txtErinnerung, lblErinnerungEinheit });
        Zeile(() => T("Erinnerung"), erinnerung);
        Zeile(null, lblErinnerung);
        Zeile(() => T("Automatik"), lblAufgabe, btnAufgabe);
        Zeile(() => "Sprache / Language", cboSprache);

        var aktionen = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Anchor = AnchorStyles.Left, Margin = new Padding(0, 12, 0, 4)
        };
        btnSync.Font = new Font(Font, FontStyle.Bold);
        aktionen.Controls.AddRange(new Control[] { btnSpeichern, btnTrocken, btnSync });
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(aktionen, 0, zeile);
        t.SetColumnSpan(aktionen, 3);
        zeile++;
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.Controls.Add(txtLog, 0, zeile);
        t.SetColumnSpan(txtLog, 3);
        Controls.Add(t);

        Zeige(btnPruefen, () => T("Prüfen"));
        Zeige(btnAnmelden, () => T("Anmelden …"));
        Zeige(btnClient, () => T("Client-Datei …"));
        Zeige(btnKalLaden, () => T("Aktualisieren"));
        Zeige(btnKalNeu, () => T("Neuer Kalender …"));
        Zeige(btnAufgabe, () => T("Einrichten …"));
        Zeige(btnSpeichern, () => T("Speichern"));
        Zeige(btnTrocken, () => T("Trockenlauf"));
        Zeige(btnSync, () => T("Jetzt synchronisieren"));
        Zeige(chkErinnerung, () => T("Vor Termin benachrichtigen"));
        Zeige(lblErinnerungEinheit, () => T("Minuten vorher"));
        SprachListe("auto");

        Tipp(txtUrl, () => T("ICS-Adresse des Kalenders, z. B. aus Outlook im Web: Einstellungen → Kalender → Freigegebene Kalender → Kalender veröffentlichen"));
        Tipp(btnClient, () => T("client_secret.json (OAuth-Client „Desktop-App“) aus der Google Cloud Console übernehmen"));
        Tipp(btnTrocken, () => T("Nur lesen: zeigt, was angelegt, geändert und gelöscht würde – mit den Werten im Fenster, ohne zu speichern"));
        Tipp(btnSync, () => T("Speichert die Einstellungen und gleicht sofort ab"));
        Tipp(chkErinnerung, () => T("Aus: Termine ohne Erinnerung im Feed bekommen in Google keine Benachrichtigung"));
        Tipp(txtErinnerung, () => T("Minuten vor Beginn, 0 bis 999 (0 = bei Beginn)"));
        Tipp(btnAufgabe, () => T("Geplante Aufgabe „Teams-Sync“ anlegen oder ersetzen (läuft als SYSTEM, braucht Adminrechte)"));

        btnPruefen.Click += async (_, _) => await Schritt(FeedPruefen);
        btnAnmelden.Click += async (_, _) => await Anmelden();
        btnClient.Click += (_, _) => ClientDateiLaden();
        btnKalLaden.Click += async (_, _) => await Schritt(() => KalenderLaden(false));
        btnKalNeu.Click += async (_, _) => await Schritt(NeuerKalender);
        btnAufgabe.Click += async (_, _) => await Schritt(AufgabeEinrichten);
        btnSpeichern.Click += (_, _) => Speichern();
        btnTrocken.Click += async (_, _) => await Abgleich(true);
        btnSync.Click += async (_, _) => await Abgleich(false);
        cboKalender.SelectedIndexChanged += (_, _) => KalenderHinweis();
        cboSprache.SelectedIndexChanged += (_, _) => { if (!spracheWirdGesetzt) SpracheWechseln(Sprachen[cboSprache.SelectedIndex]); };
        chkErinnerung.CheckedChanged += (_, _) =>
        {
            txtErinnerung.Visible = lblErinnerungEinheit.Visible = chkErinnerung.Checked;
            if (chkErinnerung.Checked && txtErinnerung.Text.Trim() == "") txtErinnerung.Text = "15";
            ErinnerungHinweis();
        };
        txtErinnerung.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true; };
        txtErinnerung.TextChanged += (_, _) => ErinnerungHinweis();
        Shown += async (_, _) => await Starten();
        FormClosing += (_, e) =>
        {
            if (syncLaeuft)
            {
                MessageBox.Show(this, T("Der Abgleich läuft noch – bitte das Ende abwarten."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                e.Cancel = true;
            }
            anmeldung?.Cancel();
        };
    }

    // ---------------- Hilfen ----------------
    void Log(string z)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => Log(z)); } catch (InvalidOperationException) { } return; }
        txtLog.AppendText(z + Environment.NewLine);
    }

    async Task Schritt(Func<Task> aktion)
    {
        UseWaitCursor = true;
        try { await aktion(); }
        catch (Exception ex) { Fehler(ex); }
        finally { UseWaitCursor = false; }
    }

    void Fehler(Exception ex)
    {
        var m = ex is FatalException or HttpRequestException or IOException or UnauthorizedAccessException ? ex.Message : ex.ToString();
        Log(T("FEHLER: {0}", m));
        MessageBox.Show(this, m, "Teams-Sync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    bool Frage(string text) =>
        MessageBox.Show(this, text, "Teams-Sync", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    // ---------------- Sprache ----------------
    void SprachListe(string wahl)
    {
        spracheWirdGesetzt = true;
        cboSprache.Items.Clear();
        cboSprache.Items.AddRange(new object[] { T("Automatisch"), "Deutsch", "English" });
        cboSprache.SelectedIndex = Math.Max(0, Array.IndexOf(Sprachen, wahl));
        spracheWirdGesetzt = false;
    }

    /// Fenster sofort umstellen und nur das Feld „sprache“ in teams-sync.json speichern;
    /// andere, noch nicht gespeicherte Eingaben bleiben im Fenster stehen.
    void SpracheWechseln(string wahl)
    {
        Setze(wahl);
        SuspendLayout();
        foreach (var (c, text) in texte) c.Text = text();
        foreach (var (c, text) in tipps) tip.SetToolTip(c, text());
        SprachListe(wahl);
        DateiVorgabenLesen();
        ErinnerungHinweis();
        KontoAnzeigen();
        KalenderListe(kalenderListe, (cboKalender.SelectedItem as KalenderEintrag)?.Id ?? gespeicherteKalenderId);
        ResumeLayout(true);

        if (!File.Exists(konfigPfad) && wahl == "auto") return;
        try
        {
            var datei = File.Exists(konfigPfad) ? JsonNode.Parse(File.ReadAllText(konfigPfad))?.AsObject() ?? new() : new JsonObject();
            foreach (var j in new[] { datei, konfig })
                if (wahl == "auto") j.Remove("sprache"); else j["sprache"] = wahl;
            KonfigSchreiben(datei);
        }
        catch (Exception ex) { Log(T("Sprache nicht gespeichert: {0}", ex.Message)); }
    }

    void KonfigSchreiben(JsonObject j)
    {
        if (File.Exists(konfigPfad)) File.Copy(konfigPfad, konfigPfad + ".alt", true);
        Datei.Schreiben(konfigPfad, j.ToJsonString(new JsonSerializerOptions
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    // ---------------- Start ----------------
    async Task Starten()
    {
        try
        {
            if (File.Exists(konfigPfad)) konfig = JsonNode.Parse(File.ReadAllText(konfigPfad))?.AsObject() ?? new();
            else Log(T("Noch keine Einstellungen – {0} wird beim Speichern angelegt.", konfigPfad));
        }
        catch (Exception ex) { Log(T("teams-sync.json nicht lesbar ({0}) – startet leer.", ex.Message)); konfig = new(); }

        Log(T("Teams-Sync {0} – Arbeitsordner {1}", Application.ProductVersion.Split('+')[0], ordner));
        SprachListe(Str("sprache", "auto"));
        txtUrl.Text = Str("icsUrl", "");
        txtZone.Text = Str("zeitzone", VorgabeZone());
        gespeicherteKalenderId = Str("kalenderId", "");
        ErinnerungLaden();
        KalenderListe(new List<KalenderEintrag>(), gespeicherteKalenderId);
        Zeige(lblFeed, () => txtUrl.Text == "" ? T("ICS-Adresse eintragen und „Prüfen“ drücken.") : T("„Prüfen“ lädt den Feed und zählt die Termine."));
        LogEnde();
        KontoAnzeigen();
        await Schritt(AufgabeStatus);
        if (GoogleKonto.HatToken(TokenPfad)) await Schritt(() => KalenderLaden(true));
    }

    void LogEnde()
    {
        try
        {
            if (!File.Exists(LogPfad)) return;
            using var fs = new FileStream(LogPfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var zeilen = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Log(T("— letzte Einträge aus {0} —", LogPfad));
            foreach (var z in zeilen.TakeLast(15)) Log(z.TrimEnd('\r'));
            Log("—");
        }
        catch (Exception ex) { Log(T("Log nicht lesbar: {0}", ex.Message)); }
    }

    void KontoAnzeigen()
    {
        bool client = GoogleKonto.AusClientDatei(SecretPfad) != null || GoogleKonto.AusToken(TokenPfad) != null;
        if (GoogleKonto.HatToken(TokenPfad))
            lblKonto.Text = GoogleKonto.Konto(TokenPfad) is string k ? T("Angemeldet als {0}", k) : T("Angemeldet");
        else if (client)
            lblKonto.Text = T("Nicht angemeldet – „Anmelden …“ öffnet den Browser.");
        else
            lblKonto.Text = T("Nicht angemeldet. Zuerst die Client-Datei (client_secret.json) aus der Google Cloud Console laden.");
    }

    // ---------------- Quelle ----------------
    async Task FeedPruefen()
    {
        var url = txtUrl.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            throw new FatalException(T("Bitte eine vollständige http(s)-Adresse des ICS-Feeds eintragen."));
        Zeige(lblFeed, () => T("lade …"));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using var res = await http.GetAsync(u);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode || !text.Contains("BEGIN:VCALENDAR"))
        {
            int status = (int)res.StatusCode;
            Zeige(lblFeed, () => T("Kein Kalender unter dieser Adresse (HTTP {0}).", status));
            throw new FatalException(lblFeed.Text);
        }
        var alle = Ics.Parse(text);
        // wie der Abgleich zählen: Einzeltermine ohne Serie im Feed gelten als eigenständige Termine
        var serienUids = alle.Where(e => !e.IsOverride).Select(e => e.Uid).ToHashSet();
        int ausnahmen = alle.Count(e => e.IsOverride && serienUids.Contains(e.Uid));
        int serien = alle.Count(e => !e.IsOverride && e.Get("RRULE") != null);
        var name = text.Split('\n').Select(z => z.TrimEnd('\r')).FirstOrDefault(z => z.StartsWith("X-WR-CALNAME:"))?[13..];
        int termine = alle.Count - ausnahmen;
        Zeige(lblFeed, () => (name != null ? T("OK – „{0}“: ", Ics.Unescape(name)) : "OK: ") +
                             T("{0} Termine (davon {1} Serien), {2} geänderte Einzeltermine.", termine, serien, ausnahmen));
        Log(T("Feed geprüft: {0}", lblFeed.Text));
    }

    // ---------------- Erinnerung ----------------
    List<int>? dateiMinuten, dateiGanztag;
    string? dateiFehler;

    void DateiVorgabenLesen()
    {
        dateiFehler = null;
        try
        {
            var c = Config.AusJson(konfig);
            dateiMinuten = c.ErinnerungMinuten;
            dateiGanztag = c.ErinnerungGanztagMinuten;
        }
        catch (FatalException ex) { dateiMinuten = dateiGanztag = null; dateiFehler = ex.Message; }
    }

    void ErinnerungLaden()
    {
        DateiVorgabenLesen();
        // Einzelwert 0–999 lässt sich im Feld zeigen; Liste oder größere Zahl: erstes Element zeigen, Hinweis ausgeben
        geladenAktiv = dateiMinuten is { Count: > 0 };
        geladenMinuten = geladenAktiv && dateiMinuten![0] <= 999 ? dateiMinuten[0].ToString() : "";
        txtErinnerung.Text = geladenAktiv ? geladenMinuten : "15";
        chkErinnerung.Checked = geladenAktiv;
        txtErinnerung.Visible = lblErinnerungEinheit.Visible = geladenAktiv;
        ErinnerungHinweis();
    }

    bool ErinnerungGeaendert =>
        chkErinnerung.Checked != geladenAktiv || (chkErinnerung.Checked && txtErinnerung.Text.Trim() != geladenMinuten);

    /// Minuten aus dem Feld; null, wenn die Eingabe nicht passt.
    int? ErinnerungEingabe() =>
        int.TryParse(txtErinnerung.Text.Trim(), System.Globalization.NumberStyles.None, null, out var n) && n is >= 0 and <= 999 ? n : null;

    void ErinnerungHinweis()
    {
        static string Liste(List<int> l) => T("{0} Min", string.Join(", ", l));
        string text;
        bool rot = false;
        if (chkErinnerung.Checked && ErinnerungGeaendert && ErinnerungEingabe() == null)
        {
            text = T("Bitte eine Zahl von 0 bis 999 eintragen (0 = bei Beginn).");
            rot = true;
        }
        else if (!ErinnerungGeaendert && dateiFehler != null)
        {
            text = "teams-sync.json: " + dateiFehler;
            rot = true;
        }
        else if (!ErinnerungGeaendert && dateiMinuten is { Count: > 0 } dm && (dm.Count > 1 || dm[0] > 999))
            text = T("In teams-sync.json stehen {0} – das bleibt so, solange du hier nichts änderst.", Liste(dm));
        else if (!chkErinnerung.Checked)
            text = !ErinnerungGeaendert && dateiMinuten == null
                ? T("Bisher keine Vorgabe: Es gilt die Standard-Benachrichtigung des Google-Kalenders. Beim nächsten Speichern ohne Haken bleibt das so.")
                : T("Termine mit Uhrzeit bekommen in Google keine Benachrichtigung.");
        else
        {
            var n = ErinnerungEingabe();
            text = n == 0 ? T("Benachrichtigung bei Beginn der Termine mit Uhrzeit.") : T("Benachrichtigung {0} Minuten vor Beginn der Termine mit Uhrzeit.", n);
        }
        if (!rot)
        {
            text += " " + T("Ganztägige Termine: {0}.", dateiGanztag == null ? T("Standard des Google-Kalenders") : dateiGanztag.Count == 0 ? T("keine Benachrichtigung") : Liste(dateiGanztag));
            if (ErinnerungGeaendert) text += "\n" + T("Geändert, noch nicht gespeichert – der nächste Abgleich schreibt die betroffenen Termine einmal neu.");
        }
        lblErinnerung.ForeColor = rot ? Color.Firebrick : SystemColors.GrayText;
        lblErinnerung.Text = text;
    }

    // ---------------- Google ----------------
    async Task Anmelden()
    {
        if (anmeldung != null) { anmeldung.Cancel(); return; }
        var client = GoogleKonto.AusClientDatei(SecretPfad) ?? GoogleKonto.AusToken(TokenPfad);
        if (client == null)
        {
            MessageBox.Show(this, T("Es fehlen die Google-Client-Daten.\n\nIn der Google Cloud Console (APIs & Dienste → Anmeldedaten) einen OAuth-Client vom Typ „Desktop-App“ anlegen, die JSON-Datei herunterladen und mit „Client-Datei …“ übernehmen."),
                "Teams-Sync", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (client.IstWeb && !Frage(T("Die Client-Datei ist vom Typ „Webanwendung“. Die Anmeldung braucht normalerweise einen Client vom Typ „Desktop-App“. Trotzdem versuchen?")))
            return;

        anmeldung = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        Zeige(btnAnmelden, () => T("Anmeldung abbrechen"));
        try
        {
            Log(T("Google-Anmeldung: im Browser das Konto wählen und den Kalenderzugriff erlauben (max. 5 Minuten) …"));
            var konto = await GoogleKonto.Anmelden(client, TokenPfad, Log, anmeldung.Token);
            Log((konto != "" ? T("Angemeldet als {0}", konto) : T("Angemeldet")) + T(" – Token gespeichert in {0}", TokenPfad));
            KontoAnzeigen();
            await KalenderLaden(false);
        }
        catch (OperationCanceledException) { Log(T("Anmeldung abgebrochen oder Zeit abgelaufen.")); }
        catch (Exception ex) { Fehler(ex); }
        finally
        {
            anmeldung.Dispose();
            anmeldung = null;
            Zeige(btnAnmelden, () => T("Anmelden …"));
            Activate();
        }
    }

    void ClientDateiLaden()
    {
        using var d = new OpenFileDialog { Title = T("client_secret.json aus der Google Cloud Console"), Filter = "JSON (*.json)|*.json|" + T("Alle Dateien") + "|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var c = GoogleKonto.AusClientDatei(d.FileName);
        if (c == null) { Fehler(new FatalException(T("Die Datei enthält keine client_id/client_secret."))); return; }
        try
        {
            if (Path.GetFullPath(d.FileName) != Path.GetFullPath(SecretPfad))
            {
                if (File.Exists(SecretPfad)) File.Copy(SecretPfad, SecretPfad + ".alt", true);
                File.Copy(d.FileName, SecretPfad, true);
            }
            Log(T("Client-Datei übernommen nach {0}", SecretPfad) + (c.IstWeb ? T(" (Achtung: Typ Webanwendung)") : ""));
            KontoAnzeigen();
        }
        catch (Exception ex) { Fehler(ex); }
    }

    async Task<string> AccessToken() => await GoogleKonto.AccessToken(TokenPfad, SecretPfad, Log);

    async Task KalenderLaden(bool still)
    {
        if (!GoogleKonto.HatToken(TokenPfad)) throw new FatalException(T("Erst bei Google anmelden."));
        var wahl = (cboKalender.SelectedItem as KalenderEintrag)?.Id ?? gespeicherteKalenderId;
        try
        {
            var liste = await GoogleKonto.Kalender(await AccessToken());
            KalenderListe(liste, wahl);
            Log(T("{0} beschreibbare Kalender geladen.", liste.Count));
        }
        catch (FatalException ex) when (still)
        {
            lblKalender.ForeColor = Color.Firebrick;
            lblKalender.Text = T("Kalenderliste nicht ladbar: {0}", ex.Message);
            Log(T("Kalenderliste nicht ladbar: {0}", ex.Message));
        }
    }

    void KalenderListe(List<KalenderEintrag> liste, string wahl)
    {
        kalenderListe = liste;
        cboKalender.BeginUpdate();
        cboKalender.Items.Clear();
        foreach (var k in liste) cboKalender.Items.Add(k);
        if (wahl != "" && liste.All(k => k.Id != wahl))
            cboKalender.Items.Add(new KalenderEintrag(wahl, wahl, "", false, "")
            { Herkunft = liste.Count == 0 ? KalenderEintrag.Art.Gespeichert : KalenderEintrag.Art.Fehlt });
        var treffer = cboKalender.Items.Cast<KalenderEintrag>().FirstOrDefault(k => k.Id == wahl);
        cboKalender.SelectedItem = treffer;
        cboKalender.EndUpdate();
        KalenderHinweis();
    }

    void KalenderHinweis()
    {
        if (cboKalender.SelectedItem is not KalenderEintrag k)
        {
            lblKalender.ForeColor = SystemColors.GrayText;
            lblKalender.Text = GoogleKonto.HatToken(TokenPfad) ? T("Kalender wählen oder „Neuer Kalender …“.") : T("Nach der Anmeldung erscheinen hier deine Kalender.");
            return;
        }
        if (k.Primaer)
        {
            lblKalender.ForeColor = Color.Firebrick;
            lblKalender.Text = T("Hauptkalender gewählt: Die Feed-Termine landen zwischen deinen eigenen. Eigene Termine löscht der Abgleich nicht, empfohlen ist aber ein eigener Kalender.");
            return;
        }
        lblKalender.ForeColor = SystemColors.GrayText;
        lblKalender.Text = $"ID: {k.Id}" + (k.Id != gespeicherteKalenderId && gespeicherteKalenderId != "" ? T("   – geändert, noch nicht gespeichert") : "");
    }

    async Task NeuerKalender()
    {
        if (!GoogleKonto.HatToken(TokenPfad)) throw new FatalException(T("Erst bei Google anmelden."));
        var name = Eingabe(T("Neuer Kalender"), T("Name des neuen Google-Kalenders:"), "Teams");
        if (string.IsNullOrWhiteSpace(name)) return;
        var zone = txtZone.Text.Trim() == "" ? VorgabeZone() : txtZone.Text.Trim();
        var k = await GoogleKonto.NeuerKalender(await AccessToken(), name, zone);
        Log(T("Kalender „{0}“ angelegt: {1}", name, k.Id));
        var liste = await GoogleKonto.Kalender(await AccessToken());
        if (liste.All(x => x.Id != k.Id)) liste.Add(k);
        KalenderListe(liste, k.Id);
    }

    string? Eingabe(string titel, string text, string vorgabe)
    {
        using var f = new Form
        {
            Text = titel, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Font,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12)
        };
        var box = new TextBox { Text = vorgabe, Width = 380 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var ab = new Button { Text = T("Abbrechen"), DialogResult = DialogResult.Cancel, AutoSize = true };
        var knoepfe = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Anchor = AnchorStyles.Right };
        knoepfe.Controls.AddRange(new Control[] { ab, ok });
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Location = new Point(12, 12) };
        t.Controls.Add(new Label { Text = text, AutoSize = true });
        t.Controls.Add(box);
        t.Controls.Add(knoepfe);
        f.Controls.Add(t);
        f.AcceptButton = ok;
        f.CancelButton = ab;
        return f.ShowDialog(this) == DialogResult.OK ? box.Text.Trim() : null;
    }

    // ---------------- Einstellungen ----------------
    Config AusFormular()
    {
        var c = Config.AusJson(konfig);
        c.IcsUrl = txtUrl.Text.Trim();
        c.KalenderId = (cboKalender.SelectedItem as KalenderEintrag)?.Id ?? "";
        c.Zeitzone = txtZone.Text.Trim();
        if (!Uri.TryCreate(c.IcsUrl, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            throw new FatalException(T("Bitte eine vollständige http(s)-Adresse des ICS-Feeds eintragen."));
        if (c.KalenderId == "") throw new FatalException(T("Bitte einen Zielkalender wählen."));
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(c.Zeitzone, out _))
            throw new FatalException(T("Unbekannte Zeitzone „{0}“ – z. B. Europe/Berlin.", c.Zeitzone));
        if (ErinnerungGeaendert)
        {
            if (!chkErinnerung.Checked) c.ErinnerungMinuten = new List<int>();
            else if (ErinnerungEingabe() is int n) c.ErinnerungMinuten = new List<int> { n };
            else throw new FatalException(T("Erinnerung: bitte die Minuten vor dem Termin als Zahl von 0 bis 999 eintragen."));
        }
        return c;
    }

    bool Speichern()
    {
        Config c;
        try { c = AusFormular(); }
        catch (Exception ex) { Fehler(ex); return false; }

        var gewaehlt = cboKalender.SelectedItem as KalenderEintrag;
        if (gewaehlt?.Primaer == true && c.KalenderId != gespeicherteKalenderId &&
            !Frage(T("Wirklich in den Hauptkalender synchronisieren?\n\nAlle Feed-Termine landen dann zwischen deinen eigenen Terminen. Ein eigener Kalender (z. B. „Teams“) lässt sich am Handy getrennt ein- und ausblenden.")))
            return false;
        if (gespeicherteKalenderId != "" && c.KalenderId != gespeicherteKalenderId &&
            !Frage(T("Zielkalender wechseln?\n\nIm neuen Kalender werden beim nächsten Abgleich alle Termine angelegt. Der bisherige Kalender bleibt, wie er ist (dort nichts mehr gelöscht oder aktualisiert).")))
            return false;

        konfig["icsUrl"] = c.IcsUrl;
        konfig["kalenderId"] = c.KalenderId;
        konfig["zeitzone"] = c.Zeitzone;
        if (ErinnerungGeaendert)
            konfig["erinnerungMinuten"] = c.ErinnerungMinuten is [var m] ? JsonValue.Create(m) : new JsonArray();
        foreach (var (k, v) in new (string, JsonNode)[] {
                     ("token", "token.json"), ("clientSecret", "client_secret.json"), ("log", "sync.log"),
                     ("loeschSchutzProzent", 50), ("pauseMs", 150) })
            if (!konfig.ContainsKey(k)) konfig[k] = v;
        try
        {
            KonfigSchreiben(konfig);
        }
        catch (Exception ex) { Fehler(ex); return false; }
        gespeicherteKalenderId = c.KalenderId;
        KalenderHinweis();
        ErinnerungLaden();
        Log(T("Gespeichert: {0}", konfigPfad));
        return true;
    }

    // ---------------- Abgleich ----------------
    async Task Abgleich(bool trocken)
    {
        Config c;
        try { c = AusFormular(); }
        catch (Exception ex) { Fehler(ex); return; }
        if (!trocken && !Speichern()) return;

        syncLaeuft = true;
        foreach (var b in new[] { btnTrocken, btnSync, btnSpeichern }) b.Enabled = false;
        UseWaitCursor = true;
        Log(trocken ? T("— Trockenlauf (es wird nichts geschrieben) —") : T("— Abgleich —"));
        try
        {
            int code = await Task.Run(() => Sync.Ausfuehren(ordner, trocken, false, c, Log));
            Log(code switch
            {
                0 => T("Ergebnis: OK"),
                1 => T("Ergebnis: fertig, aber mit Einzelfehlern (siehe oben)"),
                2 => T("Ergebnis: abgebrochen (siehe oben)"),
                3 => T("Ergebnis: läuft gerade schon (geplante Aufgabe) – gleich noch einmal versuchen"),
                _ => T("Ergebnis: Code {0}", code)
            });
        }
        finally
        {
            syncLaeuft = false;
            foreach (var b in new[] { btnTrocken, btnSync, btnSpeichern }) b.Enabled = true;
            UseWaitCursor = false;
        }
        if (!trocken) await Schritt(AufgabeStatus);
    }

    // ---------------- Geplante Aufgabe ----------------
    static async Task<string> PowerShell(string skript)
    {
        var psi = new ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " +
            Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + skript)))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi)!;
        var aus = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return aus.Trim();
    }

    async Task AufgabeStatus()
    {
        Zeige(lblAufgabe, () => T("prüfe …"));
        var aus = await PowerShell("""
            try {
              $t = Get-ScheduledTask -TaskName 'Teams-Sync' -ErrorAction Stop
              $i = $t | Get-ScheduledTaskInfo
              [pscustomobject]@{
                Zustand = "$($t.State)"; Exe = "$($t.Actions[0].Execute)"; Argumente = "$($t.Actions[0].Arguments)"
                Benutzer = "$($t.Principal.UserId)"; Ergebnis = [int64]$i.LastTaskResult
                Zuletzt = if ($i.LastRunTime -and $i.LastRunTime.Year -gt 2000) { $i.LastRunTime.ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture) } else { '' }
                Intervall = (($t.Triggers | ForEach-Object { $_.Repetition.Interval }) -join ',')
              } | ConvertTo-Json -Compress
            } catch { [pscustomobject]@{ Fehler = $_.Exception.Message } | ConvertTo-Json -Compress }
            """);
        JsonNode? j = null;
        try { j = JsonNode.Parse(aus); } catch { }
        if (j == null) { Zeige(lblAufgabe, () => T("Status nicht lesbar.")); return; }
        lblAufgabe.ForeColor = j["Zustand"]?.ToString() == "Disabled" ? Color.Firebrick : SystemColors.ControlText;
        Zeige(lblAufgabe, () => AufgabeText(j));
    }

    static string AufgabeText(JsonNode j)
    {
        string S(string k) => j[k] is JsonValue v ? v.ToString() : "";
        if (S("Fehler") != "")
            return S("Fehler").Contains("MSFT_ScheduledTask")
                ? T("Keine geplante Aufgabe „{0}“ – „Einrichten …“ legt sie an.", AufgabenName)
                : T("Aufgabe nicht lesbar: {0}", S("Fehler"));
        var intervall = S("Intervall");
        var m = System.Text.RegularExpressions.Regex.Match(intervall, @"PT(?:(\d+)H)?(?:(\d+)M)?");
        if (m.Success && (m.Groups[1].Success || m.Groups[2].Success))
            intervall = T("alle {0} Min", (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 60 : 0) + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0));
        long erg = long.TryParse(S("Ergebnis"), out var e) ? e : -1;
        var ergText = erg switch
        {
            0 => "OK", 1 => T("mit Einzelfehlern"), 2 => T("abgebrochen"), 3 => T("lief schon"),
            267009 => T("läuft gerade"), 267011 => T("noch nie gelaufen"), _ => $"Code {erg}" // in beiden Sprachen gleich
        };
        var zustand = S("Zustand") switch { "Ready" => T("bereit"), "Running" => T("läuft"), "Disabled" => T("AUS"), var z => z };
        var zuletzt = S("Zuletzt");
        if (!Englisch && DateTime.TryParseExact(zuletzt, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var zeit))
            zuletzt = zeit.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        var text = T("Aufgabe „{0}“: {1}, {2}, als {3}", AufgabenName, zustand, intervall, S("Benutzer")) +
                   (zuletzt != "" ? T(", zuletzt {0} → {1}", zuletzt, ergText) : "");
        var exe = Environment.ProcessPath ?? "";
        if (!string.Equals(Path.GetFullPath(S("Exe").Trim('"') is var x && x != "" ? x : "."), exe, StringComparison.OrdinalIgnoreCase))
            text += "\n" + T("Ruft eine andere Datei auf: {0}", S("Exe"));
        return text;
    }

    async Task AufgabeEinrichten()
    {
        var eingabe = Eingabe(T("Geplante Aufgabe"), T("Aufgabe „{0}“ anlegen bzw. ersetzen: läuft als SYSTEM, auch ohne Anmeldung.\nAbstand in Minuten:", AufgabenName), "5");
        if (eingabe == null) return;
        if (!int.TryParse(eingabe, out var min) || min < 1 || min > 1439) throw new FatalException(T("Bitte eine Minutenzahl zwischen 1 und 1439 eingeben."));
        if (!File.Exists(konfigPfad)) throw new FatalException(T("Erst die Einstellungen speichern."));

        var exe = Environment.ProcessPath ?? throw new FatalException(T("Pfad der exe unbekannt"));
        var exeOrdner = Path.GetFullPath(Path.GetDirectoryName(exe)!).TrimEnd('\\');
        var tr = $"\\\"{exe}\\\" --sync" +
                 (!string.Equals(exeOrdner, ordner.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? $" --ordner \\\"{ordner.TrimEnd('\\')}\\\"" : "");
        if (tr.Length > 261) throw new FatalException(T("Pfad zu lang für die Aufgabenplanung (max. 261 Zeichen)."));
        var psi = new ProcessStartInfo("schtasks.exe",
            $"/Create /F /TN \"{AufgabenName}\" /SC MINUTE /MO {min} /RU SYSTEM /RL HIGHEST /TR \"{tr}\"")
        { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { Log(T("Einrichten abgebrochen (keine Adminrechte erteilt).")); return; }
        if (p == null) throw new FatalException(T("schtasks ließ sich nicht starten"));
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new FatalException(T("schtasks meldet Fehler (Exit {0}).", p.ExitCode));
        Log(T("Aufgabe „{0}“ eingerichtet: alle {1} Min als SYSTEM → {2} --sync", AufgabenName, min, exe));
        await AufgabeStatus();
    }
}
