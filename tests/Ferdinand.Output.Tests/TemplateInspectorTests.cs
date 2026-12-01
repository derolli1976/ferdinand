using System.Text;
using PdfSharp.Pdf;
using Ferdinand.Output.Pdf;
using Ferdinand.TestSupport;

namespace Ferdinand.Output.Tests;

/// <summary>Prüfung hochgeladener Briefbögen auf PDF/A-3-Tauglichkeit.</summary>
public class TemplateInspectorTests
{
    private static byte[] Mock(string name) => File.ReadAllBytes(RepoPaths.Letterhead(name));

    public static TheoryData<string, bool> Cases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, rejected) in TestTemplates.Cases()) data.Add(name, rejected);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Inspect_FindsExpectedProblem(string name, bool rejected)
    {
        var r = TemplateInspector.Inspect(TestTemplates.Create(name));
        Assert.True(rejected != r.Accepted, $"{name}: {string.Join(" | ", r.Errors)}");
        if (rejected) Assert.Contains(r.Errors, e => e.Contains("PDF/A") || e.Contains("neu exportieren"));
    }

    [Theory]
    [InlineData("etiketten")]
    [InlineData("service")]
    public void MockLetterheads_AreAccepted_InterpolateNoted(string name)
    {
        var r = TemplateInspector.Inspect(Mock(name));
        Assert.True(r.Accepted, string.Join(" | ", r.Errors));
        Assert.Contains(r.Notes, n => n.Contains("Interpolate"));
    }

    [Fact]
    public void Specific_Messages()
    {
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("schrift_nicht_eingebettet")).Errors, e => e.Contains("Helvetica"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("lzw_grafik")).Errors, e => e.Contains("LZW"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("cmyk_bild")).Errors, e => e.Contains("CMYK"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("javascript_links")).Notes, n => n.Contains("Links"));
    }

    [Fact]
    public void PasswordProtected_IsRejected()
    {
        var r = TemplateInspector.Inspect(TestTemplates.Create("kennwort"));
        Assert.False(r.Accepted);
        Assert.Contains(r.Errors, e => e.Contains("kennwort"));
    }

    [Fact]
    public void NotAPdf_IsRejected() =>
        Assert.False(TemplateInspector.Inspect("Hallo"u8.ToArray()).Accepted);

    /// <summary>PDF mit einer Seite, deren Inhalt aus den angegebenen Bytes besteht.</summary>
    private static byte[] WithContent(string content)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var stream = new PdfDictionary(doc);
        stream.CreateStream(Encoding.Latin1.GetBytes(content));
        doc.Internals.AddObject(stream);
        page.Elements["/Contents"] = stream.Reference;
        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Befund 9: Ein Inhalt, der sich nicht lesen lässt, wurde früher ungeprüft angenommen. Eine nicht geschlossene
    /// Zeichenkette ließ PDFsharp sogar endlos lesen (OutOfMemoryException, das Programm wäre beendet worden).
    /// </summary>
    [Theory]
    [InlineData("<< /A", "kann nicht gelesen")]
    [InlineData("BI /W 1 /H 1 ID x", "kann nicht gelesen")]
    [InlineData("q ( nicht geschlossen", "nicht geschlossene Zeichenkette")]
    [InlineData("q (a(b)c Tj", "nicht geschlossene Zeichenkette")]
    public void UnreadableContent_IsRejected(string content, string message)
    {
        var r = TemplateInspector.Inspect(WithContent(content));
        Assert.False(r.Accepted);
        Assert.Contains(r.Errors, e => e.Contains("Inhalt der Seite") && e.Contains(message));
    }

    [Theory]
    [InlineData("q 0 0 1 rg (Klammer \\) maskiert, (paarweise) ok) Tj % Kommentar mit ( Klammer\nQ")]
    [InlineData("q BI /W 2 /H 1 /CS /RGB /BPC 8 ID ((((() EI Q")] // Bilddaten dürfen Klammern enthalten
    public void ReadableContent_WithBracketsInStringsCommentsAndInlineImages_IsAccepted(string content)
    {
        Assert.False(TemplateInspector.HasUnterminatedString(Encoding.Latin1.GetBytes(content)));
    }


}
