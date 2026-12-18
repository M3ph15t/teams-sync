// Einstieg: Oberfläche oder Abgleich.
// Ohne Argumente öffnet sich die Oberfläche – außer der Aufruf kommt von SYSTEM oder aus einer
// nicht interaktiven Sitzung (geplante Aufgabe, Dienst, SSH). Dann läuft wie bisher der Abgleich.

using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace TeamsSync;

static class Einstieg
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        string ordner = AppContext.BaseDirectory;
        bool trocken = false, aufraeumen = false, hilfe = false;
        string? modus = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--ordner" when i + 1 < args.Length: ordner = args[++i]; break;
                case "--trocken": trocken = true; break;
                case "--aufraeumen": aufraeumen = true; break;
                case "--sync": modus = "sync"; break;
                case "--gui": modus = "gui"; break;
                case "--hilfe": case "-h": case "/?": case "--help": hilfe = true; break;
                default:
                    Konsole();
                    Console.Error.WriteLine($"Unbekanntes Argument: {args[i]} (siehe --hilfe)");
                    return 2;
            }
        }
        ordner = Path.GetFullPath(ordner);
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
