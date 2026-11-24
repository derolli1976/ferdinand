using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

/// <summary>Phase 5b – Soll: Hinweise (nicht blockierend), Lieferanschrift (B6), Ablagenamen (C1).</summary>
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

    // ------------------------------------------------------------------ B6 Lieferanschrift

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

    // ------------------------------------------------------------------ C1 Ablagenamen

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul", "_nul")]
    [InlineData("Com1", "_Com1")]
    [InlineData("LPT9", "_LPT9")]
    [InlineData("aux.2026", "_aux.2026")]
    [InlineData("PRN .x", "_PRN .x")]
    [InlineData("CON.", "_CON")]
    [InlineData("COM0", "COM0")]
    [InlineData("CONTOR", "CONTOR")]
    [InlineData("RE/2026:01", "RE_2026_01")]
    [InlineData("  . ", "_")]
    public void SafeName_HandlesReservedAndInvalidNames(string input, string expected) =>
        Assert.Equal(expected, ArchiveNames.SafeName(input));

    [Fact]
    public void SafeName_LimitsLength_WithoutTrailingDot()
    {
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength), ArchiveNames.SafeName(new string('A', 100)));
        var dotted = new string('A', ArchiveNames.MaxSegmentLength - 1) + ".B";
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 1), ArchiveNames.SafeName(dotted));
    }

    [Fact]
    public void SafeName_Shortening_NeverSplitsSurrogatePair()
    {
        // Emoji (zwei UTF-16-Einheiten) beginnt an Position 60 → fällt ganz weg statt halbiert zu werden
        var cut = ArchiveNames.SafeName(new string('A', ArchiveNames.MaxSegmentLength - 1) + "😀" + "Rest");
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 1), cut);
        Assert.DoesNotContain(cut, char.IsSurrogate);

        // passt das Emoji ganz hinein, bleibt es erhalten
        var kept = new string('A', ArchiveNames.MaxSegmentLength - 2) + "😀" + "Rest";
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 2) + "😀", ArchiveNames.SafeName(kept));
    }

    [Fact]
    public void SenderFolder_UsesShortName_OrCompanyName()
    {
        Assert.Equal("Etiketten", ArchiveNames.SenderFolder(Sender()));
        Assert.Equal("Muster Etiketten GmbH", ArchiveNames.SenderFolder(Sender() with { ShortName = " " }));
        Assert.True(SenderRules.MaxShortNameLength <= ArchiveNames.MaxSegmentLength);
    }
}
