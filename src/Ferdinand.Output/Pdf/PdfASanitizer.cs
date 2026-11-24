using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Ferdinand.Output.Pdf;

/// <summary>
/// Entfernt Merkmale, die PDF/A-3 verletzen und in Briefbögen häufig vorkommen
/// (z. B. Bilder mit <c>/Interpolate true</c>, unzulässig nach ISO 19005-3 Abschnitt 6.2.8).
/// Von den Seiten bleiben nur die Schlüssel erhalten, die das Aussehen bestimmen (Whitelist). Damit fallen
/// Annotationen (Links, Kommentare, <c>/Annots</c>), Seitenaktionen (<c>/AA</c>, z. B. JavaScript), Übergänge,
/// Vorschaubilder und Metadaten des Briefbogens weg – auf einer Rechnung haben sie keine Funktion.
/// </summary>
public static class PdfASanitizer
{
    /// <summary>Erlaubte Schlüssel eines Seitenobjekts (ISO 32000-1, Tabelle 30).</summary>
    public static readonly IReadOnlySet<string> AllowedPageKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "/Type", "/Parent", "/Resources", "/Contents", "/MediaBox", "/CropBox", "/BleedBox", "/TrimBox", "/ArtBox",
        "/Rotate", "/Group", "/UserUnit",
    };

    /// <summary>Bereinigt das PDF (siehe Klassenbeschreibung).</summary>
    public static byte[] Sanitize(byte[] pdf) => Sanitize(pdf, out _);

    /// <summary>Bereinigt das PDF; <paramref name="fixedCount"/> = Anzahl entfernter Einträge.</summary>
    public static byte[] Sanitize(byte[] pdf, out int fixedCount)
    {
        using var input = new MemoryStream(pdf);
        var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        fixedCount = 0;
        foreach (var page in doc.Pages)
        {
            foreach (var key in page.Elements.Keys.Where(k => !AllowedPageKeys.Contains(k)).ToList())
            {
                page.Elements.Remove(key);
                fixedCount++;
            }
        }
        foreach (var obj in doc.Internals.GetAllObjects())
        {
            if (obj is PdfDictionary d && d.Elements.GetName("/Subtype") == "/Image" && d.Elements.ContainsKey("/Interpolate"))
            {
                d.Elements.Remove("/Interpolate");
                fixedCount++;
            }
        }
        using var output = new MemoryStream();
        doc.Save(output);
        return output.ToArray();
    }
}
