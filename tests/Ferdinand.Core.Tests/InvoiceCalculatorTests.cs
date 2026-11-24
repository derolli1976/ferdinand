using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

public class InvoiceCalculatorTests
{
    // ---- Feste Fälle, deren Beträge mit dem Mustang-Validator gegengeprüft wurden ----

    [Theory]
    // gross, rate, net, tax, rounding
    [InlineData("1.22", "19", "1.03", "0.20", "-0.01")]
    [InlineData("0.03", "19", "0.03", "0.01", "-0.01")]
    [InlineData("312.50", "19", "262.61", "49.90", "-0.01")]
    [InlineData("119.00", "19", "100.00", "19.00", "0")]
    [InlineData("107.00", "7", "100.00", "7.00", "0")]
    public void SingleGroup_KnownValues(string gross, string rate, string net, string tax, string rounding)
    {
        var calc = InvoiceCalculator.Calculate([Line(1, D(gross), D(rate))]);

        Assert.Equal(D(net), calc.NetTotal);
        Assert.Equal(D(tax), calc.TaxTotal);
        Assert.Equal(D(rounding), calc.RoundingAmount);
        Assert.Equal(D(gross), calc.DuePayable);
        Assert.Equal(calc.NetTotal + calc.TaxTotal, calc.GrandTotal);
    }

    [Fact]
    public void Mixed19And7_WithThousandUnit_MatchesKnownTotals()
    {
        var calc = InvoiceCalculator.Calculate([
            Line(25, 12.50m, 19, "TSD", name: "Etiketten"),
            Line(3, 24.99m, 7, name: "Fachbuch"),
            Line(2.5m, 89.25m, 19, "STD", name: "Montage"),
        ]);

        Assert.Equal(610.60m, calc.GrossTotal);
        Assert.Equal(520.18m, calc.NetTotal);
        Assert.Equal(90.42m, calc.TaxTotal);
        Assert.Equal(0m, calc.RoundingAmount);

        Assert.Collection(calc.TaxBreakdowns,
            b => { Assert.Equal(19m, b.Rate); Assert.Equal(450.11m, b.Net); Assert.Equal(85.52m, b.Tax); },
            b => { Assert.Equal(7m, b.Rate); Assert.Equal(70.07m, b.Net); Assert.Equal(4.90m, b.Tax); });

        var etiketten = calc.Lines[0];
        Assert.Equal(312.50m, etiketten.Amount);
        Assert.Equal(25000m, etiketten.BilledQuantity);
        Assert.Equal(1000m, etiketten.BasisQuantity);
        Assert.Equal("H87", etiketten.UneceCode);
        Assert.Equal(223.13m, calc.Lines[2].Amount); // 2,5 × 89,25 = 223,125 → kaufmännisch 223,13
    }

    [Theory]
    [InlineData(TaxCategory.E)]
    [InlineData(TaxCategory.AE)]
    [InlineData(TaxCategory.K)]
    [InlineData(TaxCategory.G)]
    [InlineData(TaxCategory.O)]
    public void ZeroRateCategories_NetEqualsGross(TaxCategory cat)
    {
        var calc = InvoiceCalculator.Calculate([Line(10, 9.90m, cat: cat, unit: "TSD")]);

        Assert.Equal(99.00m, calc.NetTotal);
        Assert.Equal(0m, calc.TaxTotal);
        Assert.Equal(0m, calc.RoundingAmount);
        var b = Assert.Single(calc.TaxBreakdowns);
        Assert.Equal(cat, b.Category);
        Assert.Equal(0m, b.Rate);
        Assert.False(string.IsNullOrWhiteSpace(b.ExemptionReason));
    }

    [Fact]
    public void LinesWithSameRate_FormOneGroup_AndLineNetsSumToGroupNet()
    {
        var calc = InvoiceCalculator.Calculate([Line(1, 0.10m), Line(1, 0.10m), Line(1, 0.10m)]);

        var b = Assert.Single(calc.TaxBreakdowns);
        Assert.Equal(0.30m, b.Gross);
        Assert.Equal(b.Net, calc.Lines.Sum(l => l.Net));
    }

    // ---- Eigenschaften über viele Beträge ----

    [Theory]
    [InlineData(19)]
    [InlineData(7)]
    public void Sweep_AllCentAmountsUpTo100_InvariantsHold(int rate)
    {
        for (int cents = 1; cents <= 10_000; cents++)
        {
            var gross = cents / 100m;
            var calc = InvoiceCalculator.Calculate([Line(1, gross, rate)]);
            var b = calc.TaxBreakdowns[0];

            Assert.Equal(gross, calc.DuePayable);
            Assert.Equal(InvoiceCalculator.TaxOf(b.Net, rate), b.Tax);                // BR-CO-17
            Assert.True(Math.Abs(calc.RoundingAmount) <= 0.01m, $"gross {gross}: rounding {calc.RoundingAmount}");
            Assert.Equal(calc.NetTotal, calc.Lines.Sum(l => l.Net));                    // BR-CO-10

            // Orakel: Gibt es irgendein Netto (±5 Cent), das exakt aufgeht, muss der Rechner es finden.
            var exists = Enumerable.Range(-5, 11).Select(d => b.Net + d / 100m)
                .Any(n => n >= 0 && n + InvoiceCalculator.TaxOf(n, rate) == gross);
            Assert.Equal(exists, calc.RoundingAmount == 0m);
        }
    }

