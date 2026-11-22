using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ERechnung.Output.Pdf;

/// <summary>
/// Entfernt Merkmale, die PDF/A-3 verletzen und in Briefbögen häufig vorkommen
/// (Befund Phase 0: Bilder mit <c>/Interpolate true</c>, ISO 19005-3 Abschnitt 6.2.8).
/// Außerdem werden Annotationen (Links, Kommentare) und Seitenaktionen (<c>/AA</c>, z. B. JavaScript)
/// des Briefbogens entfernt – auf einer Rechnung haben sie keine Funktion.
/// </summary>
public static class PdfASanitizer
{
    public static byte[] Sanitize(byte[] pdf, out int fixedCount)
    {
        using var input = new MemoryStream(pdf);
        var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        fixedCount = 0;
        foreach (var page in doc.Pages)
        {
            foreach (var key in new[] { "/Annots", "/AA" })
                if (page.Elements.ContainsKey(key)) { page.Elements.Remove(key); fixedCount++; }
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
