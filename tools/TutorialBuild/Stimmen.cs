// Vertonung: Sprechtext → PCM über ElevenLabs, OpenAI oder die Windows-Stimme.
// Jeder Schritt wird nur neu vertont, wenn sich etwas Hörbares geändert hat (Zwischenspeicher über einen Hash aus
// Anbieter, Modell, Stimme, Einstellungen und Sprechtext) – die Ausgabe der Dienste ist bei jedem Aufruf etwas anders
// und kostet. Die Nachbartexte gehen bei ElevenLabs als Kontext mit (gleichmäßige Betonung), zählen aber nicht zum
// Schlüssel: eine Textänderung vertont nur ihren eigenen Schritt neu.
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Text.Json;

namespace TutorialBuild;

/// <summary>Ein vertonter Schritt: WAV-Datei im Zwischenspeicher und ihre Dauer.</summary>
sealed record Vertonung(Schritt Schritt, string Datei, double Dauer);

/// <summary>Was ein Anbieter für einen Schritt braucht; Stimme und Modell lassen sich für Proben ersetzen.</summary>
sealed record Sprechauftrag(string Text, string? Vorher = null, string? Nachher = null, string? Stimme = null, string? Modell = null);

interface ISprecher : IDisposable
{
    /// <summary>Alles, was den Klang bestimmt (ohne Text) – Teil des Schlüssels im Zwischenspeicher.</summary>
    IEnumerable<string> Merkmale { get; }
    Task<byte[]> SprechenAsync(Sprechauftrag auftrag);
}

static class Sprecher
{
    public static ISprecher Erzeugen(string anbieter, StimmeEinstellung stimme) => anbieter switch
    {
        "elevenlabs" => new ElevenLabsStimme(stimme),
        "openai" => new OpenAiStimme(stimme),
        _ => new WindowsStimme(stimme),
    };

    /// <summary>Merkmale ohne Schlüsselprüfung (für den Zwischenspeicher, auch ohne API-Schlüssel).</summary>
    public static IEnumerable<string> Merkmale(string anbieter, StimmeEinstellung s) => anbieter switch
    {
        "elevenlabs" => ElevenLabsStimme.MerkmaleVon(s),
        "openai" => OpenAiStimme.MerkmaleVon(s),
        _ => WindowsStimme.MerkmaleVon(s),
    };

    internal static string Zahl(double d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>POST mit bis zu drei Wiederholungen bei 429/5xx; Fehlertext des Dienstes in der Meldung.</summary>
    internal static async Task<HttpResponseMessage> SendenAsync(HttpClient http, string dienst, string pfad, object anfrage)
    {
        for (var versuch = 1; ; versuch++)
        {
            var antwort = await http.PostAsJsonAsync(pfad, anfrage);
            if (antwort.IsSuccessStatusCode) return antwort;
            var inhalt = await antwort.Content.ReadAsStringAsync();
            var code = (int)antwort.StatusCode;
            antwort.Dispose();
            if ((code == 429 || code >= 500) && versuch < 4)
            {
                await Task.Delay(TimeSpan.FromSeconds(5 * versuch));
                continue;
            }
            throw new TutorialException($"{dienst} meldet {code}: {Fehlertext(inhalt)}");
        }
    }

    /// <summary>Fehlermeldung aus JSON wie {"error":{"message":…}} (OpenAI) oder {"detail":{"message":…}} (ElevenLabs).</summary>
    internal static string Fehlertext(string json)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            foreach (var feld in new[] { "error", "detail" })
                if (root.TryGetProperty(feld, out var e))
                    return e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) ? m.GetString() ?? json : e.ToString();
            return json;
        }
        catch (JsonException) { return json; }
    }

    internal static string Schluessel(string name, string anbieter) =>
        Umgebung.Lesen(name) ?? throw new TutorialException(
            $"{name} ist nicht gesetzt (Benutzer-Umgebungsvariable, siehe docs/tutorial/README.md) – nötig für {anbieter}. " +
            "Zum Ausprobieren ohne Schlüssel: --anbieter windows.");
}

sealed class Vertoner(Drehbuch buch, string ordner, string? anbieterErsatz)
{
    readonly StimmeEinstellung stimme = buch.Stimme;
    string Anbieter => anbieterErsatz ?? stimme.Anbieter;

    string Datei(Schritt s, string sprechtext)
    {
        var teile = Sprecher.Merkmale(Anbieter, stimme).Prepend(Anbieter).Append("pcm24k").Append(sprechtext);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", teile))))[..16];
        return Path.Combine(ordner, $"{s.Id}-{Anbieter}-{hash}.wav");
    }

