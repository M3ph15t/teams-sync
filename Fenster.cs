// Oberfläche: Quelle (ICS-Feed), Google-Anmeldung, Zielkalender, Zeitzone, Erinnerung, geplante Aufgabe,
// Trockenlauf und Abgleich. Schreibt teams-sync.json im Arbeitsordner (unbekannte Schlüssel bleiben).

using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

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
        Text = "Vor Termin benachrichtigen", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 10, 3)
    };
    readonly TextBox txtErinnerung = new() { Width = 46, MaxLength = 3, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left };
    readonly Label lblErinnerungEinheit = new() { Text = "Minuten vorher", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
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
    readonly Button btnPruefen = Knopf("Prüfen"), btnAnmelden = Knopf("Anmelden …"), btnClient = Knopf("Client-Datei …"),
                    btnKalLaden = Knopf("Aktualisieren"), btnKalNeu = Knopf("Neuer Kalender …"),
                    btnAufgabe = Knopf("Einrichten …"), btnSpeichern = Knopf("Speichern"),
                    btnTrocken = Knopf("Trockenlauf"), btnSync = Knopf("Jetzt synchronisieren");

    CancellationTokenSource? anmeldung;
    bool syncLaeuft;

    static Label Hinweis(bool schwarz = false) => new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6),
        ForeColor = schwarz ? SystemColors.ControlText : SystemColors.GrayText, MaximumSize = new Size(900, 0)
    };

    static Button Knopf(string text) => new()
    {
        Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(6, 1, 6, 1), Margin = new Padding(3), UseVisualStyleBackColor = true
    };

    string TokenPfad => Sync.Pfad(ordner, Str("token", "token.json"));
    string SecretPfad => Sync.Pfad(ordner, Str("clientSecret", "client_secret.json"));
    string LogPfad => Sync.Pfad(ordner, Str("log", "sync.log"));
    string Str(string k, string d) => konfig[k] is JsonValue v && v.TryGetValue<string>(out var s) && s != "" ? s : d;

    public Fenster(string ordner)
    {
        this.ordner = ordner;
        konfigPfad = Path.Combine(ordner, "teams-sync.json");
        Text = "Teams-Sync – " + ordner;
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(980, 700);
        MinimumSize = new Size(780, 560);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(10) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        int zeile = 0;
        void Zeile(string titel, Control mitte, params Control[] knoepfe)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (titel != "")
                t.Controls.Add(new Label
                {
                    Text = titel, AutoSize = true, Anchor = AnchorStyles.Left,
                    Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 6, 14, 3)
                }, 0, zeile);
            t.Controls.Add(mitte, 1, zeile);
            if (mitte is Label && knoepfe.Length == 0) t.SetColumnSpan(mitte, 2);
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

        Zeile("Quelle (ICS-Feed)", txtUrl, btnPruefen);
        Zeile("", lblFeed);
        Zeile("Google-Konto", lblKonto, btnAnmelden, btnClient);
        Zeile("Zielkalender", cboKalender, btnKalLaden, btnKalNeu);
        Zeile("", lblKalender);
        Zeile("Zeitzone", txtZone);
        var erinnerung = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Margin = Padding.Empty, Anchor = AnchorStyles.Left
        };
        erinnerung.Controls.AddRange(new Control[] { chkErinnerung, txtErinnerung, lblErinnerungEinheit });
        Zeile("Erinnerung", erinnerung);
        Zeile("", lblErinnerung);
        Zeile("Automatik", lblAufgabe, btnAufgabe);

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

        var tip = new ToolTip();
        tip.SetToolTip(txtUrl, "ICS-Adresse des Kalenders, z. B. aus Outlook im Web: Einstellungen → Kalender → Freigegebene Kalender → Kalender veröffentlichen");
        tip.SetToolTip(btnClient, "client_secret.json (OAuth-Client „Desktop-App“) aus der Google Cloud Console übernehmen");
        tip.SetToolTip(btnTrocken, "Nur lesen: zeigt, was angelegt, geändert und gelöscht würde – mit den Werten im Fenster, ohne zu speichern");
        tip.SetToolTip(btnSync, "Speichert die Einstellungen und gleicht sofort ab");
        tip.SetToolTip(chkErinnerung, "Aus: Termine ohne Erinnerung im Feed bekommen in Google keine Benachrichtigung");
        tip.SetToolTip(txtErinnerung, "Minuten vor Beginn, 0 bis 999 (0 = bei Beginn)");
        tip.SetToolTip(btnAufgabe, "Geplante Aufgabe „Teams-Sync“ anlegen oder ersetzen (läuft als SYSTEM, braucht Adminrechte)");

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
                MessageBox.Show(this, "Der Abgleich läuft noch – bitte das Ende abwarten.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        Log("FEHLER: " + m);
        MessageBox.Show(this, m, "Teams-Sync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    bool Frage(string text) =>
        MessageBox.Show(this, text, "Teams-Sync", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    // ---------------- Start ----------------
    async Task Starten()
    {
        try
        {
            if (File.Exists(konfigPfad)) konfig = JsonNode.Parse(File.ReadAllText(konfigPfad))?.AsObject() ?? new();
            else Log($"Noch keine Einstellungen – {konfigPfad} wird beim Speichern angelegt.");
        }
        catch (Exception ex) { Log($"teams-sync.json nicht lesbar ({ex.Message}) – startet leer."); konfig = new(); }

        Log($"Teams-Sync {Application.ProductVersion.Split('+')[0]} – Arbeitsordner {ordner}");
        txtUrl.Text = Str("icsUrl", "");
        txtZone.Text = Str("zeitzone", "Europe/Berlin");
        gespeicherteKalenderId = Str("kalenderId", "");
        ErinnerungLaden();
        KalenderListe(new List<KalenderEintrag>(), gespeicherteKalenderId);
        lblFeed.Text = txtUrl.Text == "" ? "ICS-Adresse eintragen und „Prüfen“ drücken." : "„Prüfen“ lädt den Feed und zählt die Termine.";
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
            Log($"— letzte Einträge aus {LogPfad} —");
            foreach (var z in zeilen.TakeLast(15)) Log(z.TrimEnd('\r'));
            Log("—");
        }
        catch (Exception ex) { Log("Log nicht lesbar: " + ex.Message); }
    }

    void KontoAnzeigen()
    {
        bool client = GoogleKonto.AusClientDatei(SecretPfad) != null || GoogleKonto.AusToken(TokenPfad) != null;
        if (GoogleKonto.HatToken(TokenPfad))
            lblKonto.Text = "Angemeldet" + (GoogleKonto.Konto(TokenPfad) is string k ? " als " + k : "");
        else if (client)
            lblKonto.Text = "Nicht angemeldet – „Anmelden …“ öffnet den Browser.";
        else
            lblKonto.Text = "Nicht angemeldet. Zuerst die Client-Datei (client_secret.json) aus der Google Cloud Console laden.";
    }

    // ---------------- Quelle ----------------
    async Task FeedPruefen()
    {
        var url = txtUrl.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            throw new FatalException("Bitte eine vollständige http(s)-Adresse des ICS-Feeds eintragen.");
        lblFeed.Text = "lade …";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using var res = await http.GetAsync(u);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode || !text.Contains("BEGIN:VCALENDAR"))
        {
            lblFeed.Text = $"Kein Kalender unter dieser Adresse (HTTP {(int)res.StatusCode}).";
            throw new FatalException(lblFeed.Text);
        }
        var alle = Ics.Parse(text);
        // wie der Abgleich zählen: Einzeltermine ohne Serie im Feed gelten als eigenständige Termine
        var serienUids = alle.Where(e => !e.IsOverride).Select(e => e.Uid).ToHashSet();
        int ausnahmen = alle.Count(e => e.IsOverride && serienUids.Contains(e.Uid));
        int serien = alle.Count(e => !e.IsOverride && e.Get("RRULE") != null);
        var name = text.Split('\n').Select(z => z.TrimEnd('\r')).FirstOrDefault(z => z.StartsWith("X-WR-CALNAME:"))?[13..];
        lblFeed.Text = $"OK{(name != null ? $" – „{Ics.Unescape(name)}“" : "")}: {alle.Count - ausnahmen} Termine (davon {serien} Serien), {ausnahmen} geänderte Einzeltermine.";
        Log("Feed geprüft: " + lblFeed.Text);
    }

    // ---------------- Erinnerung ----------------
    List<int>? dateiMinuten, dateiGanztag;
    string? dateiFehler;

    void ErinnerungLaden()
    {
        dateiFehler = null;
        try
        {
            var c = Config.AusJson(konfig);
            dateiMinuten = c.ErinnerungMinuten;
            dateiGanztag = c.ErinnerungGanztagMinuten;
        }
        catch (FatalException ex) { dateiMinuten = dateiGanztag = null; dateiFehler = ex.Message; }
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
        static string Liste(List<int> l) => string.Join(", ", l) + " Min";
        string text;
        bool rot = false;
        if (chkErinnerung.Checked && ErinnerungGeaendert && ErinnerungEingabe() == null)
        {
            text = "Bitte eine Zahl von 0 bis 999 eintragen (0 = bei Beginn).";
            rot = true;
        }
        else if (!ErinnerungGeaendert && dateiFehler != null)
        {
            text = "teams-sync.json: " + dateiFehler;
            rot = true;
        }
        else if (!ErinnerungGeaendert && dateiMinuten is { Count: > 0 } dm && (dm.Count > 1 || dm[0] > 999))
            text = $"In teams-sync.json stehen {Liste(dm)} – das bleibt so, solange du hier nichts änderst.";
        else if (!chkErinnerung.Checked)
            text = !ErinnerungGeaendert && dateiMinuten == null
                ? "Bisher keine Vorgabe: Es gilt die Standard-Benachrichtigung des Google-Kalenders. Beim nächsten Speichern ohne Haken bleibt das so."
                : "Termine mit Uhrzeit bekommen in Google keine Benachrichtigung.";
        else
        {
            var n = ErinnerungEingabe();
            text = n == 0 ? "Benachrichtigung bei Beginn der Termine mit Uhrzeit." : $"Benachrichtigung {n} Minuten vor Beginn der Termine mit Uhrzeit.";
        }
        if (!rot)
        {
            text += " Ganztägige Termine: " + (dateiGanztag == null ? "Standard des Google-Kalenders" : dateiGanztag.Count == 0 ? "keine Benachrichtigung" : Liste(dateiGanztag)) + ".";
            if (ErinnerungGeaendert) text += "\nGeändert, noch nicht gespeichert – der nächste Abgleich schreibt die betroffenen Termine einmal neu.";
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
            MessageBox.Show(this, "Es fehlen die Google-Client-Daten.\n\nIn der Google Cloud Console (APIs & Dienste → Anmeldedaten) einen OAuth-Client vom Typ „Desktop-App“ anlegen, die JSON-Datei herunterladen und mit „Client-Datei …“ übernehmen.",
                "Teams-Sync", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (client.IstWeb && !Frage("Die Client-Datei ist vom Typ „Webanwendung“. Die Anmeldung braucht normalerweise einen Client vom Typ „Desktop-App“. Trotzdem versuchen?"))
            return;

        anmeldung = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        btnAnmelden.Text = "Anmeldung abbrechen";
        try
        {
            Log("Google-Anmeldung: im Browser das Konto wählen und den Kalenderzugriff erlauben (max. 5 Minuten) …");
            var konto = await GoogleKonto.Anmelden(client, TokenPfad, Log, anmeldung.Token);
            Log("Angemeldet" + (konto != "" ? " als " + konto : "") + $" – Token gespeichert in {TokenPfad}");
            KontoAnzeigen();
            await KalenderLaden(false);
        }
        catch (OperationCanceledException) { Log("Anmeldung abgebrochen oder Zeit abgelaufen."); }
        catch (Exception ex) { Fehler(ex); }
        finally
        {
            anmeldung.Dispose();
            anmeldung = null;
            btnAnmelden.Text = "Anmelden …";
            Activate();
        }
    }

    void ClientDateiLaden()
    {
        using var d = new OpenFileDialog { Title = "client_secret.json aus der Google Cloud Console", Filter = "JSON (*.json)|*.json|Alle Dateien|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var c = GoogleKonto.AusClientDatei(d.FileName);
        if (c == null) { Fehler(new FatalException("Die Datei enthält keine client_id/client_secret.")); return; }
        try
        {
            if (Path.GetFullPath(d.FileName) != Path.GetFullPath(SecretPfad))
            {
                if (File.Exists(SecretPfad)) File.Copy(SecretPfad, SecretPfad + ".alt", true);
                File.Copy(d.FileName, SecretPfad, true);
            }
            Log($"Client-Datei übernommen nach {SecretPfad}" + (c.IstWeb ? " (Achtung: Typ Webanwendung)" : ""));
            KontoAnzeigen();
        }
        catch (Exception ex) { Fehler(ex); }
    }

    async Task<string> AccessToken() => await GoogleKonto.AccessToken(TokenPfad, SecretPfad, Log);

    async Task KalenderLaden(bool still)
    {
        if (!GoogleKonto.HatToken(TokenPfad)) throw new FatalException("Erst bei Google anmelden.");
        var wahl = (cboKalender.SelectedItem as KalenderEintrag)?.Id ?? gespeicherteKalenderId;
        try
        {
            var liste = await GoogleKonto.Kalender(await AccessToken());
            KalenderListe(liste, wahl);
            Log($"{liste.Count} beschreibbare Kalender geladen.");
        }
        catch (FatalException ex) when (still)
        {
            lblKalender.ForeColor = Color.Firebrick;
            lblKalender.Text = "Kalenderliste nicht ladbar: " + ex.Message;
            Log("Kalenderliste nicht ladbar: " + ex.Message);
        }
    }

    void KalenderListe(List<KalenderEintrag> liste, string wahl)
    {
        cboKalender.BeginUpdate();
        cboKalender.Items.Clear();
        foreach (var k in liste) cboKalender.Items.Add(k);
        if (wahl != "" && liste.All(k => k.Id != wahl))
            cboKalender.Items.Add(new KalenderEintrag(wahl, liste.Count == 0 ? $"(gespeichert) {wahl}" : $"(nicht in der Liste) {wahl}", "", false, ""));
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
            lblKalender.Text = GoogleKonto.HatToken(TokenPfad) ? "Kalender wählen oder „Neuer Kalender …“." : "Nach der Anmeldung erscheinen hier deine Kalender.";
            return;
        }
        if (k.Primaer)
        {
            lblKalender.ForeColor = Color.Firebrick;
            lblKalender.Text = "Hauptkalender gewählt: Die Feed-Termine landen zwischen deinen eigenen. Eigene Termine löscht der Abgleich nicht, empfohlen ist aber ein eigener Kalender.";
            return;
        }
        lblKalender.ForeColor = SystemColors.GrayText;
        lblKalender.Text = $"ID: {k.Id}" + (k.Id != gespeicherteKalenderId && gespeicherteKalenderId != "" ? "   – geändert, noch nicht gespeichert" : "");
    }

    async Task NeuerKalender()
    {
        if (!GoogleKonto.HatToken(TokenPfad)) throw new FatalException("Erst bei Google anmelden.");
        var name = Eingabe("Neuer Kalender", "Name des neuen Google-Kalenders:", "Teams");
        if (string.IsNullOrWhiteSpace(name)) return;
        var zone = txtZone.Text.Trim() == "" ? "Europe/Berlin" : txtZone.Text.Trim();
        var k = await GoogleKonto.NeuerKalender(await AccessToken(), name, zone);
        Log($"Kalender „{name}“ angelegt: {k.Id}");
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
        var ab = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, AutoSize = true };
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
            throw new FatalException("Bitte eine vollständige http(s)-Adresse des ICS-Feeds eintragen.");
        if (c.KalenderId == "") throw new FatalException("Bitte einen Zielkalender wählen.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(c.Zeitzone, out _))
            throw new FatalException($"Unbekannte Zeitzone „{c.Zeitzone}“ – z. B. Europe/Berlin.");
        if (ErinnerungGeaendert)
        {
            if (!chkErinnerung.Checked) c.ErinnerungMinuten = new List<int>();
            else if (ErinnerungEingabe() is int n) c.ErinnerungMinuten = new List<int> { n };
            else throw new FatalException("Erinnerung: bitte die Minuten vor dem Termin als Zahl von 0 bis 999 eintragen.");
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
            !Frage("Wirklich in den Hauptkalender synchronisieren?\n\nAlle Feed-Termine landen dann zwischen deinen eigenen Terminen. Ein eigener Kalender (z. B. „Teams“) lässt sich am Handy getrennt ein- und ausblenden."))
            return false;
        if (gespeicherteKalenderId != "" && c.KalenderId != gespeicherteKalenderId &&
            !Frage($"Zielkalender wechseln?\n\nIm neuen Kalender werden beim nächsten Abgleich alle Termine angelegt. Der bisherige Kalender bleibt, wie er ist (dort nichts mehr gelöscht oder aktualisiert)."))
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
            if (File.Exists(konfigPfad)) File.Copy(konfigPfad, konfigPfad + ".alt", true);
            Datei.Schreiben(konfigPfad, konfig.ToJsonString(new JsonSerializerOptions
            { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception ex) { Fehler(ex); return false; }
        gespeicherteKalenderId = c.KalenderId;
        KalenderHinweis();
        ErinnerungLaden();
        Log($"Gespeichert: {konfigPfad}");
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
        Log(trocken ? "— Trockenlauf (es wird nichts geschrieben) —" : "— Abgleich —");
        try
        {
            int code = await Task.Run(() => Sync.Ausfuehren(ordner, trocken, false, c, Log));
            Log(code switch
            {
                0 => "Ergebnis: OK",
                1 => "Ergebnis: fertig, aber mit Einzelfehlern (siehe oben)",
                2 => "Ergebnis: abgebrochen (siehe oben)",
                3 => "Ergebnis: läuft gerade schon (geplante Aufgabe) – gleich noch einmal versuchen",
                _ => $"Ergebnis: Code {code}"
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
        lblAufgabe.Text = "prüfe …";
        var aus = await PowerShell("""
            try {
              $t = Get-ScheduledTask -TaskName 'Teams-Sync' -ErrorAction Stop
              $i = $t | Get-ScheduledTaskInfo
              [pscustomobject]@{
                Zustand = "$($t.State)"; Exe = "$($t.Actions[0].Execute)"; Argumente = "$($t.Actions[0].Arguments)"
                Benutzer = "$($t.Principal.UserId)"; Ergebnis = [int64]$i.LastTaskResult
                Zuletzt = if ($i.LastRunTime -and $i.LastRunTime.Year -gt 2000) { $i.LastRunTime.ToString('dd.MM.yyyy HH:mm') } else { '' }
                Intervall = (($t.Triggers | ForEach-Object { $_.Repetition.Interval }) -join ',')
              } | ConvertTo-Json -Compress
            } catch { [pscustomobject]@{ Fehler = $_.Exception.Message } | ConvertTo-Json -Compress }
            """);
        JsonNode? j = null;
        try { j = JsonNode.Parse(aus); } catch { }
        if (j == null) { lblAufgabe.Text = "Status nicht lesbar."; return; }
        string S(string k) => j[k] is JsonValue v ? v.ToString() : "";
        if (S("Fehler") != "")
        {
            lblAufgabe.Text = S("Fehler").Contains("MSFT_ScheduledTask")
                ? $"Keine geplante Aufgabe „{AufgabenName}“ – „Einrichten …“ legt sie an."
                : "Aufgabe nicht lesbar: " + S("Fehler");
            return;
        }
        var intervall = S("Intervall");
        var m = System.Text.RegularExpressions.Regex.Match(intervall, @"PT(?:(\d+)H)?(?:(\d+)M)?");
        if (m.Success && (m.Groups[1].Success || m.Groups[2].Success))
            intervall = "alle " + ((m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 60 : 0) + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0)) + " Min";
        long erg = long.TryParse(S("Ergebnis"), out var e) ? e : -1;
        var ergText = erg switch
        {
            0 => "OK", 1 => "mit Einzelfehlern", 2 => "abgebrochen", 3 => "lief schon",
            267009 => "läuft gerade", 267011 => "noch nie gelaufen", _ => $"Code {erg}"
        };
        var zustand = S("Zustand") switch { "Ready" => "bereit", "Running" => "läuft", "Disabled" => "AUS", var z => z };
        var text = $"Aufgabe „{AufgabenName}“: {zustand}, {intervall}, als {S("Benutzer")}" +
                   (S("Zuletzt") != "" ? $", zuletzt {S("Zuletzt")} → {ergText}" : "");
        var exe = Environment.ProcessPath ?? "";
        if (!string.Equals(Path.GetFullPath(S("Exe").Trim('"') is var x && x != "" ? x : "."), exe, StringComparison.OrdinalIgnoreCase))
            text += $"\nRuft eine andere Datei auf: {S("Exe")}";
        lblAufgabe.ForeColor = zustand == "AUS" ? Color.Firebrick : SystemColors.ControlText;
        lblAufgabe.Text = text;
    }

    async Task AufgabeEinrichten()
    {
        var eingabe = Eingabe("Geplante Aufgabe", $"Aufgabe „{AufgabenName}“ anlegen bzw. ersetzen: läuft als SYSTEM, auch ohne Anmeldung.\nAbstand in Minuten:", "5");
        if (eingabe == null) return;
        if (!int.TryParse(eingabe, out var min) || min < 1 || min > 1439) throw new FatalException("Bitte eine Minutenzahl zwischen 1 und 1439 eingeben.");
        if (!File.Exists(konfigPfad)) throw new FatalException("Erst die Einstellungen speichern.");

        var exe = Environment.ProcessPath ?? throw new FatalException("Pfad der exe unbekannt");
        var exeOrdner = Path.GetFullPath(Path.GetDirectoryName(exe)!).TrimEnd('\\');
        var tr = $"\\\"{exe}\\\" --sync" +
                 (!string.Equals(exeOrdner, ordner.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? $" --ordner \\\"{ordner.TrimEnd('\\')}\\\"" : "");
        if (tr.Length > 261) throw new FatalException("Pfad zu lang für die Aufgabenplanung (max. 261 Zeichen).");
        var psi = new ProcessStartInfo("schtasks.exe",
            $"/Create /F /TN \"{AufgabenName}\" /SC MINUTE /MO {min} /RU SYSTEM /RL HIGHEST /TR \"{tr}\"")
        { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { Log("Einrichten abgebrochen (keine Adminrechte erteilt)."); return; }
        if (p == null) throw new FatalException("schtasks ließ sich nicht starten");
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new FatalException($"schtasks meldet Fehler (Exit {p.ExitCode}).");
        Log($"Aufgabe „{AufgabenName}“ eingerichtet: alle {min} Min als SYSTEM → {exe} --sync");
        await AufgabeStatus();
    }
}
