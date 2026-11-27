// Aufnahme der Schritte mit „aktionen“: FERDInAND im Demo-Modus starten (Temp-Ordner auf einen neutralen
// Laufwerksbuchstaben umgelenkt, damit kein Benutzername in der Statusleiste steht), Fenster auf den Aufnahmebereich
// legen und jeden Schritt einzeln mit ffmpeg (gdigrab) aufnehmen, während die Aktionen laufen. Ein Schritt dauert
// mindestens so lange wie sein Ton, länger, wenn die Aktionen länger brauchen. Aufnahmen werden wiederverwendet,
// solange sich Aktionen, Tondauern und App nicht ändern.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;

namespace TutorialBuild;

/// <summary>Aufnahme eines Schritts: Datei, nutzbare Dauer und Vorlauf (Bilder vor dem Start der Aktionen).</summary>
sealed record AufnahmeStueck(string Id, string Datei, double Dauer, double Vorlauf);

sealed record AufnahmeSitzung(string Schluessel, List<AufnahmeStueck> Stuecke);

sealed class Aufnahme(Drehbuch buch, string repo, string ausgabe)
{
    readonly VideoEinstellung v = buch.Video;
    string Ordner => Path.Combine(ausgabe, "aufnahmen");
    string App => Path.Combine(ausgabe, "app", "Ferdinand.exe");

    public Dictionary<string, AufnahmeStueck> Holen(List<Vertonung> toene, bool erzwingen, bool veroeffentlichen)
    {
        var schritte = toene.Where(t => t.Schritt.Aktionen is not null).ToList();
        if (schritte.Count == 0) return [];
        if (veroeffentlichen || !File.Exists(App)) Veroeffentlichen();

        var schluessel = Schluessel(schritte);
        var sitzungDatei = Path.Combine(Ordner, "sitzung.json");
        if (!erzwingen && File.Exists(sitzungDatei)
            && JsonSerializer.Deserialize<AufnahmeSitzung>(File.ReadAllText(sitzungDatei)) is { } alt
            && alt.Schluessel == schluessel && alt.Stuecke.All(s => File.Exists(s.Datei)))
        {
            Console.WriteLine("Aufnahmen: alles aktuell.");
            return alt.Stuecke.ToDictionary(s => s.Id);
        }

        Directory.CreateDirectory(Ordner);
        foreach (var alteDatei in Directory.GetFiles(Ordner, "*.mkv")) File.Delete(alteDatei);
        var stuecke = Aufnehmen(schritte);
        File.WriteAllText(sitzungDatei, JsonSerializer.Serialize(new AufnahmeSitzung(schluessel, stuecke), new JsonSerializerOptions { WriteIndented = true }));
        return stuecke.ToDictionary(s => s.Id);
    }

    /// <summary>
    /// Alles, was die Aufnahme beeinflusst: Aktionen, App-Stand und Einstellungen – bewusst nicht die Tondauer: Eine
    /// Textänderung soll nicht alle Aufnahmen neu auslösen. Wird der Ton länger, hält der Schnitt das letzte Bild.
    /// </summary>
    string Schluessel(List<Vertonung> schritte)
    {
        var teile = new List<string> { File.GetLastWriteTimeUtc(App).Ticks.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(v) };
        foreach (var t in schritte)
            teile.Add(t.Schritt.Id + ":" + JsonSerializer.Serialize(t.Schritt.Aktionen));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", teile))))[..16];
    }

    double Mindestdauer(Vertonung t) => v.PauseVor + t.Dauer + (t.Schritt.PauseNach ?? v.PauseNach);

    void Veroeffentlichen()
    {
        Console.WriteLine("App veröffentlichen (artifacts/tutorial/app) …");
        Umgebung.Ausfuehren("dotnet", ["publish", Path.Combine(repo, "src", "Ferdinand.App"), "-c", "Release", "-r", "win-x64",
                                       "--self-contained", "-o", Path.GetDirectoryName(App)!, "-v", "q", "-nologo"]);
    }

