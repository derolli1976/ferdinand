using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

public class CorrectionRulesTests
{
    private static readonly Invoice Original = new()
    {
        Id = 10, Status = InvoiceStatus.Finalized, SenderId = 1, Number = "RE-10", InvoiceDate = new DateOnly(2026, 11, 1),
        Lines = [Line(10, 11.90m, name: "A"), Line(2, 10.70m, 7m, name: "B")], // 119,00 € (19 %) + 21,40 € (7 %)
    };

    private static Invoice Correction(params InvoiceLine[] lines) => new()
    {
        Id = 20, Kind = InvoiceKind.Correction, SenderId = 1, CorrectedInvoiceId = 10, Lines = lines,
        CorrectedInvoiceNumber = "RE-10", CorrectedInvoiceDate = new DateOnly(2026, 11, 1), InvoiceDate = new DateOnly(2026, 11, 21),
    };

    private static Invoice Storno() => Correction([.. Original.Lines]) with { IsCancellation = true };

    private static Invoice Final(Invoice i, long id) => i with { Id = id, Status = InvoiceStatus.Finalized };

    [Fact]
    public void Storno_WithAllLines_IsValid() =>
        Assert.Empty(CorrectionRules.Validate(Storno(), Original, []));

    [Fact]
    public void Storno_WithChangedLines_IsRejected()
    {
        var storno = Storno() with { Lines = [Line(5, 11.90m, name: "A"), Original.Lines[1]] };
        Assert.Contains(CorrectionRules.Validate(storno, Original, []), i => i.Message.Contains("unverändert"));
    }

    [Fact]
    public void Storno_AfterPartialCorrection_IsRejected()
    {
        var prior = Final(Correction(Line(1, 11.90m, name: "A")), 30);
        Assert.Contains(CorrectionRules.Validate(Storno(), Original, [prior]), i => i.Message.Contains("teilweise korrigiert"));
    }