    public async Task<List<Vertonung>> AlleAsync()
    {
        Directory.CreateDirectory(ordner);
        var schritte = buch.Schritte().Select(p => p.Schritt).ToList();
        var offen = schritte.Where(s => !File.Exists(Datei(s, buch.Sprechtext(s.Text)))).ToList();
        var zeichen = offen.Sum(s => buch.Sprechtext(s.Text).Length);
        Console.WriteLine(offen.Count == 0
            ? "Vertonung: alles im Zwischenspeicher."
            : $"Vertonung über {Anbieter}: {offen.Count} Schritte, {zeichen} Zeichen (ca. {zeichen / 14.0 / 60:0.0} min Sprache).");

        // Schlüssel nur verlangen, wenn wirklich etwas vertont werden muss – ein voller Zwischenspeicher reicht zum Schneiden
        if (offen.Count > 0)
        {
            using var sprecher = Sprecher.Erzeugen(Anbieter, stimme);
            foreach (var s in offen)
            {
                var i = schritte.IndexOf(s);
                var text = buch.Sprechtext(s.Text);
                var vorher = i > 0 ? buch.Sprechtext(schritte[i - 1].Text) : null;
                var nachher = i + 1 < schritte.Count ? buch.Sprechtext(schritte[i + 1].Text) : null;
                Console.WriteLine($"  {s.Id}");
                var pcm = await sprecher.SprechenAsync(new Sprechauftrag(text, vorher, nachher));
                var ziel = Datei(s, text);
                Ton.WavSchreiben(ziel + ".tmp", pcm);
                File.Move(ziel + ".tmp", ziel, overwrite: true);
            }
        }
        return schritte.Select(s =>
        {
            var datei = Datei(s, buch.Sprechtext(s.Text));
            return new Vertonung(s, datei, Ton.Sekunden(Ton.WavLesen(datei).Length));
        }).ToList();
    }
}

/// <summary>
/// ElevenLabs Text-to-Speech (POST /v1/text-to-speech/{voice_id}, Ausgabe wav_24000). Nachbartexte als
/// previous_text/next_text, fester seed für möglichst gleiche Ergebnisse (laut ElevenLabs nicht garantiert).
/// </summary>
sealed class ElevenLabsStimme : ISprecher
{
    readonly HttpClient http = new() { BaseAddress = new Uri("https://api.elevenlabs.io/"), Timeout = TimeSpan.FromMinutes(3) };
    readonly StimmeEinstellung stimme;

    public ElevenLabsStimme(StimmeEinstellung stimme)
    {
        this.stimme = stimme;
        http.DefaultRequestHeaders.Add("xi-api-key", Sprecher.Schluessel("ELEVENLABS_API_KEY", "ElevenLabs"));
    }

    public IEnumerable<string> Merkmale => MerkmaleVon(stimme);

    public static IEnumerable<string> MerkmaleVon(StimmeEinstellung s) =>
    [
        s.Modell, s.Stimme, Sprecher.Zahl(s.Tempo), Sprecher.Zahl(s.Stabilitaet), Sprecher.Zahl(s.Aehnlichkeit),
        Sprecher.Zahl(s.Stil), s.Seed.ToString(CultureInfo.InvariantCulture), s.Sprache,
    ];

    public async Task<byte[]> SprechenAsync(Sprechauftrag a)
    {
        var modell = a.Modell ?? stimme.Modell;
        var anfrage = new Dictionary<string, object>
        {
            ["text"] = a.Text,
            ["model_id"] = modell,
            ["seed"] = stimme.Seed,
            ["voice_settings"] = new Dictionary<string, object>
            {
                ["stability"] = stimme.Stabilitaet,
                ["similarity_boost"] = stimme.Aehnlichkeit,
                ["style"] = stimme.Stil,
                ["use_speaker_boost"] = true,
                ["speed"] = stimme.Tempo,
            },
        };
        if (a.Vorher is not null) anfrage["previous_text"] = a.Vorher;
        if (a.Nachher is not null) anfrage["next_text"] = a.Nachher;
        // language_code versteht multilingual_v2 nicht (laut API-Doku)
        if (!string.IsNullOrEmpty(stimme.Sprache) && !modell.StartsWith("eleven_multilingual_v2", StringComparison.Ordinal))
            anfrage["language_code"] = stimme.Sprache;

        var stimmeId = Uri.EscapeDataString(a.Stimme ?? stimme.Stimme);
        using var antwort = await Sprecher.SendenAsync(http, "ElevenLabs", $"v1/text-to-speech/{stimmeId}?output_format=wav_24000", anfrage);
        var wav = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(wav, await antwort.Content.ReadAsByteArrayAsync());
            return Ton.WavLesen(wav);
        }
        finally { File.Delete(wav); }
    }

    /// <summary>Stimmen des Kontos (eigene und gespeicherte) mit ID, Name und Merkmalen; optional Suchbegriff.</summary>
    public async Task<List<string>> StimmenAsync(string? suche)
    {
        var zeilen = new List<string>();
        string? weiter = null;
        do
        {
            var url = "v2/voices?page_size=100&sort=name&sort_direction=asc" +
                      (suche is null ? "" : "&search=" + Uri.EscapeDataString(suche)) +
                      (weiter is null ? "" : "&next_page_token=" + Uri.EscapeDataString(weiter));
            using var antwort = await http.GetAsync(url);
            var json = await antwort.Content.ReadAsStringAsync();
            if (!antwort.IsSuccessStatusCode) throw new TutorialException($"ElevenLabs meldet {(int)antwort.StatusCode}: {Sprecher.Fehlertext(json)}");
            using var doc = JsonDocument.Parse(json);
            foreach (var v in doc.RootElement.GetProperty("voices").EnumerateArray())
            {
                var merkmale = v.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Object
                    ? string.Join(", ", l.EnumerateObject().Select(p => p.Value.GetString()).Where(x => !string.IsNullOrEmpty(x)))
                    : "";
                var sprachen = v.TryGetProperty("verified_languages", out var vl) && vl.ValueKind == JsonValueKind.Array
                    ? string.Join(",", vl.EnumerateArray().Select(x => x.TryGetProperty("language", out var s) ? s.GetString() : null).Where(x => x is not null).Distinct())
                    : "";
                zeilen.Add($"{v.GetProperty("voice_id").GetString(),-22} {v.GetProperty("name").GetString(),-30} {merkmale}" +
                           (sprachen.Length > 0 ? $" [{sprachen}]" : ""));
            }
            weiter = doc.RootElement.TryGetProperty("has_more", out var mehr) && mehr.GetBoolean()
                ? doc.RootElement.GetProperty("next_page_token").GetString() : null;
        } while (weiter is not null);
        return zeilen;
    }

    public void Dispose() => http.Dispose();
}

