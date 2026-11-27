// Zusammenschnitt: je Schritt ein stummes Videostück mit ganzzahliger Bildanzahl, dazu EINE Tonspur für den ganzen
// Film (in C# aus den PCM-Daten und Stille zusammengesetzt – so gibt es keine Lücken oder Verschiebung zwischen den
// Stücken), Untertitel (SRT, Originalschreibweise) und Kapitelmarken. ffmpeg fügt alles zu einer MP4 zusammen.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TutorialBuild;

sealed class Schnitt(Drehbuch buch, string repo, string ausgabe)
{
    readonly VideoEinstellung v = buch.Video;
    readonly string arbeit = Path.Combine(ausgabe, "arbeit");

    sealed record Stueck(Kapitel Kapitel, Vertonung Ton, int Bilder, double Start, double PauseVor);

    static string Hash(params string[] teile) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", teile))))[..16];

    static string F(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    public string Bauen(List<Vertonung> toene, string name, Dictionary<string, AufnahmeStueck> aufnahmen)
    {
        Directory.CreateDirectory(Path.Combine(arbeit, "bilder"));
        Directory.CreateDirectory(Path.Combine(arbeit, "stuecke"));
        var paare = buch.Schritte().ToList();
        var fps = v.BilderProSekunde;

        // Zeitplan: Pause vor dem Text + Text + Pause danach, aufgerundet auf ganze Bilder
        var stuecke = new List<Stueck>();
        var zeit = 0.0;
        for (var i = 0; i < paare.Count; i++)
        {
            var (kapitel, schritt) = paare[i];
            var dauer = v.PauseVor + toene[i].Dauer + (schritt.PauseNach ?? v.PauseNach);
            if (schritt.Aktionen is not null)
                dauer = Math.Max(dauer, aufnahmen.TryGetValue(schritt.Id, out var a) ? a.Dauer
                    : throw new TutorialException($"Aufnahme für Schritt „{schritt.Id}“ fehlt."));
            var bilder = (int)Math.Ceiling(dauer * fps - 1e-9);
            stuecke.Add(new Stueck(kapitel, toene[i], bilder, zeit, v.PauseVor));
            zeit += bilder / (double)fps;
        }

        Console.WriteLine($"Schnitt: {stuecke.Count} Stücke, {TimeSpan.FromSeconds(zeit):m\\:ss} min");
        var liste = new StringBuilder();
        for (var i = 0; i < stuecke.Count; i++)
        {
            var schritt = stuecke[i].Ton.Schritt;
            var vorher = i > 0 ? Sichtschluessel(stuecke[i - 1].Ton.Schritt) : null;
            var nachher = i + 1 < stuecke.Count ? Sichtschluessel(stuecke[i + 1].Ton.Schritt) : null;
            var eigen = Sichtschluessel(stuecke[i].Ton.Schritt);
            var datei = schritt.Aktionen is not null
                ? Aufnahmestueck(aufnahmen[schritt.Id], schritt.Ausschnitt, stuecke[i].Bilder, einblenden: vorher != eigen, ausblenden: nachher != eigen)
                : Videostueck(Sichtbild(schritt), stuecke[i].Bilder, einblenden: vorher != eigen, ausblenden: nachher != eigen);
            liste.Append("file '").Append(datei.Replace('\\', '/').Replace("'", "'\\''")).Append("'\n");
        }
        var listeDatei = Path.Combine(arbeit, "stuecke.txt");
        File.WriteAllText(listeDatei, liste.ToString());

        var tonDatei = Path.Combine(arbeit, "ton.wav");
        Tonspur(stuecke, tonDatei);
        var srt = Path.Combine(ausgabe, name + ".srt");
        File.WriteAllText(srt, Untertitel(stuecke), new UTF8Encoding(false));
        var kapitelDatei = Path.Combine(arbeit, "kapitel.txt");
        File.WriteAllText(kapitelDatei, Kapitelmarken(stuecke, zeit), new UTF8Encoding(false));

        var mp4 = Path.Combine(ausgabe, name + ".mp4");
        Umgebung.Ausfuehren(Umgebung.Ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "concat", "-safe", "0", "-i", listeDatei,
            "-i", tonDatei, "-i", srt, "-i", kapitelDatei,
            "-map", "0:v", "-map", "1:a", "-map", "2:s", "-map_metadata", "3", "-map_chapters", "3",
            // Lautheit auf den üblichen Wert für Online-Videos (−16 LUFS) angleichen; die Länge ändert sich dadurch nicht
            "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-ar", "48000",
            "-c:v", "copy", "-c:a", "aac", "-b:a", "160k", "-c:s", "mov_text",
            "-metadata:s:a:0", "language=deu", "-metadata:s:s:0", "language=deu", "-metadata:s:s:0", "title=Deutsch",
            "-movflags", "+faststart", mp4,
        ]);
        Kontrolle(mp4, zeit, buch.Kapitel.Count);
        return mp4;
    }

