// Tonformat der Vertonung: PCM 24 kHz, 16 Bit, mono, little-endian (WAV lesen und schreiben).
// Die Anbieter (ElevenLabs, OpenAI, Windows) und der Zwischenspeicher stehen in Stimmen.cs.
using System.Text;

namespace TutorialBuild;

static class Ton
{
    public const int Abtastrate = 24000;          // OpenAI „pcm“: 24 kHz, 16 Bit signed, little-endian, mono
    public const int BytesProSample = 2;

    public static double Sekunden(long bytes) => bytes / (double)(Abtastrate * BytesProSample);

    public static void WavSchreiben(string pfad, ReadOnlySpan<byte> pcm)
    {
        using var datei = File.Create(pfad);
        using var w = new BinaryWriter(datei);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Abtastrate); w.Write(Abtastrate * BytesProSample); w.Write((short)BytesProSample); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length); w.Write(pcm);
    }

    /// <summary>Liest die Abtastwerte einer WAV-Datei im obigen Format (sucht den data-Block).</summary>
    public static byte[] WavLesen(string pfad)
    {
        var b = File.ReadAllBytes(pfad);
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE")
            throw new TutorialException($"{pfad} ist keine WAV-Datei.");
        var pos = 12;
        while (pos + 8 <= b.Length)
        {
            var id = Encoding.ASCII.GetString(b, pos, 4);
            var laenge = BitConverter.ToInt32(b, pos + 4);
            if (id == "fmt ")
            {
                var kanaele = BitConverter.ToInt16(b, pos + 10);
                var rate = BitConverter.ToInt32(b, pos + 12);
                var bits = BitConverter.ToInt16(b, pos + 22);
                if (kanaele != 1 || rate != Abtastrate || bits != 16)
                    throw new TutorialException($"{pfad}: erwartet {Abtastrate} Hz, 16 Bit, mono (ist {rate} Hz, {bits} Bit, {kanaele} Kanäle).");
            }
            if (id == "data")
            {
                var ende = laenge < 0 || pos + 8 + laenge > b.Length ? b.Length : pos + 8 + laenge;
                return b[(pos + 8)..ende];
            }
            pos += 8 + laenge + (laenge & 1);
        }
        throw new TutorialException($"{pfad}: kein data-Block.");
    }
}
