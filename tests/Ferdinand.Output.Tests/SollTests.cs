using System.Text;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using static Ferdinand.Output.Tests.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>Phase 5b – Soll: Lieferanschrift, Zeilenhöhe, Bereinigung der Vorschau, BR-CO-25.</summary>
public class SollTests
{
    private static RenderResult Render(Invoice inv, LayoutConfig? layout = null) =>
        InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv), null,
            layout ?? LayoutConfig.Default, Draft: false));

    private static Invoice Simple(params InvoiceLine[] lines) =>
        Invoice("RE-1", lines.Length > 0 ? lines : [Line("Etiketten", 1, "STK", 10m)]);

    // ------------------------------------------------------------------ B6 Lieferanschrift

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

    // ------------------------------------------------------------------ B9 Zeilenhöhe über alle Zellen

    [Fact]
    public void RowHeight_IncludesWrappingNumberColumns()
    {
        var layout = LayoutConfig.Default with { FontSize = LayoutConfig.MaxFontSize };
        var small = Render(Simple(Line("X", 1, "STK", 1m)), layout);
        var large = Render(Simple(Line("X", 1, "STK", 999_999_999.99m)), layout);
        // „999.999.999,99 €“ bricht bei 12 pt in Einzelpreis und Gesamt um – die Zeile muss mitwachsen
        Assert.True(large.Extents.ContentBottom > small.Extents.ContentBottom + 3,
            $"{small.Extents.ContentBottom:0.0} → {large.Extents.ContentBottom:0.0}");
    }

    [Fact]
    public void WorstCaseSample_AtLargestFont_ShowsProblemsInLayout()
    {
        var inv = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        var normal = Render(inv);
        var large = Render(inv, LayoutConfig.Default with { FontSize = LayoutConfig.MaxFontSize });
        Assert.False(normal.Overflow);
        Assert.True(large.Overflow); // große Beträge und lange Texte passen bei 12 pt nicht mehr
    }

    // ------------------------------------------------------------------ B7 Bereinigung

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
        var r = gen.Preview(Simple(), Sender(), TestTemplates.Create("javascript_links"), LayoutConfig.Default);
        var page = PdfReader.Open(new MemoryStream(r.Pdf), PdfDocumentOpenMode.Import).Pages[0];
        Assert.False(page.Elements.ContainsKey("/Annots"));
        Assert.False(page.Elements.ContainsKey("/AA"));
    }

    // ------------------------------------------------------------------ C5 BR-CO-25

    [Fact]
    public void PaymentTerms_DefaultWhenNeitherDueDateNorTerms()
    {
        var inv = Simple() with { DueDate = null, PaymentTerms = null };
        var calc = InvoiceCalculator.Calculate(inv);
        Assert.Equal(InvoiceDocumentGenerator.DefaultPaymentTerms, InvoiceDocumentGenerator.WithPaymentTerms(inv, calc).PaymentTerms);

        var correction = inv with { Kind = InvoiceKind.Correction, CorrectedInvoiceNumber = "RE-0", CorrectedInvoiceDate = new DateOnly(2026, 11, 1) };
        Assert.Equal(CorrectionTexts.RefundNote, InvoiceDocumentGenerator.WithPaymentTerms(correction, calc).PaymentTerms);

        var due = inv with { DueDate = new DateOnly(2026, 12, 5) };
        Assert.Same(due, InvoiceDocumentGenerator.WithPaymentTerms(due, calc));
        var terms = inv with { PaymentTerms = "Zahlbar in 30 Tagen." };
        Assert.Same(terms, InvoiceDocumentGenerator.WithPaymentTerms(terms, calc));

        var zero = Simple(Line("Kostenlos", 1, "STK", 0m)) with { DueDate = null, PaymentTerms = null };
        Assert.Null(InvoiceDocumentGenerator.WithPaymentTerms(zero, InvoiceCalculator.Calculate(zero)).PaymentTerms);
    }

    [Fact]
    public void PaymentTerms_DefaultIsInPdfAndXml()
    {
        var inv = Simple() with { DueDate = null, PaymentTerms = null };
        var gen = new InvoiceDocumentGenerator();
        var final = gen.CreateFinal(inv, Sender(), null, LayoutConfig.Default);
        Assert.Contains(InvoiceDocumentGenerator.DefaultPaymentTerms, Encoding.UTF8.GetString(final.Xml));
        // Vorschau druckt den Text ebenfalls (Inhalt wird höher als mit Fälligkeit ohne Zahlungsbedingung)
        var preview = gen.Preview(inv, Sender(), null, LayoutConfig.Default);
        var withDue = gen.Preview(inv with { DueDate = new DateOnly(2026, 12, 5) }, Sender(), null, LayoutConfig.Default);
        Assert.True(preview.Extents.ContentBottom > withDue.Extents.ContentBottom + 3);
        Assert.Null(inv.PaymentTerms); // gespeicherte Rechnung unverändert
    }

    // ------------------------------------------------------------------ Phase 11 Nettopreise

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

    // ------------------------------------------------------------------ Phase 12 Demo-Wasserzeichen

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
}
