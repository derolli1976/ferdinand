using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;

namespace Ferdinand.Core.Validation;

/// <summary>Schweregrad einer Prüfmeldung.</summary>
public enum IssueSeverity
{
    /// <summary>Blockiert das Finalisieren.</summary>
    Error,
    /// <summary>Hinweis zur Kontrolle (z. B. ungewöhnlicher Steuersatz); blockiert nicht.</summary>
    Warning,
}

/// <param name="Field">Betroffenes Feld, z. B. "Number" oder "Lines[1].Quantity".</param>
/// <param name="Message">Meldung für die Anwenderin / den Anwender.</param>
/// <param name="Severity">Fehler (blockiert) oder Hinweis (blockiert nicht).</param>
public sealed record ValidationIssue(string Field, string Message, IssueSeverity Severity = IssueSeverity.Error)
{
    public bool IsError => Severity == IssueSeverity.Error;
    public bool IsWarning => Severity == IssueSeverity.Warning;
}

/// <summary>
/// Prüft eine Rechnung vor dem Finalisieren. Die Regeln bilden Pflichtangaben nach § 14 UStG
/// und die EN-16931-Regeln ab, die der Validator (Mustang/Schematron) bei den Beispielrechnungen verlangt.
/// </summary>
public static partial class InvoiceValidator
{
    public const int MaxQuantityDecimals = 4;
    public const int MaxPriceDecimals = 4;
    public const int MaxTaxRateDecimals = 2;
    /// <summary>Obergrenze für die erfasste Menge (hält die Preisbasis-Suche im Normalbereich).</summary>
    public const decimal MaxQuantity = 999_999_999m;
    /// <summary>Obergrenze für den Bruttowert einer Position (verhindert Überlauf in der Berechnung).</summary>
    public const decimal MaxLineGross = 999_999_999.99m;
    /// <summary>Höchstlänge der Rechnungsnummer (gilt für Dateinamen in der Ablage).</summary>
    public const int MaxNumberLength = 40;
    /// <summary>Steuersätze darüber sind zulässig, aber ungewöhnlich (Hinweis, z. B. Tippfehler 70 statt 7).</summary>
    public const decimal UsualMaxTaxRate = 30m;
    /// <summary>Rechnungsdatum mehr als so viele Tage in der Zukunft → Hinweis.</summary>
    public const int MaxDaysInFuture = 30;

    /// <summary>Erlaubte Zeichen der Rechnungsnummer (sicher als Dateiname): A–Z, a–z, 0–9, <c>- _ . /</c> und Leerzeichen.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9\-_./ ]+\z")]
    private static partial Regex NumberPattern();

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static readonly HashSet<string> EuCountries =
    [
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE",
        "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK",
    ];

