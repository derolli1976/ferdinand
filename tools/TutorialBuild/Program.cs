// Tutorial-Video aus dem Drehbuch bauen (siehe docs/tutorial/README.md).
//   pruefen            Drehbuch prüfen (ohne Netzwerk, ohne Kosten)
//   vertonen           nur die Sprechtexte vertonen (Zwischenspeicher unter artifacts/tutorial/ton)
//   bauen              vertonen, schneiden, kontrollieren → artifacts/tutorial/<datei>.mp4 (Vorgabe)
//   probe              einen Text mit mehreren Stimmen/Modellen vertonen → artifacts/tutorial/proben
//   aufnehmen          Schritte mit „aktionen“ neu aufnehmen (App im Demo-Modus; sonst nur, wenn sich etwas geändert hat)
//   stimmen            Stimmen des ElevenLabs-Kontos auflisten (voice_id für das Drehbuch), optional --suche <text>
// Optionen: --publish (App für die Aufnahme neu veröffentlichen), --drehbuch <pfad>, --anbieter elevenlabs|openai|windows (überschreibt das Drehbuch),
//           probe: --stimmen a,b  --modelle m1,m2  --text "…"
using System.Net.Http;
using System.Text;
using TutorialBuild;

Console.OutputEncoding = Encoding.UTF8;
Win32.SetProcessDpiAwarenessContext(new IntPtr(-4));   // Per-Monitor-V2: UIA- und Mauskoordinaten in echten Pixeln
var repo = RepoSuchen();
var optionen = Optionen(args.Skip(1).ToArray());
var befehl = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "bauen";
if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal)) optionen = Optionen(args);
var ausgabe = Path.Combine(repo, "artifacts", "tutorial");

try
{
    if (befehl == "stimmen")
    {
        using var eleven = new ElevenLabsStimme(new StimmeEinstellung());
        foreach (var zeile in await eleven.StimmenAsync(optionen.GetValueOrDefault("suche"))) Console.WriteLine(zeile);
        return 0;
    }
    var buch = Drehbuch.Laden(optionen.GetValueOrDefault("drehbuch") ?? Path.Combine(repo, "docs", "tutorial", "drehbuch.yaml"));
    var anbieter = optionen.GetValueOrDefault("anbieter");
    if (anbieter is not (null or "elevenlabs" or "openai" or "windows")) throw new TutorialException("--anbieter: elevenlabs, openai oder windows.");
    // Bei probe kommen Stimme/Modell ggf. aus --stimmen/--modelle – dann dürfen sie im Drehbuch noch fehlen
    var fehler = buch.Pruefen(repo, anbieter)
        .Where(f => befehl != "probe" || !f.StartsWith("stimme.modell und stimme.stimme", StringComparison.Ordinal)).ToList();
    if (fehler.Count > 0) throw new TutorialException("Drehbuch fehlerhaft:\n  " + string.Join("\n  ", fehler));

    switch (befehl)
    {
        case "pruefen":
            var schritte = buch.Schritte().ToList();
            var zeichen = schritte.Sum(p => buch.Sprechtext(p.Schritt.Text).Length);
            Console.WriteLine($"Drehbuch in Ordnung: {buch.Kapitel.Count} Kapitel, {schritte.Count} Schritte, {zeichen} Zeichen " +
                              $"(ca. {zeichen / 14.0 / 60:0.0} min Sprache).");
            return 0;
        case "vertonen":
            await new Vertoner(buch, Path.Combine(ausgabe, "ton"), anbieter).AlleAsync();
            return 0;
        case "bauen":
            var toene = await new Vertoner(buch, Path.Combine(ausgabe, "ton"), anbieter).AlleAsync();
            var name = buch.Datei + (anbieter is not null && anbieter != buch.Stimme.Anbieter ? "-" + anbieter : "");
            var aufnahmen = new Aufnahme(buch, repo, ausgabe).Holen(toene, erzwingen: false, optionen.ContainsKey("publish"));
            var mp4 = new Schnitt(buch, repo, ausgabe).Bauen(toene, name, aufnahmen);
            Console.WriteLine($"Fertig: {mp4}");
            return 0;
        case "aufnehmen":
            var vertont = await new Vertoner(buch, Path.Combine(ausgabe, "ton"), anbieter).AlleAsync();
            new Aufnahme(buch, repo, ausgabe).Holen(vertont, erzwingen: true, optionen.ContainsKey("publish"));
            return 0;
        case "probe":
            await Probe(buch, anbieter ?? buch.Stimme.Anbieter, optionen, Path.Combine(ausgabe, "proben"));
            return 0;
        default:
            Console.Error.WriteLine("Aufruf: TutorialBuild [pruefen | vertonen | aufnehmen | bauen | probe | stimmen] [--publish] [--drehbuch <pfad>] [--anbieter elevenlabs|openai|windows]");
            return 1;
    }
}
catch (TutorialException ex)
{
    Console.Error.WriteLine($"Fehler: {ex.Message}");
    return 2;
}
catch (HttpRequestException ex)
{
    Console.Error.WriteLine($"Fehler: Sprachdienst nicht erreichbar – {ex.Message}");
    return 2;
}

static async Task Probe(Drehbuch buch, string anbieter, Dictionary<string, string> optionen, string ordner)
{
    Directory.CreateDirectory(ordner);
    var text = buch.Sprechtext(optionen.GetValueOrDefault("text") ?? buch.Schritte().Skip(1).First().Schritt.Text);
    var stimmen = (optionen.GetValueOrDefault("stimmen") ?? buch.Stimme.Stimme).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    var modelle = (optionen.GetValueOrDefault("modelle") ?? buch.Stimme.Modell).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    Console.WriteLine($"Probe: {stimmen.Length * modelle.Length} Dateien zu je {text.Length} Zeichen.");
    using var sprecher = Sprecher.Erzeugen(anbieter, buch.Stimme);
    var fehler = 0;
    foreach (var modell in modelle)
        foreach (var stimme in stimmen)
        {
            var datei = Path.Combine(ordner, $"{anbieter}-{modell}-{stimme}.wav");
            try
            {
                Ton.WavSchreiben(datei, await sprecher.SprechenAsync(new Sprechauftrag(text, Stimme: stimme, Modell: modell)));
                Console.WriteLine($"  {datei}");
            }
            catch (TutorialException ex)   // z. B. Stimme, die das Modell nicht kennt – die übrigen Proben trotzdem erzeugen
            {
                Console.WriteLine($"  {modell}/{stimme}: {ex.Message}");
                fehler++;
            }
        }
    if (fehler > 0) throw new TutorialException($"{fehler} Probe(n) nicht erzeugt.");
}

static Dictionary<string, string> Optionen(string[] a)
{
    var d = new Dictionary<string, string>();
    for (var i = 0; i < a.Length; i++)
    {
        if (!a[i].StartsWith("--", StringComparison.Ordinal)) continue;
        d[a[i][2..]] = i + 1 < a.Length && !a[i + 1].StartsWith("--", StringComparison.Ordinal) ? a[++i] : "";
    }
    return d;
}

static string RepoSuchen()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Repository nicht gefunden.");
}
