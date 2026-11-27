// Drehbuch des Tutorial-Videos (docs/tutorial/drehbuch.yaml): Kopfdaten, Stimme, Aussprache, Videoformat und
// Kapitel mit Schritten. Ein Schritt ist ein Sprechtext mit dem, was währenddessen zu sehen ist (Bild oder
// Titelkarte; ab Phase V2 auch eine Aufnahme). Unbekannte Schlüssel sind ein Fehler, damit Tippfehler auffallen.
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace TutorialBuild;

sealed class Drehbuch
{
    public string Titel { get; set; } = "";
    /// <summary>Dateiname des Videos ohne Endung (unter artifacts/tutorial).</summary>
    public string Datei { get; set; } = "";
    public StimmeEinstellung Stimme { get; set; } = new();
    /// <summary>Ersetzungen nur für die Sprachausgabe (Untertitel behalten die Schreibweise), z. B. ZUGFeRD → Zugferd.</summary>
    public Dictionary<string, string> Aussprache { get; set; } = [];
    public VideoEinstellung Video { get; set; } = new();
    public List<Kapitel> Kapitel { get; set; } = [];

    /// <summary>Pfad des Drehbuchs; Bildpfade sind relativ zum Repository.</summary>
    [YamlIgnore] public string Pfad { get; set; } = "";

    public IEnumerable<(Kapitel Kapitel, Schritt Schritt)> Schritte() =>
        Kapitel.SelectMany(k => k.Schritte.Select(s => (k, s)));

    public static Drehbuch Laden(string pfad)
    {
        var deserializer = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build();
        Drehbuch buch;
        try
        {
            buch = deserializer.Deserialize<Drehbuch>(File.ReadAllText(pfad));
        }
        catch (YamlException ex)
        {
            var meldung = ex.InnerException?.Message ?? ex.Message;
            throw new TutorialException($"{Path.GetFileName(pfad)}, Zeile {ex.Start.Line}: {meldung}");
        }
        buch.Pfad = Path.GetFullPath(pfad);
        return buch;
    }

    /// <summary>Text für die Sprachausgabe: Aussprache-Ersetzungen als ganze Wörter, längste zuerst.</summary>
    public string Sprechtext(string text)
    {
        var ergebnis = Regex.Replace(text.Trim(), @"\s+", " ");
        foreach (var (wort, ersatz) in Aussprache.OrderByDescending(p => p.Key.Length))
            ergebnis = Regex.Replace(ergebnis, @"(?<![\p{L}\p{N}])" + Regex.Escape(wort) + @"(?![\p{L}\p{N}])", ersatz);
        return ergebnis;
    }