    /// <summary>Gleicher Schlüssel = gleiches Bild bzw. durchgehende Aufnahme: dazwischen keine Blende.</summary>
    static string? Sichtschluessel(Schritt s) =>
        s.Titelkarte is { } t ? "titel:" + t
        : (s.Aktionen is not null ? "aufnahme:" : "bild:" + s.Bild + ":") + string.Join(",", s.Ausschnitt ?? []);

    /// <summary>Fertiges Bild im Videoformat (zwischengespeichert nach Inhalt und Einstellungen).</summary>
    string Sichtbild(Schritt s)
    {
        var einstellungen = JsonSerializer.Serialize(v);
        if (s.Titelkarte is { } text)
        {
            var ziel = Path.Combine(arbeit, "bilder", "titel-" + Hash(text, einstellungen) + ".png");
            if (!File.Exists(ziel)) Bilder.Titelkarte(text, v, ziel);
            return ziel;
        }
        var quelle = Path.Combine(repo, s.Bild!);
        var inhalt = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(quelle)));
        var datei = Path.Combine(arbeit, "bilder", Path.GetFileNameWithoutExtension(quelle) + "-" +
                                  Hash(inhalt, string.Join(",", s.Ausschnitt ?? []), einstellungen) + ".png");
        if (!File.Exists(datei)) Bilder.Einpassen(quelle, s.Ausschnitt, v, datei);
        return datei;
    }

    /// <summary>Stummes Stück aus einem Standbild mit genau <paramref name="bilder"/> Bildern, ggf. mit Blende.</summary>
    string Videostueck(string bild, int bilder, bool einblenden, bool ausblenden)
    {
        var fps = v.BilderProSekunde;
        var blende = Math.Min((int)Math.Round(v.Blende * fps), bilder / 3);
        var filter = new List<string>();
        var farbe = "0x" + v.Hintergrund[1..];
        if (einblenden && blende > 0) filter.Add($"fade=t=in:s=0:n={blende}:color={farbe}");
        if (ausblenden && blende > 0) filter.Add($"fade=t=out:s={bilder - blende}:n={blende}:color={farbe}");
        filter.Add("format=yuv420p");
        var vf = string.Join(",", filter);
        var ziel = Path.Combine(arbeit, "stuecke", Path.GetFileNameWithoutExtension(bild) + "-" + Hash(vf, bilder.ToString(CultureInfo.InvariantCulture), fps.ToString(CultureInfo.InvariantCulture)) + ".mp4");
        if (File.Exists(ziel)) return ziel;
        Umgebung.Ausfuehren(Umgebung.Ffmpeg,
        [
            "-y", "-v", "error", "-loop", "1", "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-i", bild,
            "-frames:v", bilder.ToString(CultureInfo.InvariantCulture), "-vf", vf,
            "-c:v", "libx264", "-preset", "medium", "-crf", "18", "-tune", "stillimage", "-r", fps.ToString(CultureInfo.InvariantCulture),
            "-video_track_timescale", (fps * 1000).ToString(CultureInfo.InvariantCulture), ziel + ".tmp.mp4",
        ]);
        File.Move(ziel + ".tmp.mp4", ziel, overwrite: true);
        return ziel;
    }

    /// <summary>
    /// Stück aus einer Aufnahme: ab dem Vorlauf, ggf. Ausschnitt vergrößert, auf den Rahmen-Hintergrund gelegt; reicht
    /// die Aufnahme nicht ganz, wird das letzte Bild gehalten.
    /// </summary>
    string Aufnahmestueck(AufnahmeStueck a, List<int>? ausschnitt, int bilder, bool einblenden, bool ausblenden)
    {
        var fps = v.BilderProSekunde;
        var ziel = Bilder.AufnahmeZiel(v, ausschnitt);
        var rahmen = Path.Combine(arbeit, "bilder", "rahmen-" + Hash(JsonSerializer.Serialize(v), ziel.ToString()) + ".png");
        if (!File.Exists(rahmen)) Bilder.Rahmen(v, ziel, rahmen);

        var b = v.AufnahmeBereich;
        var zuschnitt = ausschnitt is { Count: 4 } s ? $"crop={s[2]}:{s[3]}:{s[0]}:{s[1]}," : "";
        var skalieren = ausschnitt is not null || ziel.Width != b[2] ? $"scale={ziel.Width}:{ziel.Height}:flags=lanczos," : "";
        var blende = Math.Min((int)Math.Round(v.Blende * fps), bilder / 3);
        var farbe = "0x" + v.Hintergrund[1..];
        var blenden = (einblenden && blende > 0 ? $"fade=t=in:s=0:n={blende}:color={farbe}," : "")
                    + (ausblenden && blende > 0 ? $"fade=t=out:s={bilder - blende}:n={blende}:color={farbe}," : "");
        var filter = $"[1:v]setpts=PTS-STARTPTS,fps={fps},{zuschnitt}{skalieren}tpad=stop_mode=clone:stop_duration={F(bilder / (double)fps + 1)}[c];" +
                     $"[0:v][c]overlay={ziel.X}:{ziel.Y}:eof_action=repeat,{blenden}format=yuv420p[v]";
        var info = new FileInfo(a.Datei);
        var datei = Path.Combine(arbeit, "stuecke", a.Id + "-" + Hash(filter, bilder.ToString(CultureInfo.InvariantCulture), F(a.Vorlauf),
                                 info.Length.ToString(CultureInfo.InvariantCulture), info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)) + ".mp4");
        if (File.Exists(datei)) return datei;
        Umgebung.Ausfuehren(Umgebung.Ffmpeg,
        [
            "-y", "-v", "error", "-loop", "1", "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-i", rahmen,
            "-ss", F(a.Vorlauf), "-i", a.Datei,
            "-filter_complex", filter, "-map", "[v]", "-frames:v", bilder.ToString(CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "medium", "-crf", "18", "-r", fps.ToString(CultureInfo.InvariantCulture),
            "-video_track_timescale", (fps * 1000).ToString(CultureInfo.InvariantCulture), datei + ".tmp.mp4",
        ]);
        File.Move(datei + ".tmp.mp4", datei, overwrite: true);
        return datei;
    }

    void Tonspur(List<Stueck> stuecke, string ziel)
    {
        var bytesProBild = Ton.Abtastrate / v.BilderProSekunde * Ton.BytesProSample;
        using var pcm = new MemoryStream();
        foreach (var s in stuecke)
        {
            var laenge = (long)s.Bilder * bytesProBild;
            var vor = (long)Math.Round(s.PauseVor * Ton.Abtastrate) * Ton.BytesProSample;
            var sprache = Ton.WavLesen(s.Ton.Datei);
            var anfang = pcm.Position;
            pcm.Write(new byte[vor]);
            pcm.Write(sprache);
            var rest = laenge - (pcm.Position - anfang);
            if (rest < 0) throw new InvalidOperationException($"Ton von {s.Ton.Schritt.Id} länger als sein Stück.");
            pcm.Write(new byte[rest]);
        }
        Ton.WavSchreiben(ziel, pcm.ToArray());
    }

    // ---------------------------------------------------------------- Untertitel

    static readonly string[] Abkuerzungen = ["z. B.", "d. h.", "u. a.", "i. V. m.", "z. Hd.", "ggf.", "bzw.", "inkl.", "zzgl.", "Nr.", "Tsd.", "Stk.", "ca.", "usw.", "evtl.", "Abb.", "Pos."];

    /// <summary>Teilt einen Text in Sätze (Satzende vor Leerzeichen, nicht nach einer Abkürzung).</summary>
    public static List<string> Saetze(string text)
    {
        text = System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ");
        var saetze = new List<string>();
        var anfang = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] is not ('.' or '!' or '?' or '…' or ':') || text[i + 1] != ' ') continue;
            var bisher = text[anfang..(i + 1)];
            if (text[i] == '.' && Abkuerzungen.Any(a => bisher.EndsWith(" " + a, StringComparison.Ordinal) || bisher == a)) continue;
            if (text[i] == ':' && bisher.Length < 60) continue;   // kurze Einleitung mit Doppelpunkt bleibt beim Satz
            saetze.Add(bisher.Trim());
            anfang = i + 2;
        }
        if (anfang < text.Length) saetze.Add(text[anfang..].Trim());
        return saetze;
    }

    /// <summary>Sätze in Untertitel von höchstens zwei Zeilen à ca. 42 Zeichen.</summary>
    public static List<string> Tafeln(string text, int zeile = 42)
    {
        var tafeln = new List<string>();
        foreach (var satz in Saetze(text))
        {
            // Zu lange Sätze in gleich lange Teile, bevorzugt nach Komma, Doppelpunkt oder Gedankenstrich
            var rest = satz;
            for (var teile = (int)Math.Ceiling(rest.Length / (2.0 * zeile - 4)); teile > 1; teile--)
            {
                var schnitt = Trennstelle(rest, rest.Length / teile, zeile);
                tafeln.Add(rest[..schnitt].Trim());
                rest = rest[schnitt..].Trim();
            }
            tafeln.Add(rest);
        }
        return tafeln.Select(t => Umbrechen(t, zeile)).ToList();
    }

    /// <summary>Stelle nach einem Leerzeichen nahe <paramref name="ziel"/>; Satzzeichen davor zählen wie 15 Zeichen Nähe.</summary>
    static int Trennstelle(string t, int ziel, int zeile)
    {
        var best = -1;
        var bestWert = double.MaxValue;
        for (var i = 1; i < t.Length - 1; i++)
        {
            if (t[i] != ' ' || i > 2 * zeile) continue;
            var wert = Math.Abs(i - ziel) - (t[i - 1] is ',' or ':' or ';' or '–' ? 15 : 0);
            if (wert < bestWert) { bestWert = wert; best = i; }
        }
        return best < 0 ? Math.Min(t.Length, 2 * zeile) : best;
    }

    static string Umbrechen(string t, int zeile)
    {
        if (t.Length <= zeile) return t;
        var mitte = t.Length / 2;
        var best = -1;
        for (var i = 0; i < t.Length; i++)
            if (t[i] == ' ' && (best < 0 || Math.Abs(i - mitte) < Math.Abs(best - mitte))) best = i;
        return best < 0 ? t : t[..best] + "\n" + t[(best + 1)..];
    }

    static string Zeit(double s)
    {
        var t = TimeSpan.FromMilliseconds(Math.Round(s * 1000));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";
    }

    static string Untertitel(List<Stueck> stuecke)
    {
        var sb = new StringBuilder();
        var nr = 1;
        foreach (var s in stuecke)
        {
            var tafeln = Tafeln(s.Ton.Schritt.Text);
            var zeichen = tafeln.Sum(t => t.Length);
            var t0 = s.Start + s.PauseVor;
            foreach (var tafel in tafeln)
            {
                var dauer = s.Ton.Dauer * tafel.Length / zeichen;
                sb.Append(nr++).Append('\n').Append(Zeit(t0)).Append(" --> ").Append(Zeit(t0 + dauer - 0.05)).Append('\n')
                  .Append(tafel).Append("\n\n");
                t0 += dauer;
            }
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- Kapitel

    static string Meta(string s) => s.Replace("\\", "\\\\").Replace("=", "\\=").Replace(";", "\\;").Replace("#", "\\#").Replace("\n", "\\\n");

    string Kapitelmarken(List<Stueck> stuecke, double ende)
    {
        var sb = new StringBuilder(";FFMETADATA1\n");
        sb.Append("title=").Append(Meta(buch.Titel)).Append('\n');
        sb.Append("language=deu\n");
        var anfaenge = stuecke.GroupBy(s => s.Kapitel).Select(g => (g.Key.Titel, Start: g.First().Start)).ToList();
        for (var i = 0; i < anfaenge.Count; i++)
        {
            var bis = i + 1 < anfaenge.Count ? anfaenge[i + 1].Start : ende;
            sb.Append("\n[CHAPTER]\nTIMEBASE=1/1000\n")
              .Append("START=").Append((long)Math.Round(anfaenge[i].Start * 1000)).Append('\n')
              .Append("END=").Append((long)Math.Round(bis * 1000)).Append('\n')
              .Append("title=").Append(Meta(anfaenge[i].Titel)).Append('\n');
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- Kontrolle

    void Kontrolle(string mp4, double soll, int kapitel)
    {
        var json = Umgebung.Ausfuehren(Umgebung.Ffprobe, ["-v", "error", "-show_entries", "stream=codec_type,duration", "-show_chapters", "-of", "json", mp4]);
        using var doc = JsonDocument.Parse(json);
        var dauer = new Dictionary<string, double>();
        var spuren = new HashSet<string>();
        foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            var typ = s.GetProperty("codec_type").GetString()!;
            spuren.Add(typ);
            if (s.TryGetProperty("duration", out var d)) dauer[typ] = double.Parse(d.GetString()!, CultureInfo.InvariantCulture);
        }
        var marken = doc.RootElement.GetProperty("chapters").GetArrayLength();
        var bild = 1.0 / v.BilderProSekunde;
        var fehler = new List<string>();
        if (!dauer.TryGetValue("video", out var video) || Math.Abs(video - soll) > bild + 0.001) fehler.Add($"Videodauer {F(video)} s statt {F(soll)} s");
        // AAC hat Vorlauf-/Rahmenreste von einigen Millisekunden – bis zwei Bilder Abweichung gelten als gleich
        if (!dauer.TryGetValue("audio", out var audio) || Math.Abs(audio - video) > 2 * bild + 0.001) fehler.Add($"Tondauer {F(audio)} s ≠ Video {F(video)} s");
        if (!spuren.Contains("subtitle")) fehler.Add("keine Untertitelspur");
        if (marken != kapitel) fehler.Add($"{marken} Kapitelmarken statt {kapitel}");
        if (fehler.Count > 0) throw new TutorialException("Kontrolle des Videos: " + string.Join("; ", fehler));
        Console.WriteLine($"Kontrolle: Video {F(video)} s, Ton {F(audio)} s, Untertitel, {marken} Kapitel – in Ordnung.");
    }
}
