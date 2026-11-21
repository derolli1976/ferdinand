using ERechnung.Core.Model;
using ERechnung.Core.Validation;
using static ERechnung.Core.Tests.TestData;

namespace ERechnung.Core.Tests;

public class InvoiceValidatorTests
{
    private static IReadOnlyList<ValidationIssue> Validate(Invoice i, SenderCompany? s = null) =>
        InvoiceValidator.Validate(i, s ?? Sender());

    private static void AssertIssue(IReadOnlyList<ValidationIssue> issues, string field) =>
        Assert.Contains(issues, x => x.Field == field);

    [Fact]
    public void ValidInvoice_HasNoIssues() => Assert.Empty(Validate(Invoice()));

    [Fact]
    public void AllZeroRateCategories_ValidWithDefaults()
    {
        foreach (var cat in new[] { TaxCategory.E, TaxCategory.AE, TaxCategory.O })
            Assert.Empty(Validate(Invoice(Line(1, 100m, cat: cat))));
    }

    [Fact]
    public void Export_RequiresNonEuDeliveryCountry()
    {
        var inv = Invoice(Line(5, 11m, cat: TaxCategory.G, unit: "TSD"));
        AssertIssue(Validate(inv), "DeliveryAddress.CountryCode"); // Empfänger in DE

        var ch = inv with { Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = "CH" } } };
        Assert.Empty(Validate(ch));
        AssertIssue(Validate(ch with { DeliveryAddress = ch.Recipient.Address with { CountryCode = "AT" } }), "DeliveryAddress.CountryCode");
    }

    [Fact]
    public void QuantityTooLarge() =>
        AssertIssue(Validate(Invoice(Line(1_000_000_000m, 1))), "Lines[0].Quantity");

    [Fact]
    public void MissingNumber() => AssertIssue(Validate(Invoice() with { Number = " " }), "Number");

    [Fact]
    public void MissingServiceDateAndPeriod() =>
        AssertIssue(Validate(Invoice() with { ServiceDate = null }), "ServiceDate");

    [Fact]
    public void ServicePeriod_EndBeforeStart() =>
        AssertIssue(Validate(Invoice() with
        {
            ServiceDate = null,
            ServicePeriodStart = new DateOnly(2026, 11, 10),
            ServicePeriodEnd = new DateOnly(2026, 11, 1),
        }), "ServicePeriodEnd");

    [Fact]
    public void ServicePeriod_Valid() =>
        Assert.Empty(Validate(Invoice() with
        {
            ServiceDate = null,
            ServicePeriodStart = new DateOnly(2026, 11, 1),
            ServicePeriodEnd = new DateOnly(2026, 11, 30),
        }));

    [Fact]
    public void MoreThanThreeLines() =>
        AssertIssue(Validate(Invoice(Line(1, 1), Line(1, 1), Line(1, 1), Line(1, 1))), "Lines");

    [Fact]
    public void NoLines() => AssertIssue(Validate(Invoice() with { Lines = [] }), "Lines");

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.23456")]
    public void InvalidQuantity(string qty) =>
        AssertIssue(Validate(Invoice(Line(decimal.Parse(qty, System.Globalization.CultureInfo.InvariantCulture), 10))), "Lines[0].Quantity");

    [Fact]
    public void PriceWithTooManyDecimals() =>
        AssertIssue(Validate(Invoice(Line(1, 0.00001m))), "Lines[0].GrossUnitPrice");

    [Fact]
    public void UnknownUnit() =>
        AssertIssue(Validate(Invoice(Line(1, 10, unit: "XYZ"))), "Lines[0].UnitKey");

    [Fact]
    public void StandardRateZero_IsInvalid() =>
        AssertIssue(Validate(Invoice(Line(1, 10, rate: 0))), "Lines[0].TaxRate");

    [Fact]
    public void ExemptWithoutReason_IsInvalid() =>
        AssertIssue(Validate(Invoice(Line(1, 10, cat: TaxCategory.E) with { ExemptionReason = "" })), "Lines[0].ExemptionReason");

    [Fact]
    public void ReverseCharge_RequiresBuyerVatId()
    {
        var inv = Invoice(Line(1, 1500, cat: TaxCategory.AE));
        AssertIssue(Validate(inv with { Recipient = inv.Recipient with { VatId = null } }), "Recipient.VatId");
    }

    [Fact]
    public void IntraCommunity_RequiresOtherEuDeliveryCountry()
    {
        var inv = Invoice(Line(10, 9.90m, cat: TaxCategory.K, unit: "TSD"));
        // Empfänger in DE → ungültig
        AssertIssue(Validate(inv), "DeliveryAddress.CountryCode");

        // Empfänger in AT → gültig
        var at = inv with { Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = "AT" }, VatId = "ATU12345678" } };
        Assert.Empty(Validate(at));

        // Lieferanschrift in CH (kein EU-Staat) → ungültig
        AssertIssue(Validate(at with { DeliveryAddress = at.Recipient.Address with { CountryCode = "CH" } }), "DeliveryAddress.CountryCode");
    }

    [Fact]
    public void IntraCommunity_RequiresSellerVatId()
    {
        var inv = Invoice(Line(1, 10, cat: TaxCategory.K));
        inv = inv with { Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = "AT" } } };
        AssertIssue(Validate(inv, Sender() with { VatId = null }), "Sender.VatId");
    }

    [Fact]
    public void NotTaxable_CannotBeMixed() =>
        AssertIssue(Validate(Invoice(Line(1, 10, cat: TaxCategory.O), Line(1, 10))), "Lines");

    [Fact]
    public void NotTaxable_RequiresCommercialRegister() =>
        AssertIssue(Validate(Invoice(Line(1, 10, cat: TaxCategory.O)), Sender() with { CommercialRegister = null }), "Sender.CommercialRegister");

    [Fact]
    public void Sender_RequiresVatIdOrTaxNumber() =>
        AssertIssue(Validate(Invoice(), Sender() with { VatId = null, TaxNumber = null }), "Sender.VatId");

    [Fact]
    public void Sender_TaxNumberOnly_NeedsCommercialRegister()
    {
        var s = Sender() with { VatId = null };
        Assert.Empty(Validate(Invoice(), s));
        AssertIssue(Validate(Invoice(), s with { CommercialRegister = null }), "Sender.CommercialRegister");
    }

    [Fact]
    public void Correction_RequiresReferencedInvoice()
    {
        var inv = Invoice() with { Kind = InvoiceKind.Correction };
        AssertIssue(Validate(inv), "CorrectedInvoiceNumber");
        Assert.Empty(Validate(inv with { CorrectedInvoiceNumber = "RE-2026-0001" }));
    }

    [Fact]
    public void RecipientAddressIncomplete()
    {
        var inv = Invoice();
        var issues = Validate(inv with { Recipient = inv.Recipient with { Address = new Address { CountryCode = "de" } } });
        AssertIssue(issues, "Recipient.Address.Name");
        AssertIssue(issues, "Recipient.Address.Street");
        AssertIssue(issues, "Recipient.Address.CountryCode");
    }

    [Theory]
    [InlineData("UK")]
    [InlineData("XX")]
    [InlineData("D")]
    public void UnknownCountryCode_IsInvalid(string code)
    {
        var inv = Invoice();
        var issues = Validate(inv with { Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = code } } });
        AssertIssue(issues, "Recipient.Address.CountryCode");
        if (code == "UK") Assert.Contains(issues, i => i.Message.Contains("GB"));
    }

    [Fact]
    public void DeliveryAddress_UnknownCountry_IsInvalid() =>
        AssertIssue(Validate(Invoice() with { DeliveryAddress = new Address { Name = "x", CountryCode = "UK" } }), "DeliveryAddress.CountryCode");

    [Fact]
    public void ZeroTotal_IsInvalid() => AssertIssue(Validate(Invoice(Line(1, 0))), "Lines");

    [Theory]
    [InlineData("DE02 1203 0000 0000 2020 51", true)]
    [InlineData("DE89370400440532013000", true)]
    [InlineData("AT611904300234573201", true)]
    [InlineData("DE02 1203 0000 0000 2020 52", false)]
    [InlineData("", false)]
    [InlineData("XX", false)]
    public void Iban(string iban, bool valid) => Assert.Equal(valid, InvoiceValidator.IsValidIban(iban));
}