    /// <summary>Prüft das Drehbuch ohne Netzwerk; liefert alle Fehler auf einmal.</summary>
    public List<string> Pruefen(string repo, string? anbieterErsatz = null)
    {
        var fehler = new List<string>();
        var anbieter = anbieterErsatz ?? Stimme.Anbieter;
        if (string.IsNullOrWhiteSpace(Titel)) fehler.Add("titel fehlt.");
        if (string.IsNullOrWhiteSpace(Datei) || Datei.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            fehler.Add("datei fehlt oder enthält ungültige Zeichen.");
        if (Stimme.Anbieter is not ("elevenlabs" or "openai" or "windows"))
            fehler.Add($"stimme.anbieter „{Stimme.Anbieter}“: erlaubt sind elevenlabs, openai und windows.");
        if (anbieter is "elevenlabs" or "openai" && (string.IsNullOrWhiteSpace(Stimme.Modell) || string.IsNullOrWhiteSpace(Stimme.Stimme)))
            fehler.Add($"stimme.modell und stimme.stimme sind bei {anbieter} Pflicht (Stimmen von ElevenLabs: Befehl „stimmen“).");
        if (Stimme.Tempo is < 0.25 or > 4.0) fehler.Add("stimme.tempo muss zwischen 0,25 und 4 liegen.");
        if (anbieter == "elevenlabs" && Stimme.Tempo is < 0.7 or > 1.2) fehler.Add("stimme.tempo bei ElevenLabs zwischen 0,7 und 1,2.");
        foreach (var (name, wert) in new[] { ("stabilitaet", Stimme.Stabilitaet), ("aehnlichkeit", Stimme.Aehnlichkeit), ("stil", Stimme.Stil) })
            if (wert is < 0 or > 1) fehler.Add($"stimme.{name} muss zwischen 0 und 1 liegen.");
        if (Video.Breite % 2 != 0 || Video.Hoehe % 2 != 0 || Video.Breite < 320 || Video.Hoehe < 240)
            fehler.Add("video.breite und video.hoehe müssen gerade sein (mindestens 320 × 240).");
        if (Video.BilderProSekunde <= 0 || Ton.Abtastrate % Video.BilderProSekunde != 0)
            fehler.Add($"video.bilder_pro_sekunde muss {Ton.Abtastrate} ohne Rest teilen (z. B. 25, 30 oder 60).");
        if (!Regex.IsMatch(Video.Hintergrund, "^#[0-9A-Fa-f]{6}$")) fehler.Add("video.hintergrund im Format #RRGGBB angeben.");
        if (Kapitel.Count == 0) fehler.Add("Keine Kapitel.");

        var ids = new HashSet<string>();
        foreach (var kapitel in Kapitel)
        {
            if (string.IsNullOrWhiteSpace(kapitel.Titel)) fehler.Add("Kapitel ohne titel.");
            if (kapitel.Schritte.Count == 0) fehler.Add($"Kapitel „{kapitel.Titel}“ hat keine Schritte.");
            foreach (var schritt in kapitel.Schritte)
            {
                var name = $"Schritt „{schritt.Id}“";
                if (schritt.Id is null || !Regex.IsMatch(schritt.Id, "^[a-z0-9-]+$")) fehler.Add($"{name}: id nur aus a–z, 0–9 und - bilden.");
                else if (!ids.Add(schritt.Id)) fehler.Add($"{name}: id kommt doppelt vor.");
                if (string.IsNullOrWhiteSpace(schritt.Text)) fehler.Add($"{name}: text fehlt.");
                else if (Sprechtext(schritt.Text).Length > 4000) fehler.Add($"{name}: text zu lang (höchstens 4000 Zeichen).");
                var bilder = (schritt.Bild is null ? 0 : 1) + (schritt.Titelkarte is null ? 0 : 1);
                if (bilder != 1) fehler.Add($"{name}: genau eins von bild und titelkarte angeben.");
                if (schritt.Bild is not null)
                {
                    var datei = Path.Combine(repo, schritt.Bild);
                    if (!File.Exists(datei)) fehler.Add($"{name}: Bild {schritt.Bild} nicht gefunden.");
                    else if (schritt.Ausschnitt is { } a)
                    {
                        var (w, h) = Bilder.Groesse(datei);
                        if (a.Count != 4 || a[2] <= 0 || a[3] <= 0 || a[0] < 0 || a[1] < 0 || a[0] + a[2] > w || a[1] + a[3] > h)
                            fehler.Add($"{name}: ausschnitt [x, y, breite, höhe] muss im Bild liegen ({w} × {h}).");
                    }
                }
                else if (schritt.Ausschnitt is not null) fehler.Add($"{name}: ausschnitt nur zusammen mit bild.");
                if (schritt.PauseNach is < 0 or > 10) fehler.Add($"{name}: pause_nach zwischen 0 und 10 Sekunden.");
            }
        }
        return fehler;
    }
}

sealed class StimmeEinstellung
{
    /// <summary>elevenlabs, openai oder windows (Windows-Stimme, offline und kostenlos – für Probeläufe).</summary>
    public string Anbieter { get; set; } = "elevenlabs";
    /// <summary>Modell, z. B. eleven_multilingual_v2 (ElevenLabs) oder gpt-4o-mini-tts (OpenAI).</summary>
    public string Modell { get; set; } = "";
    /// <summary>Stimme: voice_id bei ElevenLabs, Name bei OpenAI (z. B. marin).</summary>
    public string Stimme { get; set; } = "";
    /// <summary>Sprechanweisung (nur OpenAI gpt-4o-mini-tts), z. B. Tonfall und Tempo.</summary>
    public string Anweisung { get; set; } = "";
    public double Tempo { get; set; } = 1.0;
    // Nur ElevenLabs (voice_settings): niedrige Stabilität = lebendiger, hohe = gleichmäßiger
    public double Stabilitaet { get; set; } = 0.5;
    public double Aehnlichkeit { get; set; } = 0.75;
    public double Stil { get; set; }
    /// <summary>Fester Startwert für möglichst gleiche Ergebnisse bei erneuter Vertonung (nicht garantiert).</summary>
    public uint Seed { get; set; } = 4711;
    /// <summary>Sprache (ISO 639-1) für Modelle, die language_code verstehen (nicht multilingual_v2).</summary>
    public string Sprache { get; set; } = "de";
}

sealed class VideoEinstellung
{
    public int Breite { get; set; } = 1920;
    public int Hoehe { get; set; } = 1080;
    public int BilderProSekunde { get; set; } = 30;
    public string Hintergrund { get; set; } = "#EEF1F5";
    /// <summary>Freier Rand um Bilder in Pixeln.</summary>
    public int Rand { get; set; } = 40;
    /// <summary>Kleine Bilder (Dialoge) höchstens so stark vergrößern.</summary>
    public double MaxVergroesserung { get; set; } = 1.25;
    /// <summary>Stille vor jedem Sprechtext und Vorgabe danach (Sekunden).</summary>
    public double PauseVor { get; set; } = 0.3;
    public double PauseNach { get; set; } = 0.7;
    /// <summary>Überblendung beim Bildwechsel (Sekunden, 0 = harter Schnitt).</summary>
    public double Blende { get; set; } = 0.25;
}

sealed class Kapitel
{
    public string Titel { get; set; } = "";
    public List<Schritt> Schritte { get; set; } = [];
}

sealed class Schritt
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Bild relativ zum Repository (z. B. docs/anleitung/bilder/b01-rechnungsliste.png).</summary>
    public string? Bild { get; set; }
    /// <summary>Ausschnitt des Bildes [x, y, breite, höhe] in Bildpixeln – zum Heranzoomen.</summary>
    public List<int>? Ausschnitt { get; set; }
    /// <summary>Statt eines Bildes eine Titelkarte; Zeilen mit „|“ trennen (erste Zeile groß).</summary>
    public string? Titelkarte { get; set; }
    public double? PauseNach { get; set; }
}

/// <summary>Erwarteter Fehler mit verständlicher Meldung (ohne Stacktrace).</summary>
sealed class TutorialException(string message) : Exception(message);
