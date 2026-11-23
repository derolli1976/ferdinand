using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using static Ferdinand.Output.Tests.Samples;

namespace Ferdinand.Output.Tests;

public class RendererTests
{
    private static RenderResult Render(Invoice inv, byte[]? template = null, LayoutConfig? layout = null, bool draft = false) =>
        InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv.Lines), template, layout ?? LayoutConfig.Default, draft));

    private static int PageCount(byte[] pdf) => PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import).PageCount;

    [Fact]
    public void AllSamples_FitOnOnePage_WithoutWarnings()
    {
        foreach (var (name, inv) in All())
        {
            var r = Render(inv);
            Assert.False(r.Overflow, name);
            Assert.True(r.Warnings.Count == 0, $"{name}: {string.Join("; ", r.Warnings)}");
            Assert.Equal(1, PageCount(r.Pdf));
        }
    }

    [Fact]
    public void LongTexts_AreDetectedAsOverflow()
    {
        var longText = string.Join("\n", Enumerable.Repeat("Sehr langer Freitext, der viele Zeilen belegt und die Seite füllt.", 60));
        var r = Render(Invoice("T-99", Line("x", 1, "STK", 1m)) with { FreeText = longText });

        Assert.True(r.Overflow);
        Assert.Contains(r.Warnings, w => w.Contains("unteren Rand"));
        Assert.True(r.ContentBottomMm > LayoutConfig.Default.BodyBottom);
    }

    [Fact]
    public void ThreeLongMultiLinePositions_StillFit()
    {
        var desc = "Zeile 1 mit etwas mehr Text zur Beschreibung\nZeile 2\nZeile 3 mit noch mehr Text, der umbrochen werden muss, weil er lang ist";
        var r = Render(Invoice("T-98",
            Line("Etiketten 50x30 mm weiß", 25, "TSD", 12.50m, description: desc),
            Line("Etiketten 100x50 mm gelb", 10, "TSD", 22.10m, description: desc),
            Line("Montage und Einrichtung", 4, "STD", 89.25m, description: desc)));
        Assert.False(r.Overflow, string.Join("; ", r.Warnings));
    }

    [Fact]
    public void CustomerNumber_AddsOneLineToInfoBlock()
    {
        var inv = All().First().Invoice;
        var without = Render(inv with { Recipient = inv.Recipient with { CustomerNumber = null } });
        var with = Render(inv with { Recipient = inv.Recipient with { CustomerNumber = "10023" } });
        Assert.True(with.Extents.InfoBottom > without.Extents.InfoBottom + 2);
        Assert.Empty(with.Warnings);
    }

    [Fact]
    public void InfoBlockOverlappingBody_IsWarned()
    {
        var layout = LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } };
        var r = Render(All().First().Invoice, layout: layout);
        Assert.Contains(r.Warnings, w => w.Contains("Informationsblock"));
        Assert.True(r.Overlap);
        Assert.Contains(r.Blocking, w => w.Contains("Informationsblock"));
    }

    [Fact]
    public void Blocking_ContainsOverflow_ButNotTemplateNotes()
    {
        var template = new PdfDocument();
        template.AddPage(); template.AddPage();
        using var ms = new MemoryStream();
        template.Save(ms);
        var longText = string.Join("\n", Enumerable.Repeat("Sehr langer Freitext, der viele Zeilen belegt und die Seite füllt.", 60));

        var r = Render(Invoice("T-97", Line("x", 1, "STK", 1m)) with { FreeText = longText }, ms.ToArray());
        Assert.False(r.Overlap);
        Assert.Contains(r.Blocking, w => w.Contains("unteren Rand"));
        Assert.DoesNotContain(r.Blocking, w => w.Contains("mehrere Seiten"));
        Assert.Contains(r.Warnings, w => w.Contains("mehrere Seiten"));
    }

    [Fact]
    public void CreateFinal_RejectsOverlap()
    {
        var layout = LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } };
        var ex = Assert.Throws<DocumentGenerationException>(() =>
            new InvoiceDocumentGenerator().CreateFinal(All().First().Invoice, Sender(), null, layout));
        Assert.Contains("Informationsblock", ex.Message);
    }

    [Fact]
    public void MultiPageTemplate_UsesFirstPage_AndWarns()
    {
        var template = new PdfDocument();
        template.AddPage(); template.AddPage();
        using var ms = new MemoryStream();
        template.Save(ms);

        var r = Render(All().First().Invoice, ms.ToArray());
        Assert.Equal(1, PageCount(r.Pdf));
        Assert.Contains(r.Warnings, w => w.Contains("mehrere Seiten"));
    }

    [Fact]
    public void Draft_IsLargerThanFinal_BecauseOfWatermark()
    {
        var inv = All().First().Invoice;
        Assert.NotEqual(Render(inv, draft: true).Pdf.Length, Render(inv).Pdf.Length);
    }

    [Fact]
    public void Wrap_BreaksLongTextAndHonorsNewlines()
    {
        var doc = new PdfDocument();
        using var g = XGraphics.FromPdfPage(doc.AddPage());
        var w = new PageWriter(g, LayoutConfig.Default);

        Assert.Equal(["a", "b"], w.Wrap("a\nb", w.Regular, 50));
        var lines = w.Wrap(string.Join(" ", Enumerable.Repeat("Wort", 40)), w.Regular, 40);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(g.MeasureString(l, w.Regular).Width <= 40 * 72 / 25.4 + 0.01));

        var hard = w.Wrap(new string('X', 200), w.Regular, 20); // überlanges Wort ohne Leerzeichen
        Assert.True(hard.Count > 1);
        Assert.Equal(200, hard.Sum(l => l.Length));
    }

    [Fact]
    public void Sanitizer_RemovesInterpolateFromImages()
    {
        var template = File.ReadAllBytes(RepoFile("assets/vorlagen/briefbogen-muster-etiketten.pdf"));
        var once = PdfASanitizer.Sanitize(template, out var fixedFirst);
        PdfASanitizer.Sanitize(once, out var fixedSecond);

        Assert.True(fixedFirst >= 1);
        Assert.Equal(0, fixedSecond);
    }

    [Fact]
    public void LayoutConfig_JsonRoundTrip()
    {
        var layout = LayoutConfig.Default with { FontFamily = "Calibri", Info = new Block(120, 48, 75), PrintSenderLine = false };
        Assert.Equal(layout, LayoutConfig.FromJson(layout.ToJson()));
        Assert.Equal(LayoutConfig.Default, LayoutConfig.FromJson(null));
    }

    internal static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Wurzel nicht gefunden."), relative);
    }
}
