using Ferdinand.Core.Model;

namespace Ferdinand.Core.Tests;

/// <summary>
/// Knappe Rechnungsdaten für die Rechen- und Prüfregeln: nur Pflichtangaben (keine Fälligkeit, Zahlungsbedingung,
/// Kontaktdaten oder Kundennummer), damit jede Prüfung genau die erwarteten Meldungen liefert. Bewusst getrennt von
/// den Beispielrechnungen in Ferdinand.TestSupport, die vollständige Rechnungen für Ausgabe und Ablauf liefern.
/// </summary>
internal static class TestData
{
    public static SenderCompany Sender() => new()
    {
        Id = 1,
        ShortName = "Etiketten",
        Address = new Address { Name = "Muster Etiketten GmbH", Street = "Industriestraße 12", Postcode = "12345", City = "Musterstadt", CountryCode = "DE" },
        VatId = "DE999999999",
        TaxNumber = "123/456/78901",
        CommercialRegister = "HRB 12345 AG Musterstadt",
        Iban = "DE02 1203 0000 0000 2020 51",
        Bic = "BYLADEM1001",
        BankName = "Musterbank",
    };

    public static InvoiceLine Line(decimal qty, decimal grossPrice, decimal rate = 19m, string unit = "STK",
        TaxCategory cat = TaxCategory.S, string name = "Artikel") => new()
    {
        Name = name,
        Quantity = qty,
        UnitKey = unit,
        UnitPrice = grossPrice,
        TaxCategory = cat,
        TaxRate = cat == TaxCategory.S ? rate : 0m,
        ExemptionReason = TaxTexts.DefaultExemptionReason(cat),
    };

    public static Invoice Invoice(params InvoiceLine[] lines) => new()
    {
        SenderId = 1,
        Number = "RE-2026-0001",
        InvoiceDate = new DateOnly(2026, 11, 21),
        ServiceDate = new DateOnly(2026, 11, 20),
        Recipient = new Recipient
        {
            Address = new Address { Name = "Kunde AG", Street = "Kundenweg 5", Postcode = "54321", City = "Kundenstadt", CountryCode = "DE" },
            VatId = "DE123456789",
        },
        Lines = lines.Length > 0 ? lines : [Line(1, 119m)],
    };
}
