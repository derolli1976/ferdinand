using System.Globalization;
using System.Security;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using s2industries.ZUGFeRD.PDF;

namespace Ferdinand.Output.Pdf;

/// <summary>
/// Macht aus dem sichtbaren PDF ein PDF/A-3b <b>ohne</b> eingebettete Datei – für Angebote, die keine E-Rechnung
/// sind. Aufbau wie beim Einbetten des XML durch ZUGFeRD-csharp (XMP-Metadaten, Ausgabeprofil sRGB), damit Angebote
/// und Rechnungen denselben Weg gehen; es fehlen nur Anhang und Factur-X-Angaben.
/// </summary>
public static class PdfADocument
{
    /// <summary>sRGB-Profil aus ZUGFeRD-csharp – dasselbe, das die Rechnungen tragen.</summary>
    private const string IccResource = "s2industries.ZUGFeRD.PDF.Resources.sRGB-IEC61966-2.1.icc";

    /// <param name="visualPdf">Bereinigtes PDF mit eingebetteten Schriften (<see cref="PdfASanitizer"/>).</param>
    public static byte[] Create(byte[] visualPdf, string title, string author, DateTimeOffset created)
    {
        using var source = new MemoryStream(visualPdf);
        var input = PdfReader.Open(source, PdfDocumentOpenMode.Import);
        var output = new PdfDocument();
        output.Options.ManualXmpGeneration = true; // eigene Metadaten statt der von PDFsharp
        foreach (var page in input.Pages) output.AddPage(page);
        output.Info.Title = title;
        output.Info.Author = author;
        output.Info.Creator = "FERDInAND";

        var metadata = new PdfDictionary();
        metadata.CreateStream(Encoding.UTF8.GetBytes(Xmp(title, author, created)));
        metadata.Elements.Add("/Type", new PdfName("/Metadata"));
        metadata.Elements.Add("/Subtype", new PdfName("/XML"));
        output.Internals.AddObject(metadata);
        output.Internals.Catalog.Elements.Add("/Metadata", metadata.Reference);

        var profile = new PdfDictionary();
        profile.CreateStream(IccProfile());
        profile.Elements.Add("/N", new PdfInteger(3));
        output.Internals.AddObject(profile);
        var intent = new PdfDictionary();
        intent.Elements.Add("/Type", new PdfName("/OutputIntent"));
        intent.Elements.Add("/S", new PdfName("/GTS_PDFA1"));
        intent.Elements.Add("/OutputConditionIdentifier", new PdfString("sRGB IEC61966-2.1"));
        intent.Elements.Add("/DestOutputProfile", profile.Reference);
        output.Internals.AddObject(intent);
        var intents = new PdfArray();
        intents.Elements.Add(intent.Reference!); // nach AddObject gesetzt
        output.Internals.Catalog.Elements.Add("/OutputIntents", intents);

        using var target = new MemoryStream();
        output.Save(target);
        return target.ToArray();
    }

    private static byte[] IccProfile()
    {
        using var stream = typeof(InvoicePdfProcessor).Assembly.GetManifestResourceStream(IccResource)
                           ?? throw new InvalidOperationException("Das Farbprofil sRGB für PDF/A fehlt (Ressource von ZUGFeRD-csharp).");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string Xmp(string title, string author, DateTimeOffset created)
    {
        var date = created.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        return $"""
            <?xpacket begin="{'\uFEFF'}" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/">
                  <pdfaid:part>3</pdfaid:part>
                  <pdfaid:conformance>B</pdfaid:conformance>
                </rdf:Description>
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
                  <dc:format>application/pdf</dc:format>
                  <dc:title><rdf:Alt><rdf:li xml:lang="x-default">{SecurityElement.Escape(title)}</rdf:li></rdf:Alt></dc:title>
                  <dc:creator><rdf:Seq><rdf:li>{SecurityElement.Escape(author)}</rdf:li></rdf:Seq></dc:creator>
                </rdf:Description>
                <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/">
                  <xmp:CreatorTool>FERDInAND</xmp:CreatorTool>
                  <xmp:CreateDate>{date}</xmp:CreateDate>
                  <xmp:ModifyDate>{date}</xmp:ModifyDate>
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            <?xpacket end="w"?>
            """;
    }
}
