using Ferdinand.Core.Model;

namespace Ferdinand.Core.Tests;

/// <summary>Vorschlag einer neuen Rechnungsnummer: Ziffern am Ende hochzählen, bis die Nummer frei ist.</summary>
public class InvoiceNumbersTests
{
    [Theory]
    [InlineData("RE-2026-041", "RE-2026-042")]
    [InlineData("RE-2026-099", "RE-2026-100")]  // Breite und führende Nullen bleiben
    [InlineData("RE-999", "RE-1000")]           // Übertrag über alle Stellen verlängert
    [InlineData("0009", "0010")]
    [InlineData("9", "10")]
    [InlineData("41", "42")]
    [InlineData("  RE 7  ", "RE 8")]            // Leerraum außen zählt nicht
    [InlineData("A1B2", "A1B3")]                // nur die Ziffern am Ende
    [InlineData("R-99999999999999999999999999999", "R-100000000000000000000000000000")] // kein Zahlenüberlauf
    public void Increment_CountsTrailingDigits(string number, string expected) =>
        Assert.Equal(expected, InvoiceNumbers.Increment(number));

    [Theory]
    [InlineData("RE-A")]
    [InlineData("2026/41-")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Increment_WithoutTrailingDigits_IsNull(string? number) =>
        Assert.Null(InvoiceNumbers.Increment(number));

    [Fact]
    public void Suggest_SkipsTakenNumbers()
    {
        string[] taken = ["RE-2026-041", "RE-2026-042", "RE-2026-043"];
        Assert.Equal("RE-2026-044", InvoiceNumbers.Suggest("RE-2026-041", taken.Contains));
        Assert.Equal("RE-2026-042", InvoiceNumbers.Suggest("RE-2026-041", _ => false));
    }

    [Fact]
    public void Suggest_WithoutDigitsOrEndless_IsNull()
    {
        Assert.Null(InvoiceNumbers.Suggest("RE-A", _ => false));
        var calls = 0;
        Assert.Null(InvoiceNumbers.Suggest("RE-1", _ => { calls++; return true; }));
        Assert.Equal(InvoiceNumbers.MaxTries, calls);
    }
}
