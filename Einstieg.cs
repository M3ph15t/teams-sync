// Einstieg: Oberfläche oder Abgleich.
// Ohne Argumente öffnet sich die Oberfläche – außer der Aufruf kommt von SYSTEM oder aus einer
// nicht interaktiven Sitzung (geplante Aufgabe, Dienst, SSH). Dann läuft wie bisher der Abgleich.

using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

using static TeamsSync.Sprache;

namespace TeamsSync;

static class Einstieg
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        string ordner = AppContext.BaseDirectory;
        bool trocken = false, aufraeumen = false, hilfe = false;
        string? modus = null, sprache = null;
        // Sprache zuerst: auch Meldungen zu den übrigen Argumenten sollen schon passen.
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i].ToLowerInvariant() is "--sprache" or "--language") sprache = args[i + 1].ToLowerInvariant();
        Sprache.Setze(sprache);
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--ordner" or "--folder" when i + 1 < args.Length: ordner = args[++i]; break;
                case "--sprache" or "--language" when i + 1 < args.Length && args[i + 1].ToLowerInvariant() is "auto" or "de" or "en": i++; break;
                case "--trocken" or "--dry-run": trocken = true; break;
                case "--aufraeumen" or "--cleanup": aufraeumen = true; break;
                case "--sync": modus = "sync"; break;
                case "--gui": modus = "gui"; break;
                case "--hilfe": case "-h": case "/?": case "--help": hilfe = true; break;
                default:
                    Konsole();
                    Console.Error.WriteLine(T("Unbekanntes Argument: {0} (siehe --hilfe)", args[i]));
                    return 2;
            }
        }
        ordner = Path.GetFullPath(ordner);
        if (sprache == null) Sprache.Setze(SpracheAusKonfig(ordner));
        if (hilfe) { Konsole(); Console.WriteLine(Sync.Hilfe); return 0; }

        modus ??= (trocken || aufraeumen || OhneBildschirm()) ? "sync" : "gui";
        if (modus == "gui")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Fenster(ordner));
            return 0;
        }

        Konsole();
        return Sync.Ausfuehren(ordner, trocken, aufraeumen);
    }

    /// Feld „sprache“ aus teams-sync.json (auto, de, en); fehlt es oder ist die Datei nicht lesbar: null.
    static string? SpracheAusKonfig(string ordner)
    {
        try
        {
            var n = JsonNode.Parse(File.ReadAllText(Path.Combine(ordner, "teams-sync.json")))?["sprache"];
            return n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        }
        catch { return null; }
    }

    static bool OhneBildschirm()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return id.IsSystem || !Environment.UserInteractive;
        }
        catch { return false; }
    }

    /// WinExe hat keine eigene Konsole: an die des Aufrufers (cmd/PowerShell) anhängen.
    /// Umgeleitete Ausgabe (Pipe/Datei) funktioniert ohnehin.
    static void Konsole()
    {
        AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
    }
}
