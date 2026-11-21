using System.Numerics;
using ERechnung.Core.Calculation;
using ERechnung.Core.Model;

namespace ERechnung.Core.Validation;

/// <param name="Field">Betroffenes Feld, z. B. "Number" oder "Lines[1].Quantity".</param>
/// <param name="Message">Meldung für die Anwenderin / den Anwender.</param>
public sealed record ValidationIssue(string Field, string Message);

/// <summary>
/// Prüft eine Rechnung vor dem Finalisieren. Die Regeln bilden Pflichtangaben nach § 14 UStG
/// und die im Phase-0-Spike vom Validator geforderten EN-16931-Regeln ab.
/// </summary>
public static class InvoiceValidator
{
    public const int MaxQuantityDecimals = 4;
    public const int MaxPriceDecimals = 4;
    /// <summary>Obergrenze für die erfasste Menge (hält die Preisbasis-Suche im Normalbereich).</summary>
    public const decimal MaxQuantity = 999_999_999m;

    private static readonly HashSet<string> EuCountries =
    [
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE",
        "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK",
    ];

    public static IReadOnlyList<ValidationIssue> Validate(Invoice invoice, SenderCompany sender)
    {
        var issues = new List<ValidationIssue>();
        void Error(string field, string message) => issues.Add(new(field, message));

        // --- Kopf ---
        if (string.IsNullOrWhiteSpace(invoice.Number))
            Error(nameof(invoice.Number), "Die Rechnungsnummer fehlt.");
        if (invoice.InvoiceDate == default)
            Error(nameof(invoice.InvoiceDate), "Das Rechnungsdatum fehlt.");

        bool hasPeriod = invoice.ServicePeriodStart is not null || invoice.ServicePeriodEnd is not null;
        if (invoice.ServiceDate is null && !hasPeriod)
            Error(nameof(invoice.ServiceDate), "Leistungsdatum oder Leistungszeitraum angeben (§ 14 Abs. 4 Nr. 6 UStG).");
        if (hasPeriod)
        {
            if (invoice.ServicePeriodStart is null || invoice.ServicePeriodEnd is null)
                Error(nameof(invoice.ServicePeriodStart), "Leistungszeitraum: Beginn und Ende angeben.");
            else if (invoice.ServicePeriodStart > invoice.ServicePeriodEnd)
                Error(nameof(invoice.ServicePeriodEnd), "Leistungszeitraum: Das Ende liegt vor dem Beginn.");
        }

        if (invoice.Kind == InvoiceKind.Correction && string.IsNullOrWhiteSpace(invoice.CorrectedInvoiceNumber))
            Error(nameof(invoice.CorrectedInvoiceNumber), "Bei einer Rechnungskorrektur ist die Nummer der Ursprungsrechnung Pflicht.");

        // --- Absender ---
        ValidateAddress(sender.Address, "Sender.Address", "Absendefirma", Error);
        if (string.IsNullOrWhiteSpace(sender.VatId) && string.IsNullOrWhiteSpace(sender.TaxNumber))
            Error("Sender.VatId", "Absendefirma: USt-IdNr. oder Steuernummer ist Pflicht (§ 14 Abs. 4 Nr. 2 UStG).");
        if (string.IsNullOrWhiteSpace(sender.VatId) && string.IsNullOrWhiteSpace(sender.CommercialRegister))
            Error("Sender.CommercialRegister", "Absendefirma: USt-IdNr. oder Handelsregisternummer ist Pflicht (BR-CO-26).");
        if (!IsValidIban(sender.Iban))
            Error("Sender.Iban", "Absendefirma: Die IBAN fehlt oder ist ungültig.");

        // --- Empfänger ---
        ValidateAddress(invoice.Recipient.Address, "Recipient.Address", "Empfänger", Error);
        if (invoice.DeliveryAddress is { } delivery && !IsoCountries.IsValid(delivery.CountryCode))
            Error("DeliveryAddress.CountryCode", $"Lieferanschrift: Ländercode „{delivery.CountryCode}“ ist ungültig.");

        // --- Positionen ---
        if (invoice.Lines.Count == 0)
            Error(nameof(invoice.Lines), "Mindestens eine Position erfassen.");
        if (invoice.Lines.Count > Invoice.MaxLines)
            Error(nameof(invoice.Lines), $"Höchstens {Invoice.MaxLines} Positionen sind möglich.");

        for (int i = 0; i < invoice.Lines.Count; i++)
            ValidateLine(invoice.Lines[i], $"Lines[{i}]", $"Position {i + 1}", Error);

        // --- Steuerfälle ---
        var categories = invoice.Lines.Select(l => l.TaxCategory).ToHashSet();
        var buyerVat = invoice.Recipient.VatId;

        if (categories.Contains(TaxCategory.O))
        {
            if (categories.Count > 1)
                Error(nameof(invoice.Lines), "„Nicht steuerbar“ kann nicht mit anderen Steuerkategorien in einer Rechnung kombiniert werden.");
            if (string.IsNullOrWhiteSpace(sender.CommercialRegister))
                Error("Sender.CommercialRegister", "Bei „nicht steuerbar“ ist die Handelsregisternummer der Absendefirma Pflicht (BR-CO-26).");
        }

        if (categories.Contains(TaxCategory.AE))
        {
            if (string.IsNullOrWhiteSpace(buyerVat))
                Error("Recipient.VatId", "Reverse Charge: Die USt-IdNr. des Empfängers ist Pflicht.");
            if (string.IsNullOrWhiteSpace(sender.VatId) && string.IsNullOrWhiteSpace(sender.TaxNumber))
                Error("Sender.VatId", "Reverse Charge: USt-IdNr. oder Steuernummer der Absendefirma ist Pflicht.");
        }

        if (categories.Contains(TaxCategory.K))
        {
            if (string.IsNullOrWhiteSpace(buyerVat))
                Error("Recipient.VatId", "Innergemeinschaftliche Lieferung: Die USt-IdNr. des Empfängers ist Pflicht.");
            if (string.IsNullOrWhiteSpace(sender.VatId))
                Error("Sender.VatId", "Innergemeinschaftliche Lieferung: Die USt-IdNr. der Absendefirma ist Pflicht.");
            var deliveryCountry = (invoice.DeliveryAddress ?? invoice.Recipient.Address).CountryCode;
            if (!EuCountries.Contains(deliveryCountry) || deliveryCountry == sender.Address.CountryCode)
                Error("DeliveryAddress.CountryCode", "Innergemeinschaftliche Lieferung: Das Lieferland muss ein anderer EU-Staat sein.");
        }

        if (categories.Contains(TaxCategory.G))
        {
            if (string.IsNullOrWhiteSpace(sender.VatId) && string.IsNullOrWhiteSpace(sender.TaxNumber))
                Error("Sender.VatId", "Ausfuhr: USt-IdNr. oder Steuernummer der Absendefirma ist Pflicht.");
            var deliveryCountry = (invoice.DeliveryAddress ?? invoice.Recipient.Address).CountryCode;
            if (EuCountries.Contains(deliveryCountry))
                Error("DeliveryAddress.CountryCode", "Ausfuhr: Das Lieferland muss außerhalb der EU liegen.");
        }

        if (issues.Count == 0 && InvoiceCalculator.Calculate(invoice.Lines).DuePayable <= 0m)
            Error(nameof(invoice.Lines), "Der Rechnungsbetrag muss größer als 0 sein.");

        return issues;
    }

