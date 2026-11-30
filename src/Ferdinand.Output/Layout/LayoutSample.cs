using Ferdinand.Core.Model;

namespace Ferdinand.Output.Layout;

/// <summary>
/// Beispielrechnung für den Layout-Editor: der ungünstigste Fall (alle Felder belegt, 3 Positionen mit
/// mehrzeiligen Beschreibungen und großen Beträgen, gemischte Steuersätze mit Rundungszeile, abweichende
/// Lieferanschrift, lange Texte).
/// Passt sie auf die Seite, passt jede übliche Rechnung.
/// </summary>
public static class LayoutSample
{
    public static Invoice WorstCase(long senderId, DateOnly today) => new()
    {
        SenderId = senderId,
        Number = "2026-BEISPIEL-0001",
        InvoiceDate = today,
        ServicePeriodStart = today.AddDays(-30),
        ServicePeriodEnd = today.AddDays(-1),
        DueDate = today.AddDays(14),
        OrderNumber = "BESTELLUNG-2026-004711",
        BuyerReference = "Projekt Musterumstellung",
        SellerOrderReference = "AUFTRAG-2026-000815",
        Offer = new OfferReference("ANGEBOT-2026-000123", today.AddDays(-45)),
        ContactPerson = "Frau Dr. Beispiel-Mustermann",
        Recipient = new Recipient
        {
            CustomerNumber = "KD-2026-00012345",
            Address = new Address
            {
                Name = "Beispielkunde Handels- und Vertriebsgesellschaft mbH",
                Line2 = "Abteilung Rechnungseingang",
                Street = "Lange Musterstraße 123a",
                Postcode = "1010",
                City = "Wien",
                CountryCode = "AT",
            },
            VatId = "ATU12345678",
        },
        DeliveryAddress = new Address
        {
            Name = "Beispielkunde Handels- und Vertriebsgesellschaft mbH, Zentrallager Süd",
            Street = "Industriestraße 45",
            Postcode = "4020",
            City = "Linz",
            CountryCode = "AT",
        },
        PaymentTerms = "Zahlbar innerhalb von 14 Tagen ohne Abzug. Bei Zahlung innerhalb von 7 Tagen gewähren wir 2 % Skonto " +
                       "auf den Rechnungsbetrag.",
        FreeText = "Vielen Dank für Ihren Auftrag. Bitte geben Sie bei Zahlung die Rechnungsnummer an.\n" +
                   "Es gelten unsere Allgemeinen Geschäftsbedingungen.",
        Lines =
        [
            Line("Haftetiketten 50 × 30 mm, weiß, permanent haftend", 1000, "TSD", 12.49m, 19m,
                "Material: Papier matt, Kern 76 mm, Rollenbreite 55 mm\nDruck 4-farbig, Motiv „Frühjahr 2026“\nLieferung in 10 Kartons"),
            Line("Etikettendruckanlage mit Montage und Einweisung vor Ort", 6.5m, "STD", 99_999.99m, 19m,
                "Einrichtung der Etikettendrucker in Halle 2\nEinweisung von drei Mitarbeitenden"),
            Line("Fachbuch Etikettentechnik", 2, "STK", 49.95m, 7m,
                "2. Auflage, gebunden\nISBN 978-3-00-000000-0"),
        ],
    };

    private static InvoiceLine Line(string name, decimal qty, string unit, decimal price, decimal rate, string description) => new()
    {
        Name = name, Description = description, Quantity = qty, UnitKey = unit, UnitPrice = price,
        TaxCategory = TaxCategory.S, TaxRate = rate,
    };
}