    List<AufnahmeStueck> Aufnehmen(List<Vertonung> schritte)
    {
        if (Process.GetProcessesByName("Ferdinand").Length > 0)
            throw new TutorialException("FERDInAND läuft bereits – bitte vor der Aufnahme schließen.");
        var b = v.AufnahmeBereich;
        Win32.SystemParametersInfo(0x30, 0, out var arbeit, 0);   // SPI_GETWORKAREA
        if (b[0] < arbeit.Left || b[1] < arbeit.Top || b[0] + b[2] > arbeit.Right || b[1] + b[3] > arbeit.Bottom)
            throw new TutorialException($"Aufnahmebereich {string.Join(",", b)} liegt nicht im Arbeitsbereich des Bildschirms " +
                                        $"({arbeit.Left},{arbeit.Top} – {arbeit.Right}×{arbeit.Bottom}).");

        var temp = Path.Combine(ausgabe, "temp");
        Loeschen(temp);
        Directory.CreateDirectory(temp);
        var laufwerk = "TUVWXYZ".Select(c => $"{c}:").FirstOrDefault(l => !Directory.Exists(l + "\\"))
            ?? throw new TutorialException("Kein freier Laufwerksbuchstabe (T: bis Z:) für den Temp-Ordner der Aufnahme.");
        Umgebung.Ausfuehren("subst", [laufwerk, temp]);
        Process? app = null;
        try
        {
            Console.WriteLine($"Aufnahme: {schritte.Count} Schritte. Bitte Maus und Tastatur nicht benutzen, bis „Aufnahme beendet“ erscheint.");
            for (var i = 5; i > 0; i--) { Console.Write($"\r  Start in {i} s …"); Thread.Sleep(1000); }
            Console.WriteLine();

            var info = new ProcessStartInfo(App, "--demo") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(App)! };
            info.Environment["TMP"] = laufwerk + "\\";
            info.Environment["TEMP"] = laufwerk + "\\";
            app = Process.Start(info) ?? throw new TutorialException("FERDInAND ließ sich nicht starten.");
            var bediener = new Bediener(app.Id, v);
            bediener.Ausfuehren(new Aktion { Bestaetigen = "FERDInAND (Demo)" });   // Starthinweis des Demo-Modus
            bediener.FensterLegen(bediener.FensterSuchen(@"^FERDInAND \d", regulaer: true));
            Bediener.Bewegen(b[0] + b[2] / 2.0, b[1] + b[3] / 2.0);
            Thread.Sleep(800);

            var stuecke = new List<AufnahmeStueck>();
            foreach (var t in schritte)
            {
                var datei = Path.Combine(Ordner, t.Schritt.Id + ".mkv");
                Console.WriteLine($"  {t.Schritt.Id}");
                using var rekorder = new Rekorder(v, datei);
                var uhr = Stopwatch.StartNew();
                foreach (var aktion in t.Schritt.Aktionen!)
                {
                    try { bediener.Ausfuehren(aktion); }
                    catch (Exception ex) when (ex is TutorialException or InvalidOperationException or ElementNotAvailableException)
                    {
                        throw new TutorialException($"Schritt „{t.Schritt.Id}“, {aktion}: {ex.Message}");
                    }
                }
                var dauer = Math.Max(Mindestdauer(t), uhr.Elapsed.TotalSeconds + 0.6);
                var rest = dauer - uhr.Elapsed.TotalSeconds;
                if (rest > 0) Thread.Sleep(TimeSpan.FromSeconds(rest + 0.3));
                var vorlauf = rekorder.Beenden();
                stuecke.Add(new AufnahmeStueck(t.Schritt.Id, datei, dauer, vorlauf));
            }
            Console.WriteLine("Aufnahme beendet.");
            return stuecke;
        }
        finally
        {
            if (app is { HasExited: false }) { app.Kill(); app.WaitForExit(5000); }
            try { Umgebung.Ausfuehren("subst", [laufwerk, "/D"]); } catch (TutorialException) { }
            Loeschen(temp);
        }
    }

    /// <summary>Löscht einen Ordner samt schreibgeschützter Dateien (Ablage des Demo-Modus).</summary>
    static void Loeschen(string ordner)
    {
        if (!Directory.Exists(ordner)) return;
        foreach (var f in Directory.GetFiles(ordner, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(ordner, true); }
        catch (IOException) { Console.WriteLine($"  Hinweis: {ordner} ließ sich nicht ganz löschen."); }
    }
}

/// <summary>ffmpeg-Bildschirmaufnahme (gdigrab) des Aufnahmebereichs; Start erst bestätigt, wenn Bilder ankommen.</summary>
sealed class Rekorder : IDisposable
{
    readonly Process ffmpeg;
    readonly int fps;
    long bilderBeimStart;
    readonly ManualResetEventSlim gestartet = new();

    public Rekorder(VideoEinstellung v, string datei)
    {
        fps = v.BilderProSekunde;
        var b = v.AufnahmeBereich;
        var info = new ProcessStartInfo(Umgebung.Ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[]
        {
            "-y", "-hide_banner", "-loglevel", "error", "-f", "gdigrab", "-framerate", fps.ToString(CultureInfo.InvariantCulture),
            "-offset_x", b[0].ToString(CultureInfo.InvariantCulture), "-offset_y", b[1].ToString(CultureInfo.InvariantCulture),
            "-video_size", $"{b[2]}x{b[3]}", "-draw_mouse", "1", "-i", "desktop",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p",
            "-progress", "pipe:1", "-stats_period", "0.05", datei,
        }) info.ArgumentList.Add(a);
        ffmpeg = Process.Start(info) ?? throw new TutorialException("ffmpeg ließ sich nicht starten.");
        ffmpeg.ErrorDataReceived += (_, _) => { };
        ffmpeg.BeginErrorReadLine();
        _ = Task.Run(() =>
        {
            string? zeile;
            while ((zeile = ffmpeg.StandardOutput.ReadLine()) is not null)
                if (zeile.StartsWith("frame=", StringComparison.Ordinal) && long.TryParse(zeile[6..], out var n) && n > 0 && !gestartet.IsSet)
                {
                    bilderBeimStart = n;
                    gestartet.Set();
                }
        });
        if (!gestartet.Wait(TimeSpan.FromSeconds(15)))
        {
            Dispose();
            throw new TutorialException("ffmpeg nimmt nicht auf (keine Bilder nach 15 s).");
        }
    }

    /// <summary>Beendet die Aufnahme sauber; liefert den Vorlauf in Sekunden (Bilder vor dem Start der Aktionen).</summary>
    public double Beenden()
    {
        ffmpeg.StandardInput.Write('q');
        ffmpeg.StandardInput.Flush();
        if (!ffmpeg.WaitForExit(20000)) { ffmpeg.Kill(); throw new TutorialException("ffmpeg hat die Aufnahme nicht beendet."); }
        return bilderBeimStart / (double)fps;
    }

    public void Dispose()
    {
        if (!ffmpeg.HasExited) { try { ffmpeg.Kill(); } catch (InvalidOperationException) { } }
        ffmpeg.Dispose();
        gestartet.Dispose();
    }
}

static partial class Win32
{
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfo(uint aktion, uint parameter, out RECT wert, uint ini);
}
