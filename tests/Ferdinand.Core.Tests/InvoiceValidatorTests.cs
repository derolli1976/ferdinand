using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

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
    public void ServiceDateAndPeriodTogether_IsAnError() =>
        AssertIssue(Validate(Invoice() with
        {
            ServicePeriodStart = new DateOnly(2026, 11, 1),
            ServicePeriodEnd = new DateOnly(2026, 11, 30),
        }), "ServiceDate");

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
        AssertIssue(Validate(Invoice(Line(1, 0.00001m))), "Lines[0].UnitPrice");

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

    // --- USt-IdNr., XML-taugliche Zeichen, Betragsgrenzen, Rechnungsnummer ---

    [Theory]
    [InlineData("DE123456789", true)]
    [InlineData("de 123 456 789", true)]
    [InlineData("ATU12345678", true)]
    [InlineData("DE12", true)]
    [InlineData("123456789", false)]
    [InlineData("D1234", false)]
    [InlineData("DE1", false)]
    [InlineData("DE1234567890123", false)]
    [InlineData("DE-123456789", false)]
    public void VatIdFormat_IsValid(string vatId, bool valid) => Assert.Equal(valid, VatIdFormat.IsValid(vatId));

    [Fact]
    public void VatIdFormat_Normalize_RemovesWhitespace_AndUppercases() =>
        Assert.Equal("ATU12345678", VatIdFormat.Normalize(" atu 1234\t5678 "));

    [Fact]
    public void VatId_WithoutCountryPrefix_IsInvalid_ForSenderAndRecipient()
    {
        AssertIssue(Validate(Invoice(), Sender() with { VatId = "999999999" }), "Sender.VatId");
        var inv = Invoice();
        AssertIssue(Validate(inv with { Recipient = inv.Recipient with { VatId = "123456789" } }), "Recipient.VatId");
        Assert.Empty(Validate(inv with { Recipient = inv.Recipient with { VatId = "de 123 456 789" } }));
    }

    [Theory]
    [InlineData(@"Text mit \u000B aus Word")]
    [InlineData(@"Null\u0000")]
    [InlineData(@"einsames \uD800 Surrogat")]
    [InlineData(@"verdreht \uDE00\uD83D")]
    [InlineData(@"￾")]
    public void IsXmlText_RejectsInvalidCharacters(string escaped) =>
        Assert.False(InvoiceValidator.IsXmlText(System.Text.RegularExpressions.Regex.Unescape(escaped)));

    [Fact]
    public void IsXmlText_AcceptsNormalText_AndSurrogatePairs()
    {
        Assert.True(InvoiceValidator.IsXmlText("Zeile 1\r\nZeile 2\tTab äöüß € 😀"));
        Assert.True(InvoiceValidator.IsXmlText(null));
    }

    [Fact]
    public void ControlCharacters_InAnyTextField_AreReported()
    {
        var inv = Invoice();
        AssertIssue(Validate(inv with { FreeText = "Danke\u000B" }), "FreeText");
        AssertIssue(Validate(inv with { Lines = [Line(1, 119m) with { Description = "a\u0001b" }] }), "Lines[0].Description");
        AssertIssue(Validate(inv with { Recipient = inv.Recipient with { Address = inv.Recipient.Address with { Street = "Weg\u000C 5" } } }),
            "Recipient.Address.Street");
        AssertIssue(Validate(inv with { DeliveryAddress = inv.Recipient.Address with { City = "Ort\u0002" } }), "DeliveryAddress.City");
        AssertIssue(Validate(inv, Sender() with { BankName = "Bank\u0007" }), "Sender.BankName");
        AssertIssue(Validate(inv with { SellerOrderReference = "Job\u000B1" }), "SellerOrderReference");
        AssertIssue(Validate(inv with { IntroText = "Gern\u0001" }), "IntroText");
        AssertIssue(Validate(inv with { Recipient = inv.Recipient with { CustomerNumber = "K\u00021" } }), "Recipient.CustomerNumber");
    }

    // ---- Angebot ----

    private static Invoice Offer() => Invoice() with
    {
        DocumentType = DocumentType.Offer, ServiceDate = null, DueDate = null, ValidUntil = Invoice().InvoiceDate.AddDays(30),
        IntroText = "Gern bieten wir Ihnen an:",
    };

    [Fact]
    public void Offer_NeedsNoServiceDate_AndUsesItsOwnWords()
    {
        Assert.Empty(Validate(Offer()));
        Assert.Empty(Validate(Offer() with { ValidUntil = null }));

        Assert.Equal("Die Angebotsnummer fehlt.", Assert.Single(Validate(Offer() with { Number = null })).Message);
        Assert.Equal("Das Angebotsdatum fehlt.", Assert.Single(Validate(Offer() with { InvoiceDate = default, ValidUntil = null })).Message);
        Assert.Equal("Der Angebotsbetrag muss größer als 0 sein.", Assert.Single(Validate(Offer() with { Lines = [Line(1, 0m)] })).Message);
        var old = Assert.Single(InvoiceValidator.Validate(Offer(), Sender(), Offer().InvoiceDate.AddYears(2)));
        Assert.True(old.IsWarning);
        Assert.StartsWith("Das Angebotsdatum liegt mehr als ein Jahr zurück", old.Message);
    }

    [Fact]
    public void Offer_ValidUntilBeforeDate_IsInvalid_OtherRulesStillApply()
    {
        AssertIssue(Validate(Offer() with { ValidUntil = Offer().InvoiceDate.AddDays(-1) }), "ValidUntil");
        Assert.Empty(Validate(Offer() with { ValidUntil = Offer().InvoiceDate }));
        // was die Rechnung später braucht, prüft schon das Angebot
        var offer = Offer();
        AssertIssue(Validate(offer with { Recipient = offer.Recipient with { VatId = null }, Lines = [Line(1, 100m, cat: TaxCategory.AE)] }),
            "Recipient.VatId");
        AssertIssue(Validate(Offer(), Sender() with { Iban = "DE00" }), "Sender.Iban");
    }

    [Fact]
    public void LineGross_AboveLimit_IsInvalid_ExactLimitAllowed()
    {
        AssertIssue(Validate(Invoice(Line(1, 1_000_000_000m))), "Lines[0].UnitPrice");
        Assert.Empty(Validate(Invoice(Line(1, InvoiceValidator.MaxLineGross))));
    }

    [Fact]
    public void HugeAmounts_DoNotThrowOverflow()
    {
        var issues = Validate(Invoice(Line(999_999_999m, decimal.MaxValue / 10), Line(999_999_999m, decimal.MaxValue / 10)));
        AssertIssue(issues, "Lines[0].UnitPrice");
        AssertIssue(issues, "Lines[1].UnitPrice");
    }

    [Theory]
    [InlineData("7.5", true)]
    [InlineData("19.00", true)]
    [InlineData("7.125", false)]
    public void TaxRate_AtMostTwoDecimals(string rate, bool valid)
    {
        var issues = Validate(Invoice(Line(1, 119m, decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture))));
        Assert.Equal(valid, !issues.Any(i => i.Field == "Lines[0].TaxRate"));
    }

    [Theory]
    [InlineData("RE-2026/0001_a.b x", true)]
    [InlineData("RE-ÄÖÜ", false)]
    [InlineData("RE:1", false)]
    [InlineData("RE#1", false)]
    public void Number_AllowedCharacters(string number, bool valid) =>
        Assert.Equal(valid, !Validate(Invoice() with { Number = number }).Any(i => i.Field == "Number"));

    [Fact]
    public void Number_MaxLength40()
    {
        Assert.DoesNotContain(Validate(Invoice() with { Number = new string('A', 40) }), i => i.Field == "Number");
        AssertIssue(Validate(Invoice() with { Number = new string('A', 41) }), "Number");
    }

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
