// Umgebungsvariablen, ffmpeg suchen und externe Programme starten.
using System.Diagnostics;

namespace TutorialBuild;

static class Umgebung
{
    /// <summary>
    /// Liest eine Umgebungsvariable aus dem Prozess, sonst aus den Benutzer- und Systemvariablen (Registry) – eine eben
    /// mit setx gesetzte Variable kennt eine schon laufende Shell bzw. VS Code noch nicht.
    /// </summary>
    public static string? Lesen(string name)
    {
        foreach (var ziel in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            var wert = Environment.GetEnvironmentVariable(name, ziel);
            if (!string.IsNullOrWhiteSpace(wert)) return wert.Trim();
        }
        return null;
    }

    static string? ffmpeg, ffprobe;
    public static string Ffmpeg => ffmpeg ??= Suchen("ffmpeg");
    public static string Ffprobe => ffprobe ??= Suchen("ffprobe");

    /// <summary>FFMPEG_PATH (Ordner oder ffmpeg.exe), dann PATH des Prozesses, des Benutzers und des Systems.</summary>
    static string Suchen(string programm)
    {
        var ordner = new List<string>();
        if (Lesen("FFMPEG_PATH") is { } vorgabe)
            ordner.Add(File.Exists(vorgabe) ? Path.GetDirectoryName(vorgabe)! : vorgabe);
        foreach (var ziel in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            ordner.AddRange((Environment.GetEnvironmentVariable("PATH", ziel) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        foreach (var o in ordner)
        {
            var datei = Path.Combine(Environment.ExpandEnvironmentVariables(o), programm + ".exe");
            if (File.Exists(datei)) return datei;
        }
        throw new TutorialException($"{programm} nicht gefunden – installieren mit „winget install Gyan.FFmpeg“ (oder FFMPEG_PATH setzen).");
    }

    /// <summary>Startet ein Programm, wartet und liefert die Standardausgabe; bei Fehler die letzten Zeilen der Fehlerausgabe.</summary>
    public static string Ausfuehren(string programm, IEnumerable<string> argumente)
    {
        var info = new ProcessStartInfo(programm)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in argumente) info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new TutorialException($"{programm} ließ sich nicht starten.");
        var fehler = p.StandardError.ReadToEndAsync();
        var ausgabe = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            var zeilen = fehler.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            throw new TutorialException($"{Path.GetFileName(programm)} beendet mit {p.ExitCode}:\n  " + string.Join("\n  ", zeilen.TakeLast(8)));
        }
        return ausgabe;
    }
}
