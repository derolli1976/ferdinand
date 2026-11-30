using Ferdinand.Core.Model;

namespace Ferdinand.Core.Tests;

public class NumberSuggestionTests
{
    [Theory]
    [InlineData("AN-2026-0041", "AN-2026-0042")]
    [InlineData("AN-2026-0099", "AN-2026-0100")]
    [InlineData("A-99", "A-100")]
    [InlineData("9999", "10000")]
    [InlineData("2026-17/B", "2026-18/B")]
    [InlineData(" 7 ", "8")]
    [InlineData("AN-99999999999999999999999", "AN-100000000000000000000000")]
    public void Next_IncrementsLastDigitGroup_KeepingItsWidth(string last, string expected) =>
        Assert.Equal(expected, NumberSuggestion.Next(last));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("ANGEBOT")]
    public void Next_WithoutDigits_HasNoSuggestion(string? last) => Assert.Null(NumberSuggestion.Next(last));
}