/// <summary>OpenAI Text-to-Speech (POST /v1/audio/speech, rohes PCM). Modelle laut OpenAI ab 2027-01-06 abgeschaltet.</summary>
sealed class OpenAiStimme : ISprecher
{
    readonly HttpClient http = new() { BaseAddress = new Uri("https://api.openai.com/"), Timeout = TimeSpan.FromMinutes(3) };
    readonly StimmeEinstellung stimme;

    public OpenAiStimme(StimmeEinstellung stimme)
    {
        this.stimme = stimme;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Sprecher.Schluessel("OPENAI_API_KEY", "OpenAI"));
    }

    public IEnumerable<string> Merkmale => MerkmaleVon(stimme);

    public static IEnumerable<string> MerkmaleVon(StimmeEinstellung s) => [s.Modell, s.Stimme, s.Anweisung.Trim(), Sprecher.Zahl(s.Tempo)];

    public async Task<byte[]> SprechenAsync(Sprechauftrag a)
    {
        var modell = a.Modell ?? stimme.Modell;
        var anfrage = new Dictionary<string, object>
        {
            ["model"] = modell,
            ["voice"] = a.Stimme ?? stimme.Stimme,
            ["input"] = a.Text,
            ["response_format"] = "pcm",
        };
        if (Math.Abs(stimme.Tempo - 1.0) > 0.001) anfrage["speed"] = stimme.Tempo;   // nur senden, wenn abweichend
        // Anweisungen versteht nur gpt-4o-mini-tts (nicht tts-1/tts-1-hd)
        if (!modell.StartsWith("tts-1", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(stimme.Anweisung))
            anfrage["instructions"] = stimme.Anweisung.Trim();
        using var antwort = await Sprecher.SendenAsync(http, "OpenAI", "v1/audio/speech", anfrage);
        var pcm = await antwort.Content.ReadAsByteArrayAsync();
        return pcm.Length % 2 == 0 ? pcm : pcm[..^1];
    }

    public void Dispose() => http.Dispose();
}

/// <summary>Windows-Stimme (SAPI, offline): deutsche Stimme, sonst die Standardstimme. Klingt mechanisch – nur für Probeläufe.</summary>
sealed class WindowsStimme(StimmeEinstellung stimme) : ISprecher
{
    public IEnumerable<string> Merkmale => MerkmaleVon(stimme);

    public static IEnumerable<string> MerkmaleVon(StimmeEinstellung s) => [Sprecher.Zahl(s.Tempo)];

    public Task<byte[]> SprechenAsync(Sprechauftrag a)
    {
        using var synth = new SpeechSynthesizer();
        var deutsch = synth.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo?.Culture?.Name == "de-DE")?.VoiceInfo?.Name;
        if (deutsch is not null) synth.SelectVoice(deutsch);
        synth.Rate = Math.Clamp((int)Math.Round((stimme.Tempo - 1.0) * 10), -10, 10);
        using var puffer = new MemoryStream();
        synth.SetOutputToAudioStream(puffer, new SpeechAudioFormatInfo(Ton.Abtastrate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        synth.Speak(a.Text);
        synth.SetOutputToNull();
        return Task.FromResult(puffer.ToArray());
    }

    public void Dispose() { }
}
