using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using Ferdinand.TestSupport;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>PDF/A-Bereinigung von Briefbögen und Vorschau: Bildinterpolation, Links, Seitenaktionen, nicht erlaubte Seiteneinträge.</summary>
public class PdfASanitizerTests
{
    [Fact]
    public void Sanitizer_RemovesInterpolateFromImages()
    {
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        var once = PdfASanitizer.Sanitize(template, out var fixedFirst);
        PdfASanitizer.Sanitize(once, out var fixedSecond);

        Assert.True(fixedFirst >= 1);
        Assert.Equal(0, fixedSecond);
    }

    [Fact]
    public void Sanitizer_RemovesLinksAndPageActions()
    {
        var clean = PdfASanitizer.Sanitize(TestTemplates.Create("javascript_links"), out var n);
        Assert.True(n >= 2);
        var page = PdfReader.Open(new MemoryStream(clean), PdfDocumentOpenMode.Import).Pages[0];
        Assert.False(page.Elements.ContainsKey("/Annots"));
        Assert.False(page.Elements.ContainsKey("/AA"));
    }

    [Fact]
    public void Sanitizer_KeepsOnlyWhitelistedPageKeys()
    {
        var doc = PdfReader.Open(new MemoryStream(TestTemplates.Create("rgb_sauber")), PdfDocumentOpenMode.Modify);
        var page = doc.Pages[0];
        page.Elements["/PieceInfo"] = new PdfDictionary(doc);
        page.Elements["/Dur"] = new PdfInteger(5);
        page.Elements["/Tabs"] = new PdfName("/S");
        page.Elements["/Rotate"] = new PdfInteger(0);
        using var ms = new MemoryStream();
        doc.Save(ms);

        var clean = PdfASanitizer.Sanitize(ms.ToArray(), out var n);
        Assert.True(n >= 3);
        var keys = PdfReader.Open(new MemoryStream(clean), PdfDocumentOpenMode.Import).Pages[0].Elements.Keys;
        Assert.All(keys, k => Assert.Contains(k, PdfASanitizer.AllowedPageKeys));
        Assert.Contains("/MediaBox", keys);
        Assert.Contains("/Contents", keys);
        Assert.Contains("/Rotate", keys);
    }

    [Fact]
    public void Preview_IsSanitized()
    {
        var gen = new InvoiceDocumentGenerator();
        var r = gen.Preview(Invoice("RE-1", Line("Etiketten", 1, "STK", 10m)), Sender(), TestTemplates.Create("javascript_links"), LayoutConfig.Default);
        var page = PdfReader.Open(new MemoryStream(r.Pdf), PdfDocumentOpenMode.Import).Pages[0];
        Assert.False(page.Elements.ContainsKey("/Annots"));
        Assert.False(page.Elements.ContainsKey("/AA"));
    }
}