    /// <param name="today">
    /// Bezugsdatum für die Plausibilität des Rechnungsdatums (Hinweis, wenn mehr als ein Jahr zurück oder mehr als
    /// <see cref="MaxDaysInFuture"/> Tage voraus); <c>null</c> überspringt diese Prüfung.
    /// </param>
    /// <returns>Fehler (blockieren) und Hinweise (<see cref="IssueSeverity.Warning"/>, blockieren nicht).</returns>
    public static IReadOnlyList<ValidationIssue> Validate(Invoice invoice, SenderCompany sender, DateOnly? today = null)
    {
        var issues = new List<ValidationIssue>();
        void Error(string field, string message) => issues.Add(new(field, message));
        // Angebot: eigene Bezeichnungen, kein Leistungsdatum; alle übrigen Regeln gelten, damit aus dem Angebot später
        // eine gültige Rechnung werden kann
        var isOffer = invoice.DocumentType == DocumentType.Offer;
        var numberName = CorrectionTexts.NumberName(invoice.DocumentType);
        var dateName = CorrectionTexts.DateLabel(invoice.DocumentType);

        // --- Kopf ---
        if (string.IsNullOrWhiteSpace(invoice.Number))
            Error(nameof(invoice.Number), $"Die {numberName} fehlt.");
        else if (invoice.Number.Trim().Length > MaxNumberLength)
            Error(nameof(invoice.Number), $"Die {numberName} darf höchstens {MaxNumberLength} Zeichen lang sein.");
        else if (!NumberPattern().IsMatch(invoice.Number.Trim()))
            Error(nameof(invoice.Number), $"Die {numberName} darf nur Buchstaben (A–Z ohne Umlaute), Ziffern, Leerzeichen und - _ . / enthalten.");

        ValidateTexts(invoice, sender, Error);
        if (invoice.InvoiceDate == default)
            Error(nameof(invoice.InvoiceDate), $"Das {dateName} fehlt.");

        bool hasPeriod = invoice.ServicePeriodStart is not null || invoice.ServicePeriodEnd is not null;
        if (isOffer)
        {
            if (invoice.ValidUntil is { } validUntil && invoice.InvoiceDate != default && validUntil < invoice.InvoiceDate)
                Error(nameof(invoice.ValidUntil), "„Gültig bis“ liegt vor dem Angebotsdatum.");
        }
        else if (invoice.ServiceDate is null && !hasPeriod)
            Error(nameof(invoice.ServiceDate), "Leistungsdatum oder Leistungszeitraum angeben (§ 14 Abs. 4 Nr. 6 UStG).");
        if (hasPeriod && !isOffer)
        {
            // PDF zeigte dann nur das Datum, das XML beides – eindeutig nur eines von beiden
            if (invoice.ServiceDate is not null)
                Error(nameof(invoice.ServiceDate), "Entweder Leistungsdatum oder Leistungszeitraum angeben, nicht beides.");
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
        if (!string.IsNullOrWhiteSpace(sender.VatId) && !VatIdFormat.IsValid(sender.VatId))
            Error("Sender.VatId", $"Absendefirma: Die USt-IdNr. „{sender.VatId.Trim()}“ ist ungültig (Länderkennung und 2–12 Buchstaben/Ziffern, z. B. DE123456789; BR-CO-09).");

        // --- Empfänger ---
        ValidateAddress(invoice.Recipient.Address, "Recipient.Address", "Empfänger", Error);
        if (!string.IsNullOrWhiteSpace(invoice.Recipient.VatId) && !VatIdFormat.IsValid(invoice.Recipient.VatId))
            Error("Recipient.VatId", $"Empfänger: Die USt-IdNr. „{invoice.Recipient.VatId.Trim()}“ ist ungültig (Länderkennung und 2–12 Buchstaben/Ziffern, z. B. ATU12345678; BR-CO-09).");
        if (invoice.DeliveryAddress is { } delivery)
            ValidateAddress(delivery, "DeliveryAddress", "Lieferanschrift", Error);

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

        if (issues.Count == 0)
        {
            try
            {
                if (InvoiceCalculator.Calculate(invoice).DuePayable <= 0m)
                    Error(nameof(invoice.Lines), $"Der {(isOffer ? "Angebotsbetrag" : "Rechnungsbetrag")} muss größer als 0 sein.");
            }
            catch (OverflowException)
            {
                Error(nameof(invoice.Lines), "Die Beträge sind zu groß.");
            }
        }

        // Hinweise erst nach den Fehlern: die Betragsprüfung oben setzt „keine Fehler“ voraus
        issues.AddRange(Warnings(invoice, today));
        return issues;
    }

    /// <summary>Nicht blockierende Plausibilitätshinweise (Steuersatz, Fälligkeit, Rechnungsdatum).</summary>
    private static List<ValidationIssue> Warnings(Invoice invoice, DateOnly? today)
    {
        var warnings = new List<ValidationIssue>();
        void Warning(string field, string message) => warnings.Add(new(field, message, IssueSeverity.Warning));

        for (int i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            if (line.TaxCategory == TaxCategory.S && line.TaxRate > UsualMaxTaxRate && line.TaxRate < 100m)
                Warning($"Lines[{i}].TaxRate",
                    $"Position {i + 1}: Der Steuersatz von {line.TaxRate.ToString("0.##", De)} % ist ungewöhnlich hoch – bitte prüfen.");
        }

        if (invoice.InvoiceDate == default) return warnings;
        var dateName = CorrectionTexts.DateLabel(invoice.DocumentType);
        if (invoice.DueDate is { } due && due < invoice.InvoiceDate)
            Warning(nameof(invoice.DueDate), "Das Fälligkeitsdatum liegt vor dem Rechnungsdatum – bitte prüfen.");
        if (today is { } t)
        {
            if (invoice.InvoiceDate < t.AddYears(-1))
                Warning(nameof(invoice.InvoiceDate), $"Das {dateName} liegt mehr als ein Jahr zurück – bitte prüfen.");
            else if (invoice.InvoiceDate > t.AddDays(MaxDaysInFuture))
                Warning(nameof(invoice.InvoiceDate), $"Das {dateName} liegt mehr als {MaxDaysInFuture} Tage in der Zukunft – bitte prüfen.");
        }
        return warnings;
    }

    /// <summary>
    /// <c>true</c>, wenn der Text nur in XML 1.0 erlaubte Zeichen enthält (gültige Surrogatpaare eingeschlossen).
    /// Steuerzeichen wie U+000B (aus Word kopiert) lassen die XML-Erzeugung scheitern.
    /// </summary>
    public static bool IsXmlText(string? text)
    {
        if (text is null) return true;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (XmlConvert.IsXmlChar(c)) continue;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                i++;
                continue;
            }
            return false;
        }
        return true;
    }

