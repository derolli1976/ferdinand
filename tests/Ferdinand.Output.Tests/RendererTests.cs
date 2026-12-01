using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>Rechnungsseite: Seitenumfang, Überlauf, Überlappungen, Lieferanschrift, Summenblock, Wasserzeichen, Schriften.</summary>
public class RendererTests
{
    private static RenderResult Render(Invoice inv, byte[]? template = null, LayoutConfig? layout = null, bool draft = false) =>
        InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv), template, layout ?? LayoutConfig.Default, draft));

    private static Invoice Simple(params InvoiceLine[] lines) =>
        Invoice("RE-1", lines.Length > 0 ? lines : [Line("Etiketten", 1, "STK", 10m)]);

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
        Assert.True(r.Extents.ContentBottom > LayoutConfig.Default.BodyBottom);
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
        Assert.NotEmpty(r.Overlaps);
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
        Assert.Empty(r.Overlaps);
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

        // Spalte schmaler als ein Zeichen: je Zeile ein Zeichen, keine leeren Zeilen (früher Endlosschleife)
        Assert.Equal(["W", "W", "W"], w.Wrap("WW W", w.Regular, 0.5));
    }

    [Fact]
    public void InfoBlock_WrappedLabel_CountsForTheRowHeight()
    {
        // „Unsere Auftragsnummer“ ist breiter als die Beschriftungsspalte (27,3 mm) und bricht um; die nächste Zeile
        // muss darunter beginnen
        var inv = All().First().Invoice with { SellerOrderReference = "4711" };
        var shortLabel = LayoutConfig.Default with { Labels = new LayoutLabels { SellerOrderReference = "Auftrag" } };
        var wrapped = Render(inv).Extents.InfoBottom;
        var single = Render(inv, layout: shortLabel).Extents.InfoBottom;
        Assert.True(wrapped > single + 2, $"{single} → {wrapped}");
    }

    // ------------------------------------------------------------------ Lieferanschrift

    [Fact]
    public void DeliveryLine_OnlyWhenDifferent_CountryOnlyIfForeign()
    {
        var inv = Simple();
        Assert.Null(InvoicePdfRenderer.DeliveryLine(inv, Sender()));

        // gleiche Anschrift (andere Schreibweise) → nicht drucken
        var same = inv.Recipient.Address with { Line2 = null, Name = " kunde ag ", City = "KUNDENSTADT" };
        Assert.Null(InvoicePdfRenderer.DeliveryLine(inv with { DeliveryAddress = same }, Sender()));

        var other = new Address { Name = "Kunde AG Lager", Street = "Hafenstraße 1", Postcode = "20457", City = "Hamburg", CountryCode = "DE" };
        Assert.Equal("Lieferanschrift: Kunde AG Lager, Hafenstraße 1, 20457 Hamburg",
            InvoicePdfRenderer.DeliveryLine(inv with { DeliveryAddress = other }, Sender()));

        var foreign = other with { Postcode = "1010", City = "Wien", CountryCode = "AT" };
        Assert.Equal("Lieferanschrift: Kunde AG Lager, Hafenstraße 1, 1010 Wien, Österreich",
            InvoicePdfRenderer.DeliveryLine(inv with { DeliveryAddress = foreign }, Sender()));

        // nur die Zusatzzeile weicht ab → andere Anschrift, Zusatz wird gedruckt
        var line2 = inv.Recipient.Address with { Line2 = "Tor 3" };
        Assert.Equal("Lieferanschrift: Kunde AG, Tor 3, Kundenweg 5, 54321 Kundenstadt",
            InvoicePdfRenderer.DeliveryLine(inv with { DeliveryAddress = line2 }, Sender()));
    }

    [Fact]
    public void DeliveryLine_IsPrinted_AndCountsForContentHeight()
    {
        var inv = Simple();
        var with = inv with { DeliveryAddress = new Address { Name = "Lager", Street = "Hafenstraße 1", Postcode = "20457", City = "Hamburg" } };
        var a = Render(inv);
        var b = Render(with);
        Assert.True(b.Extents.ContentBottom > a.Extents.ContentBottom + 3);
    }

    [Fact]
    public void DeliveryLine_TakesPartInOverflowCheck()
    {
        var inv = Simple() with { DeliveryAddress = new Address { Name = string.Join(" ", Enumerable.Repeat("Lieferanschrift", 400)), City = "Hamburg" } };
        var r = Render(inv);
        Assert.True(r.Overflow);
        Assert.NotEmpty(r.Blocking);
    }

    [Fact]
    public void WorstCaseSample_HasDeliveryAddressAndLargeAmounts()
    {
        var inv = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        Assert.NotNull(InvoicePdfRenderer.DeliveryLine(inv, Sender()));
        Assert.Contains(inv.Lines, l => l.UnitPrice >= 99_999m);
        Assert.Contains(inv.Lines, l => l.Quantity >= 1000m);
    }

    // ------------------------------------------------------------------ Zeilenhöhe über alle Zellen

    [Fact]
    public void Amounts_NeverWrap_TooWideAmountBlocksFinalizing()
    {
        var layout = LayoutConfig.Default with { FontSize = LayoutConfig.MaxFontSize };
        var small = Render(Simple(Line("X", 1, "STK", 1m)), layout: layout);
        var large = Render(Simple(Line("X", 1, "STK", 999_999_999.99m)), layout: layout);
        // „999.999.999,99 €“ passt bei 12 pt weder in Einzelpreis noch in Gesamt: nicht umbrechen, sondern melden
        Assert.Empty(small.TooWideAmounts!);
        Assert.Contains(large.Blocking, b => b.StartsWith("Der Betrag „999.999.999,99 €“ passt nicht in seine Spalte."));
        // Grenzen (gemessen 2026-11-30): Informationsblock bei 12 pt bis 9.999,99 €, bei 9 pt bis 999.999,99 €;
        // die Bezugszeile skaliert ihre Spalten mit der Schrift
        Assert.Empty(Render(Simple(Line("X", 1, "STK", 9_999.99m)), layout: layout).TooWideAmounts!);
        Assert.NotEmpty(Render(Simple(Line("X", 1, "STK", 99_999.99m)), layout: layout).TooWideAmounts!);
        Assert.Empty(Render(Simple(Line("X", 1, "STK", 999_999.99m))).TooWideAmounts!);
        Assert.Empty(Render(Simple(Line("X", 1, "STK", 999_999.99m)),
            layout: layout with { Kind = LayoutKind.ReferenceLine }).TooWideAmounts!);
    }

    [Fact]
    public void WorstCaseSample_AtLargestFont_ShowsProblemsInLayout()
    {
        var inv = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        var normal = Render(inv);
        var large = Render(inv, layout: LayoutConfig.Default with { FontSize = LayoutConfig.MaxFontSize });
        Assert.False(normal.Overflow);
        Assert.True(large.Overflow); // große Beträge und lange Texte passen bei 12 pt nicht mehr
    }

    // ------------------------------------------------------------------ Nettopreise

    [Fact]
    public void NetPrices_RenderWithoutWarnings_AndShorterTotalsThanGrossWithRounding()
    {
        var gross = Invoice("RE-1", Line("Kleinteil", 1, "STK", 1.22m), Line("Buch", 1, "STK", 1.22m, 7));
        Assert.NotEqual(0m, InvoiceCalculator.Calculate(gross).RoundingAmount);
        var net = gross with { PriceMode = PriceMode.Net };

        var g = Render(gross);
        var n = Render(net);
        Assert.Empty(n.Warnings);
        // brutto mit Rundung: Netto, 2× USt, Summe, Rundung, Zahlbetrag – netto: Netto, 2× USt, Gesamtbetrag
        Assert.True(n.Extents.ContentBottom < g.Extents.ContentBottom - 5, $"{n.Extents.ContentBottom} / {g.Extents.ContentBottom}");
    }

    // ------------------------------------------------------------------ Wasserzeichen „DEMO“

    [Fact]
    public void DemoWatermark_IsDrawn_WithoutLayoutWarnings()
    {
        var inv = Simple();
        var calc = InvoiceCalculator.Calculate(inv);
        var plain = InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), calc, null, LayoutConfig.Default, Draft: false));
        var demo = InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), calc, null, LayoutConfig.Default, Draft: false, Demo: true));
        Assert.Empty(demo.Warnings);
        Assert.Equal(plain.Extents, demo.Extents);
        Assert.True(demo.Pdf.Length > plain.Pdf.Length);

        var generator = new InvoiceDocumentGenerator { Demo = true };
        Assert.True(generator.Preview(inv, Sender(), null, LayoutConfig.Default).Pdf.Length
                    > new InvoiceDocumentGenerator().Preview(inv, Sender(), null, LayoutConfig.Default).Pdf.Length);
    }

    // ------------------------------------------------------------------ Einheit und Schriften

    [Fact]
    public void QuantityText_UnknownUnit_ShowsKey_KnownUnitShowsLabel()
    {
        Assert.Equal("25 " + Units.Find("TSD")!.Label, InvoicePdfRenderer.QuantityText(Line("x", 25, "TSD", 1m)));
        Assert.Equal("3 XYZ", InvoicePdfRenderer.QuantityText(Line("x", 3, "XYZ", 1m)));
        Assert.Equal("3", InvoicePdfRenderer.QuantityText(Line("x", 3, "", 1m)));
    }

    private static string FontDir(params string[] faces)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ferdinand-font-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        foreach (var face in faces) File.WriteAllBytes(Path.Combine(dir, face + ".ttf"), [0]);
        return dir;
    }

    [Fact]
    public void FontResolver_TahomaItalic_IsSimulated()
    {
        var resolver = new WindowsFontResolver(FontDir("tahoma", "tahomabd", "arial"));

        var italic = resolver.ResolveTypeface("Tahoma", bold: false, italic: true)!;
        Assert.Equal("tahoma", italic.FaceName);
        Assert.True(italic.MustSimulateItalic);
        Assert.False(italic.MustSimulateBold);

        var boldItalic = resolver.ResolveTypeface("Tahoma", bold: true, italic: true)!;
        Assert.Equal("tahomabd", boldItalic.FaceName);
        Assert.True(boldItalic.MustSimulateItalic);
        Assert.False(boldItalic.MustSimulateBold);

        var bold = resolver.ResolveTypeface("Tahoma", bold: true, italic: false)!;
        Assert.Equal("tahomabd", bold.FaceName);
        Assert.False(bold.MustSimulateItalic);
    }

    [Fact]
    public void FontResolver_MissingArial_FallsBackToOtherFamily_OrReportsClearly()
    {
        var resolver = new WindowsFontResolver(FontDir("verdana", "verdanab"));
        Assert.Equal("verdana", resolver.ResolveTypeface("Arial", false, false)!.FaceName);
        Assert.Equal("verdana", resolver.ResolveTypeface("Unbekannt", false, false)!.FaceName);
        var italic = resolver.ResolveTypeface("Arial", false, true)!;
        Assert.Equal("verdana", italic.FaceName);
        Assert.True(italic.MustSimulateItalic);

        var empty = new WindowsFontResolver(FontDir());
        var ex = Assert.Throws<FileNotFoundException>(() => empty.ResolveTypeface("Arial", false, false));
        Assert.Contains("Keine passende Schrift", ex.Message);
        Assert.Throws<FileNotFoundException>(() => empty.GetFont("arial"));
    }

    [Fact]
    public void FontResolver_NamesTheSubstitute_WhenTheChosenFontIsMissing()
    {
        var resolver = new WindowsFontResolver(FontDir("verdana", "verdanab", "arial"));
        Assert.Null(resolver.SubstituteFor("Verdana"));
        Assert.Equal("Arial", resolver.SubstituteFor("Calibri"));
        Assert.Equal("Arial", resolver.SubstituteFor("Unbekannt"));
    }

}
