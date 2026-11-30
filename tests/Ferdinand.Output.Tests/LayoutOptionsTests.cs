using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>
/// Gestaltung ab 0.9: Aufbau „Bezugszeile“, Schriftgrößen, Farben, Beschriftungen, ausblendbare Angaben. Ältere Layouts
/// müssen unverändert bleiben.
/// </summary>
public class LayoutOptionsTests
{
    /// <summary>Layout, wie es Version 0.8 gespeichert hat (alle damaligen Eigenschaften).</summary>
    private const string Layout08 = """
        {
          "SenderLine": { "X": 25, "Y": 50, "Width": 85 },
          "Address": { "X": 25, "Y": 56, "Width": 85 },
          "Info": { "X": 120, "Y": 45, "Width": 70 },
          "Body": { "X": 25, "Y": 103, "Width": 165 },
          "BodyBottom": 262,
          "FontFamily": "Calibri",
          "FontSize": 10,
          "PrintSenderLine": false,
          "PrintSellerTaxId": true
        }
        """;

    private static RenderResult Render(Invoice inv, LayoutConfig layout, SenderCompany? sender = null) =>
        InvoicePdfRenderer.Render(new RenderRequest(inv, sender ?? Sender(), InvoiceCalculator.Calculate(inv), null, layout, Draft: false));