    [Fact]
    public void AnyCorrection_AfterStorno_IsRejected()
    {
        var prior = Final(Storno(), 30);
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m)), Original, [prior]), i => i.Message.Contains("bereits storniert"));
    }

    [Fact]
    public void Partial_WithinRemaining_IsValid_AlsoExactRemainder()
    {
        var prior = Final(Correction(Line(4, 11.90m, name: "A")), 30);                 // 47,60 € korrigiert
        Assert.Empty(CorrectionRules.Validate(Correction(Line(6, 11.90m, name: "A")), Original, [prior])); // Rest genau 71,40 €
        Assert.Empty(CorrectionRules.Validate(Correction(Line(1, 21.40m, 7m)), Original, [prior]));
    }

    [Fact]
    public void Partial_ExceedingRemainingPerRate_IsRejected()
    {
        var prior = Final(Correction(Line(4, 11.90m)), 30);
        var issues = CorrectionRules.Validate(Correction(Line(7, 11.90m)), Original, [prior]); // 83,30 > 71,40
        Assert.Contains(issues, i => i.Message.Contains("19 %") && i.Message.Contains("71,40 €"));

        // 7 %-Gruppe einzeln: 21,41 € > 21,40 €, obwohl die Gesamtsumme passen würde
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 21.41m, 7m)), Original, []), i => i.Message.Contains("7 %"));
    }

    [Fact]
    public void Partial_WithRateNotInOriginal_IsRejected() =>
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m, cat: TaxCategory.E)), Original, []),
            i => i.Message.Contains("kommt in Rechnung RE-10 nicht vor"));

    [Fact]
    public void DraftCorrections_DoNotCount()
    {
        var draft = Correction(Line(10, 11.90m)) with { Id = 31 }; // Entwurf
        Assert.Empty(CorrectionRules.Validate(Correction(Line(10, 11.90m)), Original, [draft]));
    }

    [Fact]
    public void OtherSender_DraftOriginal_Missing_AreRejected()
    {
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m)) with { SenderId = 2 }, Original, []), i => i.Field == "SenderId");
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m)), Original with { Status = InvoiceStatus.Draft }, []),
            i => i.Message.Contains("nur finalisierte"));
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m)), null, []), i => i.Message.Contains("nicht gefunden"));
    }

    [Fact]
    public void ExternalCorrection_WithoutLink_IsNotChecked() =>
        Assert.Empty(CorrectionRules.Validate(Correction(Line(999, 999m)) with { CorrectedInvoiceId = null }, null, []));

    [Fact]
    public void Remaining_SubtractsFinalCorrections()
    {
        var prior = Final(Correction(Line(4, 11.90m)), 30);
        Assert.Equal(140.40m - 47.60m, CorrectionRules.Remaining(Original, [prior, Correction(Line(1, 5m)) with { Id = 32 }]));
    }

    [Fact]
    public void Reference_MustMatchOriginal_NumberAndDate()
    {
        var issues = CorrectionRules.Validate(Correction(Line(1, 1m)) with { CorrectedInvoiceNumber = "RE-11", CorrectedInvoiceDate = new DateOnly(2026, 10, 1) }, Original, []);
        Assert.Contains(issues, i => i.Field == "CorrectedInvoiceNumber" && i.Message.Contains("RE-10"));
        Assert.Contains(issues, i => i.Field == "CorrectedInvoiceDate" && i.Message.Contains("01.11.2026"));
    }

    [Fact]
    public void CorrectionDate_BeforeOriginal_IsRejected_SameDayAllowed()
    {
        Assert.Contains(CorrectionRules.Validate(Correction(Line(1, 1m)) with { InvoiceDate = new DateOnly(2026, 10, 31) }, Original, []),
            i => i.Field == "InvoiceDate");
        Assert.Empty(CorrectionRules.Validate(Correction(Line(1, 1m)) with { InvoiceDate = Original.InvoiceDate }, Original, []));
    }

    [Fact]
    public void Storno_ToOtherRecipient_IsRejected()
    {
        var other = Storno() with { Recipient = Original.Recipient with { Address = Original.Recipient.Address with { Name = "Andere GmbH" } } };
        Assert.Contains(CorrectionRules.Validate(other, Original, []), i => i.Field == "Recipient");
        var vat = Storno() with { Recipient = Original.Recipient with { VatId = "DE111111111" } };
        Assert.Contains(CorrectionRules.Validate(vat, Original, []), i => i.Field == "Recipient");
    }

    [Fact]
    public void PartialCorrection_OtherRecipientName_IsAllowed() =>
        Assert.All(CorrectionRules.Validate(Correction(Line(1, 1m)) with
            { Recipient = Original.Recipient with { Address = Original.Recipient.Address with { Name = "Neu firmiert AG" } } }, Original, []),
            i => Assert.True(i.IsWarning)); // nur Hinweis, siehe Partial_ToOtherRecipientName_IsWarningOnly

    [Fact]
    public void Partial_HugeAmount_ReturnsIssue_InsteadOfOverflow() =>
        Assert.Contains(CorrectionRules.Validate(Correction(Line(999_999_999m, decimal.MaxValue / 10)), Original, []),
            i => i.Message.Contains("zu groß"));

    [Fact]
    public void ValidateBalance_ChecksOnlyStock_NotReference()
    {
        var prior = Final(Correction(Line(4, 11.90m)), 30);
        var noReference = Correction(Line(7, 11.90m)) with { CorrectedInvoiceNumber = null };
        var issues = CorrectionRules.ValidateBalance(noReference, Original, [prior]);
        Assert.Contains(issues, i => i.Message.Contains("übersteigt"));
        Assert.DoesNotContain(issues, i => i.Field == "CorrectedInvoiceNumber");
    }

    [Fact]
    public void Texts_PerKind()
    {
        Assert.Equal("Stornorechnung", CorrectionTexts.Title(Storno()));
        Assert.Equal("Rechnungskorrektur", CorrectionTexts.Title(Correction()));
        Assert.Equal("Rechnung", CorrectionTexts.Title(Original));
        Assert.Equal("Storno-Nr.", CorrectionTexts.NumberLabel(Storno()));
        Assert.Equal("Stornobetrag", CorrectionTexts.TotalLabel(Storno(), false));
        Assert.Equal("Korrekturbetrag", CorrectionTexts.TotalLabel(Correction(), true));
        Assert.Equal("Zahlbetrag", CorrectionTexts.TotalLabel(Original, true));
        Assert.DoesNotContain("Gutschrift", CorrectionTexts.RefundNote);
    }

    [Fact]
    public void Partial_ToOtherRecipientName_IsWarningOnly()
    {
        var original = Original with { Recipient = new Recipient { Address = new Address { Name = "Kunde AG", City = "A" } } };
        var correction = Correction(Line(1, 11.90m, name: "A")) with { Recipient = new Recipient { Address = new Address { Name = "Kunde Neu GmbH", City = "A" } } };

        var warning = Assert.Single(CorrectionRules.Validate(correction, original, []));
        Assert.True(warning.IsWarning);
        Assert.Contains("Kunde AG", warning.Message);

        // gleicher Name (Groß-/Kleinschreibung, Leerzeichen egal), andere Anschrift → kein Hinweis
        Assert.Empty(CorrectionRules.Validate(correction with { Recipient = new Recipient { Address = new Address { Name = " kunde ag", City = "B" } } }, original, []));
        // Storno an anderen Empfänger bleibt Fehler
        var storno = Storno() with { Recipient = correction.Recipient };
        Assert.Contains(CorrectionRules.Validate(storno, original, []), i => i.IsError && i.Field == "Recipient");
        Assert.DoesNotContain(CorrectionRules.Validate(storno, original, []), i => i.IsWarning);
    }

    // ---- Preisart (brutto/netto) ----

    [Fact]
    public void Correction_WithOtherPriceMode_IsRejected()
    {
        var issues = CorrectionRules.Validate(Correction(Line(1, 11.90m, name: "A")) with { PriceMode = PriceMode.Net }, Original, []);
        Assert.Contains(issues, i => i.Field == nameof(Ferdinand.Core.Model.Invoice.PriceMode) && i.Message.Contains("Bruttopreisen"));
    }

    [Fact]
    public void Storno_WithOtherPriceMode_IsRejected() =>
        Assert.Contains(CorrectionRules.Validate(Storno() with { PriceMode = PriceMode.Net }, Original, []), i => i.Message.Contains("unverändert"));

    [Fact]
    public void NetOriginal_PartialCorrection_ComparedOnGrossPerRate()
    {
        var original = Original with { PriceMode = PriceMode.Net }; // 119,00 € netto (141,61 € brutto) + 21,40 € netto (22,90 € brutto)
        var ok = Correction(Line(10, 11.90m, name: "A")) with { PriceMode = PriceMode.Net };
        Assert.Empty(CorrectionRules.Validate(ok, original, []));
        Assert.Empty(CorrectionRules.Validate(Storno() with { PriceMode = PriceMode.Net }, original, []));

        var tooMuch = Correction(Line(1, 119.01m, name: "A")) with { PriceMode = PriceMode.Net };
        Assert.Contains(CorrectionRules.Validate(tooMuch, original, []), i => i.Message.Contains("141,61 €"));
        Assert.Equal(164.51m, CorrectionRules.Remaining(original, []));
    }
}
