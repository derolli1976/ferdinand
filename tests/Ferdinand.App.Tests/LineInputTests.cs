using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;

namespace Ferdinand.App.Tests;

/// <summary>Eingabe einer Position: deutsche Zahlen, Tausenderpunkte, Punkt statt Komma, Steuerkategorie.</summary>
public sealed class LineInputTests
{
    [Theory]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("12,50 €", 12.50)]
    [InlineData("0,0279", 0.0279)]
    [InlineData("25", 25)]
    public void Line_ParsesGermanNumbers(string input, double expected)
    {
        var line = new LineViewModel(1) { Name = "x", Quantity = "1", Price = input };
        var errors = new List<string>();
        var model = line.ToModel(errors);
        Assert.Empty(errors);
        Assert.Equal((decimal)expected, model!.UnitPrice);
    }

    [Theory]
    [InlineData("1.234", 1234)]
    [InlineData("1.234.567,89", 1234567.89)]
    [InlineData("-1.000,5", -1000.5)]
    [InlineData("1.234 €", 1234)]
    public void Line_ThousandsDots_AreAccepted(string input, double expected)
    {
        var errors = new List<string>();
        var model = new LineViewModel(1) { Name = "x", Quantity = "1", Price = input }.ToModel(errors);
        Assert.Empty(errors);
        Assert.Equal((decimal)expected, model!.UnitPrice);
    }

    [Theory]
    [InlineData("9.99")]
    [InlineData("7.0")]
    [InlineData("1.5")]
    [InlineData("1.23,4")]
    [InlineData("12.345.6")]
    public void Line_DotAsDecimalSeparator_IsRejected_WithHint(string input)
    {
        var errors = new List<string>();
        new LineViewModel(1) { Name = "x", Quantity = "1", Price = input, TaxRate = input }.ToModel(errors);
        Assert.Contains(errors, e => e.StartsWith("Position 1: Einzelpreis") && e.Contains(De.CommaHint));
        Assert.Contains(errors, e => e.StartsWith("Position 1: Steuersatz") && e.Contains(De.CommaHint));
    }

    [Fact]
    public void Line_InvalidNumber_IsReported()
    {
        var errors = new List<string>();
        new LineViewModel(2) { Name = "x", Quantity = "abc", Price = "1" }.ToModel(errors);
        Assert.Contains(errors, e => e.StartsWith("Position 2: Menge"));
    }

    [Fact]
    public void Line_InvalidNumber_WithoutDot_HasNoCommaHint()
    {
        var errors = new List<string>();
        new LineViewModel(1) { Name = "x", Quantity = "abc", Price = "1" }.ToModel(errors);
        Assert.Equal(["Position 1: Menge ist keine gültige Zahl."], errors);
    }

    [Fact]
    public void Line_Empty_IsIgnored() => Assert.Null(new LineViewModel(1).ToModel([]));

    [Fact]
    public void Line_TaxCategoryChange_SetsRateAndDefaultReason_ButKeepsOwnText()
    {
        var line = new LineViewModel(1) { TaxRate = "7" };
        line.TaxCategory = TaxCategory.AE;
        Assert.Equal("0", line.TaxRate);
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.AE), line.ExemptionReason);
        Assert.False(line.IsTaxable);

        line.TaxCategory = TaxCategory.K; // Vorbelegung folgt
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.K), line.ExemptionReason);

        line.ExemptionReason = "Eigener Text";
        line.TaxCategory = TaxCategory.E; // eigener Text bleibt
        Assert.Equal("Eigener Text", line.ExemptionReason);

        line.TaxCategory = TaxCategory.S;
        Assert.Equal("19", line.TaxRate);
    }
}