    [Fact]
    public void Sweep_Mixed19And7_RoundingAtMostOneCentPerGroup()
    {
        for (int a = 1; a <= 3_000; a += 7)
        for (int c = 1; c <= 3_000; c += 11)
        {
            var g19 = a / 100m; var g7 = c / 100m;
            var calc = InvoiceCalculator.Calculate([Line(1, g19, 19), Line(1, g7, 7)]);

            Assert.Equal(g19 + g7, calc.DuePayable);
            Assert.True(Math.Abs(calc.RoundingAmount) <= 0.02m);
            foreach (var b in calc.TaxBreakdowns)
                Assert.Equal(InvoiceCalculator.TaxOf(b.Net, b.Rate), b.Tax);
            Assert.Equal(calc.GrossTotal - calc.GrandTotal, calc.RoundingAmount);
        }
    }

    // ---- Preisbasis je Position (Kleinstpreise, Bruchmengen) ----

    [Fact]
    public void SmallPricesLargeQuantity_LineTotalReproducible()
    {
        // Fall aus der Analyse: 12 500 Stk à 0,0279 € brutto → 4-stelliger Nettopreis je Stück reicht nicht
        var calc = InvoiceCalculator.Calculate([Line(12_500, 0.0279m)]);
        var l = calc.Lines[0];

        Assert.Equal(293.07m, l.Net);
        AssertReproducible(l);
        Assert.True(l.BasisQuantity > 1m, "Basis muss erhöht werden");
    }

    [Theory]
    [InlineData("12500", "0.0279", "STK")]
    [InlineData("2.345", "9.99", "KG")]
    [InlineData("0.333", "1234.56", "KG")]
    [InlineData("1234.5678", "0.0001", "M")]
    [InlineData("7", "0.01", "STK")]
    [InlineData("99999", "0.0013", "STK")]
    [InlineData("3", "33.33", "STD")]
    [InlineData("0.5", "12.50", "TSD")]
    [InlineData("1", "0", "PAU")]
    public void LinePricing_AlwaysReproducible(string qty, string price, string unit)
    {
        foreach (var rate in new[] { 19m, 7m })
        {
            var calc = InvoiceCalculator.Calculate([Line(D(qty), D(price), rate, unit)]);
            AssertReproducible(calc.Lines[0]);
        }
    }

    [Fact]
    public void LinePricing_SweepManyCombinations()
    {
        decimal[] quantities = [1, 2, 3, 7, 13, 250, 999, 12_500, 0.25m, 1.333m, 2.5m, 17.0625m];
        for (int p = 1; p <= 5_000; p += 37)
        foreach (var q in quantities)
        foreach (var unit in new[] { "STK", "TSD", "KG" })
        {
            var calc = InvoiceCalculator.Calculate([Line(q, p / 1000m, 19, unit)]);
            AssertReproducible(calc.Lines[0]);
        }
    }

    [Fact]
    public void PriceFor_FallbackIsExact()
    {
        // Rückfallebene (Basis = Menge, Preis = Netto) greift erst bei absurden Mengen; per Validator ausgeschlossen
        const decimal billed = 123_456_789_012m;
        var (price, basis) = InvoiceCalculator.PriceFor(0.01m, billed, 1m);
        Assert.Equal(billed, basis);
        Assert.Equal(0.01m, price);
        Assert.Equal(0.01m, Money.Round2(price * billed / basis));
    }

    [Fact]
    public void ExemptLinesWithDifferentReasons_AreJoinedInOneBreakdown()
    {
        var calc = InvoiceCalculator.Calculate([
            Line(1, 100, cat: TaxCategory.E) with { ExemptionReason = "Steuerfrei gemäß § 4 Nr. 21 UStG" },
            Line(1, 50, cat: TaxCategory.E) with { ExemptionReason = "Steuerfrei gemäß § 4 Nr. 14 UStG" },
            Line(1, 10, cat: TaxCategory.E) with { ExemptionReason = " Steuerfrei gemäß § 4 Nr. 21 UStG " },
        ]);

        var b = Assert.Single(calc.TaxBreakdowns);
        Assert.Equal("Steuerfrei gemäß § 4 Nr. 21 UStG; Steuerfrei gemäß § 4 Nr. 14 UStG", b.ExemptionReason);
    }

    /// <summary>Prüft genau das, was ein Empfänger mit dem XML (Preis mit 4 Stellen) nachrechnet.</summary>
    private static void AssertReproducible(LineCalculation l)
    {
        Assert.True(Money.DecimalPlaces(l.NetPrice) <= InvoiceCalculator.PriceDecimals, $"price {l.NetPrice}");
        var emittedPrice = Money.Round(l.NetPrice, InvoiceCalculator.PriceDecimals);
        Assert.Equal(l.Net, Money.Round2(emittedPrice * l.BilledQuantity / l.BasisQuantity));
    }

    private static decimal D(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
}