    /// <summary>Sicherheitsnetz: Die Maske bereinigt Steuerzeichen still, hier wird zusätzlich jedes Textfeld geprüft.</summary>
    private static void ValidateTexts(Invoice invoice, SenderCompany sender, Action<string, string> error)
    {
        var texts = new List<(string Field, string Label, string? Value)>
        {
            (nameof(invoice.OrderNumber), "Bestellnummer", invoice.OrderNumber),
            (nameof(invoice.BuyerReference), "Käuferreferenz", invoice.BuyerReference),
            (nameof(invoice.ContactPerson), "Ansprechpartner", invoice.ContactPerson),
            (nameof(invoice.SellerOrderReference), "Unsere Auftragsnummer", invoice.SellerOrderReference),
            (nameof(invoice.IntroText), "Einleitung", invoice.IntroText),
            ("Recipient.CustomerNumber", "Empfänger: Kundennummer", invoice.Recipient.CustomerNumber),
            (nameof(invoice.CorrectedInvoiceNumber), "Nummer der Ursprungsrechnung", invoice.CorrectedInvoiceNumber),
            (nameof(invoice.PaymentTerms), "Zahlungsbedingungen", invoice.PaymentTerms),
            (nameof(invoice.FreeText), "Freitext", invoice.FreeText),
            ("Recipient.VatId", "Empfänger: USt-IdNr.", invoice.Recipient.VatId),
            ("Recipient.DefaultContact", "Empfänger: Ansprechpartner", invoice.Recipient.DefaultContact),
            ("Recipient.ElectronicAddress", "Empfänger: E-Mail", invoice.Recipient.ElectronicAddress),
            ("Sender.ShortName", "Absendefirma: Kurzname", sender.ShortName),
            ("Sender.VatId", "Absendefirma: USt-IdNr.", sender.VatId),
            ("Sender.TaxNumber", "Absendefirma: Steuernummer", sender.TaxNumber),
            ("Sender.CommercialRegister", "Absendefirma: Handelsregister", sender.CommercialRegister),
            ("Sender.Iban", "Absendefirma: IBAN", sender.Iban),
            ("Sender.Bic", "Absendefirma: BIC", sender.Bic),
            ("Sender.BankName", "Absendefirma: Bank", sender.BankName),
            ("Sender.ContactName", "Absendefirma: Ansprechpartner", sender.ContactName),
            ("Sender.ContactPhone", "Absendefirma: Telefon", sender.ContactPhone),
            ("Sender.ContactEmail", "Absendefirma: E-Mail", sender.ContactEmail),
            ("Sender.ElectronicAddress", "Absendefirma: elektronische Adresse", sender.ElectronicAddress),
        };
        AddAddress(sender.Address, "Sender.Address", "Absendefirma");
        AddAddress(invoice.Recipient.Address, "Recipient.Address", "Empfänger");
        if (invoice.DeliveryAddress is { } delivery) AddAddress(delivery, "DeliveryAddress", "Lieferanschrift");
        for (int i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            texts.Add(($"Lines[{i}].Name", $"Position {i + 1}: Bezeichnung", line.Name));
            texts.Add(($"Lines[{i}].Description", $"Position {i + 1}: Beschreibung", line.Description));
            texts.Add(($"Lines[{i}].UnitKey", $"Position {i + 1}: Einheit", line.UnitKey));
            texts.Add(($"Lines[{i}].ExemptionReason", $"Position {i + 1}: Hinweis zur Steuerbefreiung", line.ExemptionReason));
        }

        foreach (var (field, label, value) in texts)
        {
            if (!IsXmlText(value))
                error(field, $"{label}: Der Text enthält unzulässige Steuerzeichen (z. B. aus Word kopiert). Bitte das Feld neu eingeben.");
        }

        void AddAddress(Address a, string field, string label)
        {
            texts.Add(($"{field}.Name", $"{label}: Name", a.Name));
            texts.Add(($"{field}.Line2", $"{label}: Zusatzzeile", a.Line2));
            texts.Add(($"{field}.Street", $"{label}: Straße", a.Street));
            texts.Add(($"{field}.Postcode", $"{label}: PLZ", a.Postcode));
            texts.Add(($"{field}.City", $"{label}: Ort", a.City));
            texts.Add(($"{field}.CountryCode", $"{label}: Ländercode", a.CountryCode));
        }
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

        if (line.UnitPrice < 0m)
            error($"{field}.UnitPrice", $"{label}: Der Preis darf nicht negativ sein.");
        else if (Money.DecimalPlaces(line.UnitPrice) > MaxPriceDecimals)
            error($"{field}.UnitPrice", $"{label}: Höchstens {MaxPriceDecimals} Nachkommastellen beim Preis.");
        else if (!WithinLineLimit(line))
            error($"{field}.UnitPrice", $"{label}: Der Positionswert darf höchstens {MaxLineGross.ToString("N2", De)} € betragen.");

        if (line.TaxCategory == TaxCategory.S)
        {
            if (line.TaxRate <= 0m || line.TaxRate >= 100m)
                error($"{field}.TaxRate", $"{label}: Bei steuerpflichtigen Positionen muss ein Steuersatz über 0 % angegeben sein.");
            else if (Money.DecimalPlaces(line.TaxRate) > MaxTaxRateDecimals)
                error($"{field}.TaxRate", $"{label}: Höchstens {MaxTaxRateDecimals} Nachkommastellen beim Steuersatz.");
        }
        else
        {
            if (line.TaxRate != 0m)
                error($"{field}.TaxRate", $"{label}: Bei dieser Steuerkategorie beträgt der Steuersatz 0 %.");
            if (string.IsNullOrWhiteSpace(line.ExemptionReason))
                error($"{field}.ExemptionReason", $"{label}: Der Hinweis zur Steuerbefreiung fehlt.");
        }
    }

    /// <summary>Brutto der Position (Menge × Preis) ≤ <see cref="MaxLineGross"/>; ein Überlauf zählt als zu groß.</summary>
    private static bool WithinLineLimit(InvoiceLine line)
    {
        try { return Math.Abs(Money.Round2(line.Quantity * line.UnitPrice)) <= MaxLineGross; }
        catch (OverflowException) { return false; }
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
