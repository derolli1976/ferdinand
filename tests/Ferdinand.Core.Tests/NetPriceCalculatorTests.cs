using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

/// <summary>Rechnen mit Nettoeinzelpreisen.</summary>
public class NetPriceCalculatorTests
{
    private static decimal D(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static InvoiceCalculation Net(params InvoiceLine[] lines) => InvoiceCalculator.Calculate(lines, PriceMode.Net);

    [Theory]
    // net, rate, tax, total
    [InlineData("1.03", "19", "0.20", "1.23")]
    [InlineData("0.03", "19", "0.01", "0.04")]
    [InlineData("100.00", "19", "19.00", "119.00")]
    [InlineData("100.00", "7", "7.00", "107.00")]
    [InlineData("262.61", "19", "49.90", "312.51")]
    public void SingleGroup_TaxIsAddedToNet(string net, string rate, string tax, string total)
    {
        var calc = Net(Line(1, D(net), D(rate)));

        Assert.Equal(PriceMode.Net, calc.PriceMode);
        Assert.Equal(D(net), calc.NetTotal);
        Assert.Equal(D(tax), calc.TaxTotal);
        Assert.Equal(D(total), calc.GrandTotal);
        Assert.Equal(D(total), calc.DuePayable);
        Assert.Equal(D(total), calc.GrossTotal);
        Assert.Equal(0m, calc.RoundingAmount);
        Assert.Equal(D(net), calc.Lines[0].Amount);
        Assert.Equal(D(net), calc.Lines[0].Net);
    }

    [Fact]
    public void MixedRates_TaxPerGroupOnGroupNet()
    {
        var calc = Net(
            Line(25, 10.50m, 19, "TSD"),   // 262,50
            Line(3, 23.36m, 7),            //  70,08
            Line(2.5m, 75m, 19, "STD"));   // 187,50

        Assert.Equal([262.50m, 70.08m, 187.50m], calc.Lines.Select(l => l.Amount));
        Assert.Equal(calc.Lines.Select(l => l.Amount), calc.Lines.Select(l => l.Net));
        Assert.Collection(calc.TaxBreakdowns,
            b => { Assert.Equal(19m, b.Rate); Assert.Equal(450.00m, b.Net); Assert.Equal(85.50m, b.Tax); Assert.Equal(535.50m, b.Gross); },
            b => { Assert.Equal(7m, b.Rate); Assert.Equal(70.08m, b.Net); Assert.Equal(4.91m, b.Tax); Assert.Equal(74.99m, b.Gross); });
        Assert.Equal(520.08m, calc.NetTotal);
        Assert.Equal(90.41m, calc.TaxTotal);
        Assert.Equal(610.49m, calc.DuePayable);
        Assert.Equal(0m, calc.RoundingAmount);
    }

    [Fact]
    public void ExemptGroup_NetEqualsTotal()
    {
        var calc = Net(Line(2, 10.50m, unit: "TSD"), Line(1, 300m, cat: TaxCategory.E));

        Assert.Equal(321.00m, calc.NetTotal);
        Assert.Equal(3.99m, calc.TaxTotal);
        Assert.Equal(324.99m, calc.DuePayable);
        var exempt = calc.TaxBreakdowns.Single(b => b.Category == TaxCategory.E);
        Assert.Equal(0m, exempt.Tax);
        Assert.Equal(300m, exempt.Gross);
    }

    [Fact]
    public void LineAmount_IsRoundedPerLine()
    {
        // 2,5 × 89,25 = 223,125 → kaufmännisch 223,13 (wie bei Bruttopreisen)
        var calc = Net(Line(2.5m, 89.25m, unit: "STD"));
        Assert.Equal(223.13m, calc.Lines[0].Amount);
        Assert.Equal(42.39m, calc.TaxTotal);
    }

    [Fact]
    public void SameLines_GrossModeDiffersFromNetMode()
    {
        InvoiceLine[] lines = [Line(1, 119m)];
        Assert.Equal(119m, InvoiceCalculator.Calculate(lines, PriceMode.Gross).DuePayable);
        Assert.Equal(141.61m, InvoiceCalculator.Calculate(lines, PriceMode.Net).DuePayable);
        Assert.Equal(141.61m, InvoiceCalculator.Calculate(Invoice(lines) with { PriceMode = PriceMode.Net }).DuePayable);
    }

    /// <summary>
    /// Der erfasste Nettopreis steht unverändert im XML (BT-146), wie im PDF – auch wenn Menge × Preis gerundet wird und
    /// ein aus dem Positionsnetto zurückgerechneter Preis ebenfalls aufginge (57,556 Tsd. à 12,35 € → 12,3501).
    /// </summary>
    [Theory]
    [InlineData("57.556", "12.35", "TSD", "710.82", "1000")]
    [InlineData("3", "33.335", "STD", "100.01", "1")]
    [InlineData("2.345", "8.39", "KG", "19.67", "1")]
    public void EnteredPrice_IsThePriceInTheXml(string quantity, string price, string unit, string net, string basis)
    {
        var line = Net(Line(D(quantity), D(price), unit: unit)).Lines[0];

        Assert.Equal(D(net), line.Net);
        Assert.Equal(D(price), line.NetPrice);
        Assert.Equal(D(basis), line.BasisQuantity);
        Assert.Equal(line.Net, Money.Round2(line.NetPrice * line.BilledQuantity / line.BasisQuantity));
    }

    /// <summary>Die Prüfregeln von EN 16931 gelten ohne Rundungsbetrag (BR-CO-10, BR-CO-14/17, BR-CO-15/16).</summary>
    [Fact]
    public void Sweep_EnRulesHoldWithoutRounding()
    {
        decimal[] quantities = [1, 2, 3, 7, 13, 250, 0.25m, 1.333m, 2.5m, 17.0625m];
        for (int p = 1; p <= 5_000; p += 41)
        foreach (var q in quantities)
        foreach (var unit in new[] { "STK", "TSD", "KG" })
        {
            var calc = Net(Line(q, p / 1000m, 19, unit), Line(q, p / 100m, 7, unit));

            Assert.Equal(calc.Lines.Sum(l => l.Net), calc.NetTotal);                    // BR-CO-10
            foreach (var b in calc.TaxBreakdowns)
                Assert.Equal(Money.Round2(b.Net * b.Rate / 100m), b.Tax);              // BR-CO-17
            Assert.Equal(calc.NetTotal + calc.TaxTotal, calc.GrandTotal);            // BR-CO-15
            Assert.Equal(calc.GrandTotal, calc.DuePayable);                          // BR-CO-16 ohne Rundung
            Assert.Equal(0m, calc.RoundingAmount);
            foreach (var l in calc.Lines)
            {
                Assert.True(Money.DecimalPlaces(l.NetPrice) <= InvoiceCalculator.PriceDecimals);
                Assert.Equal(l.Net, Money.Round2(l.NetPrice * l.BilledQuantity / l.BasisQuantity));
            }
        }
    }
}