    private static void ValidateLine(InvoiceLine line, string field, string label, Action<string, string> error)
    {
        if (string.IsNullOrWhiteSpace(line.Name))
            error($"{field}.Name", $"{label}: Die Bezeichnung fehlt.");

        var unit = Units.Find(line.UnitKey);
        if (unit is null)
            error($"{field}.UnitKey", $"{label}: Unbekannte Einheit.");

        if (line.Quantity <= 0m)
            error($"{field}.Quantity", $"{label}: Die Menge muss größer als 0 sein.");
        else if (line.Quantity > MaxQuantity)
            error($"{field}.Quantity", $"{label}: Die Menge ist zu groß.");
        else if (Money.DecimalPlaces(line.Quantity) > MaxQuantityDecimals)
            error($"{field}.Quantity", $"{label}: Höchstens {MaxQuantityDecimals} Nachkommastellen bei der Menge.");

        if (line.GrossUnitPrice < 0m)
            error($"{field}.GrossUnitPrice", $"{label}: Der Preis darf nicht negativ sein.");
        else if (Money.DecimalPlaces(line.GrossUnitPrice) > MaxPriceDecimals)
            error($"{field}.GrossUnitPrice", $"{label}: Höchstens {MaxPriceDecimals} Nachkommastellen beim Preis.");

        if (line.TaxCategory == TaxCategory.S)
        {
            if (line.TaxRate <= 0m || line.TaxRate >= 100m)
                error($"{field}.TaxRate", $"{label}: Bei steuerpflichtigen Positionen muss ein Steuersatz über 0 % angegeben sein.");
        }
        else
        {
            if (line.TaxRate != 0m)
                error($"{field}.TaxRate", $"{label}: Bei dieser Steuerkategorie beträgt der Steuersatz 0 %.");
            if (string.IsNullOrWhiteSpace(line.ExemptionReason))
                error($"{field}.ExemptionReason", $"{label}: Der Hinweis zur Steuerbefreiung fehlt.");
        }
    }

    private static void ValidateAddress(Address a, string field, string label, Action<string, string> error)
    {
        if (string.IsNullOrWhiteSpace(a.Name)) error($"{field}.Name", $"{label}: Der Name fehlt.");
        if (string.IsNullOrWhiteSpace(a.Street)) error($"{field}.Street", $"{label}: Die Straße fehlt.");
        if (string.IsNullOrWhiteSpace(a.Postcode)) error($"{field}.Postcode", $"{label}: Die PLZ fehlt.");
        if (string.IsNullOrWhiteSpace(a.City)) error($"{field}.City", $"{label}: Der Ort fehlt.");
        if (!IsoCountries.IsValid(a.CountryCode))
            error($"{field}.CountryCode", a.CountryCode == "UK"
                ? $"{label}: Ländercode „UK“ ist ungültig – für das Vereinigte Königreich bitte „GB“ verwenden."
                : $"{label}: Ländercode „{a.CountryCode}“ ist ungültig (ISO 3166, z. B. DE, AT, CH).");
    }

    /// <summary>IBAN-Prüfung nach ISO 13616 (Prüfziffer mod 97).</summary>
    public static bool IsValidIban(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban)) return false;
        var s = new string(iban.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (s.Length is < 15 or > 34 || !s.All(char.IsAsciiLetterOrDigit)) return false;
        if (!char.IsAsciiLetter(s[0]) || !char.IsAsciiLetter(s[1]) || !char.IsAsciiDigit(s[2]) || !char.IsAsciiDigit(s[3])) return false;

        var rearranged = s[4..] + s[..4];
        var digits = string.Concat(rearranged.Select(c => char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString()));
        return BigInteger.Parse(digits) % 97 == 1;
    }
}