    private static Invoice Worst() => LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));

    // ------------------------------------------------------------------ ältere Layouts

    [Fact]
    public void Layout08_GetsDefaultsForAllNewOptions()
    {
        var l = LayoutConfig.FromJson(Layout08);
        var expected = LayoutConfig.Default with
        {
            Info = new Block(120, 45, 70), FontFamily = "Calibri", FontSize = 10, PrintSenderLine = false,
        };
        Assert.Equal(expected, l);
        Assert.Equal(LayoutKind.InfoBlock, l.Kind);
        Assert.Equal(8.5, l.EffectiveSmallFontSize);  // wie bisher: Grundschrift − 1,5
        Assert.Equal(15, l.EffectiveTitleFontSize);   // wie bisher: Grundschrift + 5
        Assert.Equal(10, l.EffectiveTotalFontSize);
        Assert.Empty(l.Validate());
        // dieselbe Seite wie mit einem gleichwertigen Layout aus dem Code
        Assert.Equal(Render(Worst(), expected).Extents, Render(Worst(), l).Extents);
    }

    [Fact]
    public void Normalize_FillsNewOptions_ButKeepsValues()
    {
        Assert.Null(LayoutConfig.Normalize(null));
        var normalized = LayoutConfig.Normalize(Layout08)!;
        Assert.Contains("\"Kind\": \"InfoBlock\"", normalized);
        Assert.Contains("\"Labels\"", normalized);
        Assert.Equal(LayoutConfig.FromJson(Layout08), LayoutConfig.FromJson(normalized));
        Assert.Equal(normalized, LayoutConfig.Normalize(normalized));
    }

    [Fact]
    public void Json_RoundTrip_WithAllOptions_AndNullLabels()
    {
        var t = LayoutConfig.ReferenceLineTemplate with { Labels = LayoutConfig.ReferenceLineTemplate.Labels with { OrderNumber = "Ihr Job" } };
        Assert.Equal(t, LayoutConfig.FromJson(t.ToJson()));
        Assert.Contains("\"Kind\": \"ReferenceLine\"", t.ToJson());
        Assert.DoesNotContain("Effective", t.ToJson());          // berechnete Werte werden nicht gespeichert
        Assert.DoesNotContain("NameColumnWidth", t.ToJson());
        Assert.Equal(new LayoutLabels(), LayoutConfig.FromJson("""{ "Labels": null }""").Labels);
    }

    [Fact]
    public void FromJson_UnusableLayout_FallsBackToDefault_WithReason_AndNeverThrows()
    {
        string[] unusable =
        [
            "{ kaputt", "[1]",
            """{ "Kind": "NeuerAufbau" }""", """{ "Kind": 5 }""",        // z. B. von einer neueren Version gespeichert
            """{ "Body": null }""", """{ "FontFamily": null }""",
            """{ "LineSpacing": 0 }""", """{ "Info": { "X": 125, "Y": 50, "Width": 0 } }""",
        ];
        foreach (var json in unusable)
        {
            Assert.Equal(LayoutConfig.Default, LayoutConfig.FromJson(json, out var problem));
            Assert.False(string.IsNullOrWhiteSpace(problem), json);
            Assert.Equal(LayoutConfig.Default.ToJson(), LayoutConfig.Normalize(json));
        }
        LayoutConfig.FromJson(Layout08, out var none);
        Assert.Null(none);
        LayoutConfig.FromJson(null, out none);
        Assert.Null(none);
    }

    // ------------------------------------------------------------------ Prüfregeln

    [Fact]
    public void Validate_TemplateIsValid_BadOptionsReported()
    {
        Assert.Empty(LayoutConfig.ReferenceLineTemplate.Validate());
        var bad = LayoutConfig.Default with
        {
            SmallFontSize = 30, LineSpacing = 2, ValueIndent = 5, TitleColor = "rot", LineColor = "#12345", Currency = "$",
            Labels = new LayoutLabels { OrderNumber = " ", BuyerReference = "Zeile 1\nZeile 2", TaxLine = "MwSt.", NetTotal = new string('x', 61) },
        };
        var p = bad.Validate();
        Assert.Contains(p, x => x.StartsWith("Kleine Schrift"));
        Assert.Contains(p, x => x.StartsWith("Zeilenabstand"));
        Assert.Contains(p, x => x.StartsWith("Einzug"));
        Assert.Contains(p, x => x.StartsWith("Farbe des Titels"));
        Assert.Contains(p, x => x.StartsWith("Farbe der Linien"));
        Assert.Contains(p, x => x.Contains("Währungszeichen"));
        Assert.Contains(p, x => x.StartsWith("Beschriftung Bestellnummer: darf nicht leer"));
        Assert.Contains(p, x => x.StartsWith("Beschriftung Referenz: nur eine Zeile"));
        Assert.Contains(p, x => x.StartsWith("Beschriftung Steuerzeile: muss den Platzhalter"));
        Assert.Contains(p, x => x.StartsWith("Beschriftung Nettobetrag: höchstens"));
        // leere Spaltenüberschrift ist erlaubt
        Assert.Empty((LayoutConfig.Default with { Labels = new LayoutLabels { NameHeader = "", ContactPrefix = "" } }).Validate());
        // die kleine Schrift darf nicht größer sein als die Grundschrift (Spaltenbreiten richten sich nach dieser)
        Assert.Contains((LayoutConfig.Default with { SmallFontSize = 9.5 }).Validate(), x => x.StartsWith("Kleine Schrift: höchstens"));
        Assert.Empty((LayoutConfig.Default with { SmallFontSize = 9 }).Validate());
    }

    [Fact]
    public void Validate_ReferenceLine_NeedsRoomForNameColumn()
    {
        var narrow = LayoutConfig.ReferenceLineTemplate with { Body = new Block(25, 117, 125), FontSize = 12 };
        Assert.Contains(narrow.Validate(), x => x.Contains("Spalte Bezeichnung"));
        // der bisherige Aufbau bleibt bei der Mindestbreite gültig
        Assert.Empty((LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Width = LayoutConfig.MinBodyWidth } }).Validate());
    }

    // ------------------------------------------------------------------ Bezugszeile

    [Fact]
    public void ReferenceLine_TypicalInvoices_FitWithoutWarnings()
    {
        foreach (var (name, inv) in All())
        {
            var r = Render(inv, LayoutConfig.ReferenceLineTemplate);
            Assert.True(r.Warnings.Count == 0, $"{name}: {string.Join("; ", r.Warnings)}");
        }
    }

    [Fact]
    public void ReferenceLine_WorstCase_HasNoOverlaps()
    {
        // 11 pt und großzügige Abstände: der ungünstigste Fall läuft über (Hinweis), überdeckt aber nichts
        var r = Render(Worst(), LayoutConfig.ReferenceLineTemplate);
        Assert.Empty(r.Overlaps);
        // im Informationsblock steht nur das Datum (eine Zeile)
        var l = LayoutConfig.ReferenceLineTemplate;
        Assert.InRange(r.Extents.InfoBottom - l.Info.Y, 4, 6);
    }

    [Fact]
    public void NumberInTitle_And_HiddenFields_ShortenInfoBlock()
    {
        var inv = Worst();
        var full = Render(inv, LayoutConfig.Default).Extents.InfoBottom;
        var withoutNumber = Render(inv, LayoutConfig.Default with { NumberInTitle = true }).Extents.InfoBottom;
        var withoutMore = Render(inv, LayoutConfig.Default with { NumberInTitle = true, ShowCustomerNumber = false, ShowDueDate = false })
            .Extents.InfoBottom;
        Assert.True(withoutNumber < full - 2, $"{full} → {withoutNumber}");
        Assert.True(withoutMore < withoutNumber - 4, $"{withoutNumber} → {withoutMore}");
    }

    [Fact]
    public void PaymentTermsAtBottom_LeaveFlowAndLowerTheLimit()
    {
        var inv = Invoice("RE-1", Line("x", 1, "STK", 1m)) with { PaymentTerms = "Zahlungsziel: 30 Tage", FreeText = null };
        var flowing = Render(inv, LayoutConfig.Default);
        var anchored = Render(inv, LayoutConfig.Default with { PaymentTermsAtBottom = true });
        Assert.True(anchored.Extents.ContentBottom < flowing.Extents.ContentBottom - 3);
        Assert.Empty(anchored.Warnings);

        // der fließende Inhalt muss über den Zahlungsbedingungen enden
        var longText = string.Join("\n", Enumerable.Repeat("Langer Freitext.", 60));
        var full = Render(inv with { FreeText = longText }, LayoutConfig.Default with { PaymentTermsAtBottom = true });
        Assert.True(full.Overflow);
        Assert.Contains("(25", full.OverflowMessage);  // Grenze über 262 mm (Höhe der Zahlungsbedingungen + Abstand)
    }

    // ------------------------------------------------------------------ Spalte USt, Beschriftungen, Formate

    [Fact]
    public void TaxColumn_HiddenOnlyForUniformRates()
    {
        var hidden = LayoutConfig.Default with { ShowTaxColumn = false };
        var uniform = Invoice("RE-1", Line("a", 1, "STK", 1m), Line("b", 2, "STK", 3m));
        var mixed = Invoice("RE-2", Line("a", 1, "STK", 1m), Line("b", 1, "STK", 1m, 7));
        var exempt = Invoice("RE-3", Line("a", 1, "STK", 1m), Line("b", 1, "STK", 1m, cat: TaxCategory.E));
        Assert.False(InvoicePdfRenderer.ShowsTaxColumn(hidden, uniform));
        Assert.True(InvoicePdfRenderer.ShowsTaxColumn(hidden, mixed));
        Assert.True(InvoicePdfRenderer.ShowsTaxColumn(hidden, exempt));
        Assert.True(InvoicePdfRenderer.ShowsTaxColumn(LayoutConfig.Default, uniform));
    }

    private static string FinalLabel(Invoice inv, LayoutLabels labels)
    {
        var calc = InvoiceCalculator.Calculate(inv);
        var final = TotalsBlock.Lines(inv, calc).Single(t => t.Kind == TotalLineKind.Final);
        return InvoicePdfRenderer.TotalLabel(final, inv, calc, labels);
    }

    [Fact]
    public void GrandTotalLabel_OnlyForInvoicesWithOneRateAndNoRounding()
    {
        var labels = new LayoutLabels { GrandTotal = "Rechnungsbetrag inkl. {Satz} % ges. MwSt." };
        var single = Invoice("RE-1", Line("a", 57.556m, "TSD", 239.20m));
        Assert.Equal(0m, InvoiceCalculator.Calculate(single).RoundingAmount);
        Assert.Equal("Rechnungsbetrag inkl. 19 % ges. MwSt.", FinalLabel(single, labels));
        Assert.Equal("Rechnungsbetrag inkl. 7 % ges. MwSt.", FinalLabel(Invoice("RE-1", Line("a", 1, "STK", 10m, 7)), labels));
        Assert.Equal("Rechnungsbetrag inkl. 19 % ges. MwSt.", FinalLabel(single with { PriceMode = PriceMode.Net }, labels));

        Assert.Equal("Gesamtbetrag", FinalLabel(Invoice("RE-2", Line("a", 1, "STK", 10m), Line("b", 1, "STK", 10m, 7)), labels));
        Assert.Equal("Gesamtbetrag", FinalLabel(Invoice("RE-3", Line("a", 1, "STK", 10m, cat: TaxCategory.E)), labels));
        Assert.Equal("Stornobetrag", FinalLabel(single with { Kind = InvoiceKind.Correction, IsCancellation = true }, labels));
        Assert.Equal("Korrekturbetrag", FinalLabel(single with { Kind = InvoiceKind.Correction }, labels));
        var rounding = Invoice("RE-4", Line("Kleinteil", 1, "STK", 1.22m), Line("Buch", 1, "STK", 1.22m, 7));
        Assert.Equal("Zahlbetrag", FinalLabel(rounding, labels));
    }

    [Fact]
    public void TaxAndNetLabels_AreReplaced()
    {
        var inv = Invoice("RE-1", Line("a", 1, "STK", 119m));
        var calc = InvoiceCalculator.Calculate(inv);
        var labels = new LayoutLabels { TaxLine = "MwSt. {Satz}%", NetTotal = "Nettobetrag EUR" };
        var lines = TotalsBlock.Lines(inv, calc).Select(t => InvoicePdfRenderer.TotalLabel(t, inv, calc, labels)).ToList();
        Assert.Equal(["Gesamtbetrag", "MwSt. 19%", "Nettobetrag EUR"], lines);
        Assert.Equal(["Gesamtbetrag", "darin enthalten 19 % USt", "Nettobetrag"],
            TotalsBlock.Lines(inv, calc).Select(t => InvoicePdfRenderer.TotalLabel(t, inv, calc, new LayoutLabels())));
    }

    [Fact]
    public void Formats_QuantityInPieces_LongDate_Currency()
    {
        var pieces = LayoutConfig.Default with { QuantityInPieces = true };
        Assert.Equal("57.556", InvoicePdfRenderer.QuantityText(Line("x", 57.556m, "TSD", 1m), pieces));
        Assert.Equal("3 Std", InvoicePdfRenderer.QuantityText(Line("x", 3, "STD", 1m), pieces));
        Assert.Equal("57,556 Tsd. Stk", InvoicePdfRenderer.QuantityText(Line("x", 57.556m, "TSD", 1m), LayoutConfig.Default));

        Assert.Equal("10. Januar 2025", InvoicePdfRenderer.InvoiceDate(new DateOnly(2025, 1, 10), LayoutConfig.Default with { LongDate = true }));
        Assert.Equal("10.01.2025", InvoicePdfRenderer.InvoiceDate(new DateOnly(2025, 1, 10), LayoutConfig.Default));
        Assert.Equal("13.767,40 EUR", InvoicePdfRenderer.Euro(13767.4m, LayoutConfig.Default with { Currency = "EUR" }));
        Assert.Equal("13.767,40 €", InvoicePdfRenderer.Euro(13767.4m, LayoutConfig.Default));
    }

    [Fact]
    public void Styles_RenderWithoutErrors()
    {
        // Farben, Großbuchstaben, Schriftgrößen und Korrektur mit Nummer im Titel – Seite entsteht, keine Überlappung
        var l = LayoutConfig.Default with
        {
            TitleColor = "#C00000", TitleUppercase = true, NumberInTitle = true, LineColor = "#000000", SmallFontSize = 7,
            TitleFontSize = 16, TotalFontSize = 12, TotalBold = true, SmallTotalDetails = true, LineSpacing = 1.2,
        };
        var inv = Invoice("RK-2026-0001", Line("a", 1, "STK", 10m)) with
        {
            Kind = InvoiceKind.Correction, CorrectedInvoiceNumber = "RE-1", CorrectedInvoiceDate = new DateOnly(2026, 11, 1),
        };
        Assert.Empty(Render(inv, l).Warnings);
        Assert.Empty(Render(inv, LayoutConfig.ReferenceLineTemplate).Warnings);
    }
}
