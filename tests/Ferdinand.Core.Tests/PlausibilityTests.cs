using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

/// <summary>Plausibilitätsprüfung: Hinweise (nicht blockierend) und Lieferanschrift.</summary>
public class PlausibilityTests
{
    private static readonly DateOnly Today = new(2026, 11, 22);

    private static IReadOnlyList<ValidationIssue> Validate(Invoice i, DateOnly? today = null) =>
        InvoiceValidator.Validate(i, Sender(), today);

    private static ValidationIssue SingleWarning(IReadOnlyList<ValidationIssue> issues, string field)
    {
        Assert.DoesNotContain(issues, i => i.IsError);
        var warning = Assert.Single(issues);
        Assert.True(warning.IsWarning);
        Assert.Equal(field, warning.Field);
        return warning;
    }

    // ------------------------------------------------------------------ Hinweise

    [Theory]
    [InlineData(31)]
    [InlineData(70)]
    [InlineData(99.99)]
    public void TaxRateAbove30_IsWarning(decimal rate) =>
        Assert.Contains("ungewöhnlich", SingleWarning(Validate(Invoice(Line(1, 100m, rate))), "Lines[0].TaxRate").Message);

    [Theory]
    [InlineData(30)]
    [InlineData(19)]
    [InlineData(7)]
    [InlineData(0.5)]
    public void UsualTaxRate_HasNoWarning(decimal rate) => Assert.Empty(Validate(Invoice(Line(1, 100m, rate))));

    [Fact]
    public void TaxRate100_StaysError() =>
        Assert.Contains(Validate(Invoice(Line(1, 100m, 100m))), i => i.Field == "Lines[0].TaxRate" && i.IsError);

    [Fact]
    public void DueDateBeforeInvoiceDate_IsWarning()
    {
        var inv = Invoice();
        SingleWarning(Validate(inv with { DueDate = inv.InvoiceDate.AddDays(-1) }), "DueDate");
        Assert.Empty(Validate(inv with { DueDate = inv.InvoiceDate }));
    }

    [Fact]
    public void InvoiceDate_FarInPastOrFuture_IsWarning_OnlyWithReferenceDate()
    {
        var inv = Invoice();
        Assert.Empty(Validate(inv with { InvoiceDate = Today.AddYears(-1) }, Today));
        Assert.Empty(Validate(inv with { InvoiceDate = Today.AddDays(30) }, Today));
        SingleWarning(Validate(inv with { InvoiceDate = Today.AddYears(-1).AddDays(-1) }, Today), "InvoiceDate");
        SingleWarning(Validate(inv with { InvoiceDate = Today.AddDays(31) }, Today), "InvoiceDate");
        Assert.Empty(Validate(inv with { InvoiceDate = Today.AddYears(-5) })); // ohne Bezugsdatum keine Prüfung
    }

    [Fact]
    public void Warning_DoesNotHideZeroTotalError()
    {
        var issues = Validate(Invoice(Line(1, 0m, 70m)));
        Assert.Contains(issues, i => i.IsError && i.Field == "Lines");
        Assert.Contains(issues, i => i.IsWarning && i.Field == "Lines[0].TaxRate");
    }

    // ------------------------------------------------------------------ Lieferanschrift

    [Fact]
    public void DeliveryAddress_IsValidatedLikeRecipient()
    {
        var issues = Validate(Invoice() with { DeliveryAddress = new Address { CountryCode = "UK" } });
        foreach (var field in new[] { "Name", "Street", "Postcode", "City", "CountryCode" })
            Assert.Contains(issues, i => i.IsError && i.Field == $"DeliveryAddress.{field}");
        Assert.Contains(issues, i => i.Message.Contains("„GB“"));
        Assert.Single(issues, i => i.Field == "DeliveryAddress.CountryCode");

        var inv = Invoice();
        Assert.Empty(Validate(inv with { DeliveryAddress = inv.Recipient.Address with { Name = "Lager", Street = "Hof 1" } }));
    }
}
