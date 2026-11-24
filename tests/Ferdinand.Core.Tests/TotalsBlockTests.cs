using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;

namespace Ferdinand.Core.Tests;

/// <summary>Summenblock: gleiche Zeilen für PDF und Rechnungsmaske.</summary>
public sealed class TotalsBlockTests
{
    private static IReadOnlyList<TotalLine> Lines(Invoice invoice) => TotalsBlock.Lines(invoice, InvoiceCalculator.Calculate(invoice));

    [Fact]
    public void Gross_WithoutRounding_TotalFirst_ThenContainedTax_ThenNet()
    {
        var lines = Lines(TestData.Invoice(TestData.Line(1, 119m), TestData.Line(1, 107m, rate: 7m)));
        Assert.Equal(["Gesamtbetrag", "darin enthalten 19 % USt", "darin enthalten 7 % USt", "Nettobetrag"], lines.Select(l => l.Label));
        Assert.Equal([226m, 19m, 7m, 200m], lines.Select(l => l.Amount));
        Assert.True(lines[0].Bold);
        Assert.DoesNotContain(lines, l => l.LineAbove);
    }

    [Fact]
    public void Gross_WithRounding_BuildsUpFromNet_ToPayable()
    {
        var lines = Lines(TestData.Invoice(TestData.Line(1, 1.22m)));
        Assert.Equal(["Nettobetrag", "zzgl. 19 % USt", "Summe", "Rundungsdifferenz", "Zahlbetrag"], lines.Select(l => l.Label));
        Assert.Equal([1.03m, 0.20m, 1.23m, -0.01m, 1.22m], lines.Select(l => l.Amount));
        Assert.Equal([false, false, true, false, true], lines.Select(l => l.LineAbove));
        Assert.True(lines[^1].Bold);
    }

    [Fact]
    public void Net_NetFirst_ThenAddedTax_ThenTotal()
    {
        var lines = Lines(TestData.Invoice(TestData.Line(1, 100m)) with { PriceMode = PriceMode.Net });
        Assert.Equal(["Nettobetrag", "zzgl. 19 % USt", "Gesamtbetrag"], lines.Select(l => l.Label));
        Assert.Equal([100m, 19m, 119m], lines.Select(l => l.Amount));
        Assert.True(lines[^1] is { Bold: true, LineAbove: true });
    }

    [Fact]
    public void TaxFreeOnly_HasNoTaxLines_AndNoLineAbove()
    {
        var invoice = TestData.Invoice(TestData.Line(1, 50m, cat: TaxCategory.E)) with { PriceMode = PriceMode.Net };
        var line = Assert.Single(Lines(invoice));
        Assert.Equal(("Gesamtbetrag", 50m, false), (line.Label, line.Amount, line.LineAbove));
    }

    [Fact]
    public void Cancellation_NamesTheTotal_Stornobetrag()
    {
        var invoice = TestData.Invoice() with { Kind = InvoiceKind.Correction, IsCancellation = true };
        Assert.Equal("Stornobetrag", Lines(invoice)[0].Label);
    }
}
