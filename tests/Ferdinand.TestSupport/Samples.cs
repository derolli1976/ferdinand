using Ferdinand.Core.Model;

namespace Ferdinand.TestSupport;

/// <summary>Testrechnungen (fiktive Daten).</summary>
public static class Samples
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
        ContactName = "Erika Muster",
        ContactEmail = "rechnung@muster-etiketten.example",
        ElectronicAddress = "rechnung@muster-etiketten.example",
    };

    /// <summary>Zweite Firma der Gruppe (passend zum Briefbogen „muster-service“).</summary>
    public static SenderCompany ServiceSender() => Sender() with
    {
        Id = 2,
        ShortName = "Service",
        Address = new Address { Name = "Muster Service GmbH", Street = "Am Werkhof 3", Postcode = "12347", City = "Musterstadt", CountryCode = "DE" },
        VatId = "DE888888888",
        TaxNumber = "123/456/99999",
        CommercialRegister = "HRB 67890 AG Musterstadt",
        Iban = "DE89 3704 0044 0532 0130 00",
        Bic = "COBADEFFXXX",
        BankName = "Beispielsparkasse",
        ContactName = "Max Muster",
        ContactEmail = "service@muster-service.example",
        ElectronicAddress = "service@muster-service.example",
    };

    public static InvoiceLine Line(string name, decimal qty, string unit, decimal price, decimal rate = 19m,
        TaxCategory cat = TaxCategory.S, string? description = null) => new()
    {
        Name = name, Description = description, Quantity = qty, UnitKey = unit, UnitPrice = price,
        TaxCategory = cat, TaxRate = cat == TaxCategory.S ? rate : 0m, ExemptionReason = TaxTexts.DefaultExemptionReason(cat),
    };

    public static Invoice Invoice(string number, params InvoiceLine[] lines) => new()
    {
        SenderId = 1,
        Number = number,
        InvoiceDate = new DateOnly(2026, 11, 21),
        ServiceDate = new DateOnly(2026, 11, 20),
        Recipient = new Recipient
        {
            CustomerNumber = "10001",
            Address = new Address { Name = "Kunde AG", Street = "Kundenweg 5", Postcode = "54321", City = "Kundenstadt", CountryCode = "DE" },
            VatId = "DE123456789",
            ElectronicAddress = "einkauf@kunde.example",
        },
        ContactPerson = "Frau Beispiel",
        OrderNumber = "BEST-4711",
        BuyerReference = "Projekt X",
        PaymentTerms = "Zahlbar innerhalb von 14 Tagen ohne Abzug.",
        DueDate = new DateOnly(2026, 12, 5),
        FreeText = "Vielen Dank für Ihren Auftrag.",
        Lines = lines,
    };

    private static Invoice Abroad(Invoice inv, string country, string vat) => inv with
    {
        Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = country, Postcode = "1010", City = "Auslandstadt" }, VatId = vat },
    };

    /// <summary>Alle fachlichen Beispielfälle – Name → Rechnung. Der Name ist zugleich der Dateiname unter artifacts/beispiele.</summary>
    public static IEnumerable<(string Name, Invoice Invoice)> All()
    {
        yield return ("rundung_122", Invoice("T-01", Line("Kleinteil", 1, "STK", 1.22m, description: "Testposition\nzweite Zeile")));
        yield return ("rundung_003", Invoice("T-02", Line("Mini", 1, "STK", 0.03m)));
        yield return ("gemischt_tsd", Invoice("T-03",
            Line("Etiketten", 25, "TSD", 12.50m, description: "Format 50x30 mm\nweiß, permanent haftend"),
            Line("Fachbuch", 3, "STK", 24.99m, 7, description: "Druckausgabe"),
            Line("Montage", 2.5m, "STD", 89.25m, description: "Vor-Ort-Service")));
        yield return ("reverse_charge", Invoice("T-04", Line("Bauleistung", 1, "PAU", 1500m, cat: TaxCategory.AE, description: "Montage gem. Angebot")));
        yield return ("igl", Abroad(Invoice("T-05", Line("Etiketten", 10, "TSD", 9.90m, cat: TaxCategory.K)), "AT", "ATU12345678"));
        yield return ("korrektur_381", Invoice("T-06", Line("Etiketten", 25, "TSD", 12.50m)) with
        {
            Kind = InvoiceKind.Correction, CorrectedInvoiceNumber = "RE-2026-0001", CorrectedInvoiceDate = new DateOnly(2026, 11, 1),
            PaymentTerms = "Der Betrag wird Ihrem Konto gutgeschrieben.", DueDate = null,
        });
        // Storno (alle Positionen, gemischte Sätze, Rundungszeile) und Teilkorrektur mit Erstattungshinweis
        yield return ("storno", Invoice("ST-01",
            Line("Etiketten", 25, "TSD", 12.50m, description: "Format 50x30 mm"),
            Line("Fachbuch", 3, "STK", 24.99m, 7)) with
        {
            Kind = InvoiceKind.Correction, IsCancellation = true, CorrectedInvoiceId = 99,
            CorrectedInvoiceNumber = "RE-2026-0003", CorrectedInvoiceDate = new DateOnly(2026, 11, 2),
            PaymentTerms = CorrectionTexts.RefundNote, DueDate = null,
        });
        yield return ("teilkorrektur", Invoice("KO-01", Line("Etiketten", 2, "TSD", 12.50m, description: "Reklamation: 2 Tsd. fehlerhaft gedruckt")) with
        {
            Kind = InvoiceKind.Correction, CorrectedInvoiceId = 99,
            CorrectedInvoiceNumber = "RE-2026-0003", CorrectedInvoiceDate = new DateOnly(2026, 11, 2),
            PaymentTerms = CorrectionTexts.RefundNote, DueDate = null,
        });
        yield return ("steuerfrei_E", Invoice("T-07", Line("Schulung", 1, "PAU", 800m, cat: TaxCategory.E, description: "Berufliche Fortbildung")));
        yield return ("export_G", Abroad(Invoice("T-08", Line("Etiketten", 5, "TSD", 11m, cat: TaxCategory.G)), "CH", "CHE123456789"));
        yield return ("nicht_steuerbar_O", Invoice("T-09", Line("Entschädigung", 1, "PAU", 250m, cat: TaxCategory.O)));
        yield return ("gemischt_S_E", Invoice("T-10", Line("Etiketten", 2, "TSD", 12.50m), Line("Schulung", 1, "PAU", 300m, cat: TaxCategory.E)));
        yield return ("kleinstpreis", Invoice("T-11", Line("Kleinteil", 12_500, "STK", 0.0279m)));
        // ohne Fälligkeit und Zahlungsbedingung („Zahlbar sofort“, BR-CO-25), abweichende Lieferanschrift
        yield return ("sofort_lieferanschrift", Invoice("T-13", Line("Etiketten", 4, "TSD", 12.50m)) with
        {
            PaymentTerms = null, DueDate = null,
            DeliveryAddress = new Address { Name = "Kunde AG Zentrallager", Street = "Hafenstraße 1", Postcode = "20457", City = "Hamburg", CountryCode = "DE" },
        });
        yield return ("kg_bruch", Invoice("T-12", Line("Granulat", 2.345m, "KG", 9.99m), Line("Nieten", 99_999, "STK", 0.0013m), Line("Granulat fein", 0.333m, "KG", 1234.56m, 7)));
        yield return ("zeitraum", Invoice("T-14", Line("Wartung", 1, "PAU", 595m, description: "Monatliche Wartung")) with
        {
            ServiceDate = null, ServicePeriodStart = new DateOnly(2026, 11, 1), ServicePeriodEnd = new DateOnly(2026, 11, 30),
        });
        // Nettoeinzelpreise (Steuer aufgeschlagen, kein Rundungsbetrag)
        yield return ("netto_gemischt_tsd", Invoice("N-01",
            Line("Etiketten", 25, "TSD", 10.50m, description: "Format 50x30 mm\nweiß, permanent haftend"),
            Line("Fachbuch", 3, "STK", 23.36m, 7, description: "Druckausgabe"),
            Line("Montage", 2.5m, "STD", 75m, description: "Vor-Ort-Service")) with { PriceMode = PriceMode.Net });
        yield return ("netto_kg_bruch", Invoice("N-02", Line("Granulat", 2.345m, "KG", 8.39m), Line("Nieten", 99_999, "STK", 0.0011m),
            Line("Granulat fein", 0.333m, "KG", 1153.79m, 7)) with { PriceMode = PriceMode.Net });
        yield return ("netto_kleinstpreis", Invoice("N-03", Line("Kleinteil", 12_500, "STK", 0.0234m)) with { PriceMode = PriceMode.Net });
        yield return ("netto_gemischt_S_E", Invoice("N-04", Line("Etiketten", 2, "TSD", 10.50m),
            Line("Schulung", 1, "PAU", 300m, cat: TaxCategory.E)) with { PriceMode = PriceMode.Net });
        yield return ("netto_teilkorrektur", Invoice("NK-01", Line("Etiketten", 2, "TSD", 10.50m, description: "Reklamation")) with
        {
            PriceMode = PriceMode.Net, Kind = InvoiceKind.Correction, CorrectedInvoiceId = 98,
            CorrectedInvoiceNumber = "RE-2026-0004", CorrectedInvoiceDate = new DateOnly(2026, 11, 2),
            PaymentTerms = CorrectionTexts.RefundNote, DueDate = null,
        });
    }
}
