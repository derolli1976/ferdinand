using System.Globalization;
using System.Text.RegularExpressions;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Übersetzt Einträge des Bearbeitungsprotokolls für die Anzeige: Aktionen, Feldschlüssel (z. B. <c>Lines[0].Quantity</c>
/// → „Position 1 – Menge“) und Werte (Datum, Zahlen, Auswahlwerte). Unbekannte Felder erscheinen mit ihrem Schlüssel.
/// </summary>
public static partial class AuditTexts
{
    /// <param name="offer">Der Eintrag gehört zu einem Angebot (Angebote stehen im Protokoll als Art „Rechnung“, Konzept 12).</param>
    public static string Entity(AuditEntity entity, bool offer = false) => entity switch
    {
        AuditEntity.Invoice => offer ? "Angebot" : "Rechnung",
        AuditEntity.Sender => "Absendefirma",
        AuditEntity.Recipient => "Empfänger",
        _ => "Einstellung",
    };

    /// <param name="offer">Angebot: „erstellt“ statt „finalisiert“.</param>
    public static string Action(string action, bool offer = false) => action switch
    {
        AuditActions.Finalized when offer => "erstellt",
        AuditActions.Created => "angelegt",
        AuditActions.Duplicated => "als Kopie angelegt",
        AuditActions.CancellationCreated => "Storno angelegt",
        AuditActions.CorrectionCreated => "Rechnungskorrektur angelegt",
        AuditActions.ExternalCorrectionCreated => "Korrektur zu einer Altrechnung angelegt",
        AuditActions.Updated => "geändert",
        AuditActions.Deleted => "gelöscht",
        AuditActions.Finalized => "finalisiert",
        AuditActions.Sent => "als versendet markiert",
        AuditActions.FileRestored => "Datei in der Ablage wiederhergestellt",
        AuditActions.TemplateSet => "Briefbogen hochgeladen",
        AuditActions.TemplateRemoved => "Briefbogen entfernt",
        AuditActions.LayoutChanged => "Layout geändert",
        AuditActions.SettingChanged => "Einstellung geändert",
        AuditActions.ReviewSubmitted => "zur Prüfung eingereicht",
        AuditActions.ReviewApproved => "freigegeben",
        AuditActions.ReviewRejected => "zurückgewiesen",
        AuditActions.InvoiceFromOfferCreated => "aus Angebot angelegt",
        AuditActions.OfferDecisionChanged => "Entscheidung des Kunden festgehalten",
        AuditActions.ReviewWithdrawn => "Freigabe zurückgenommen (Bankverbindung oder Steuerdaten der Absendefirma geändert)",
        _ => action,
    };

    private static readonly Dictionary<string, string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        // Rechnung
        ["Number"] = "Rechnungsnummer", ["InvoiceDate"] = "Rechnungsdatum", ["ServiceDate"] = "Leistungsdatum",
        ["ServicePeriodStart"] = "Leistungszeitraum von", ["ServicePeriodEnd"] = "Leistungszeitraum bis",
        ["OrderNumber"] = "Bestellnummer", ["BuyerReference"] = "Ihre Referenz", ["ContactPerson"] = "Ansprechpartner",
        ["SellerOrderReference"] = "Unsere Auftragsnummer", ["DocumentType"] = "Belegart", ["ValidUntil"] = "Gültig bis",
        ["IntroText"] = "Einleitung", ["OfferId"] = "Angebot", ["OfferNumber"] = "Aus Angebot", ["OfferDecision"] = "Entscheidung", ["ReviewStatus"] = "Prüfstatus",
        ["ReviewNote"] = "Prüfvermerk", ["RequireReview"] = "Rechnungen prüfen lassen",
        ["PaymentTerms"] = "Zahlungsbedingungen", ["DueDate"] = "Fällig am", ["FreeText"] = "Freitext", ["PriceMode"] = "Preisart",
        ["SenderId"] = "Absendefirma", ["RecipientId"] = "Empfänger aus dem Stamm", ["Kind"] = "Art",
        ["CorrectedInvoiceId"] = "Bezug (Ursprungsrechnung)", ["IsCancellation"] = "Storno",
        ["CorrectedInvoiceNumber"] = "Nummer der Ursprungsrechnung", ["CorrectedInvoiceDate"] = "Datum der Ursprungsrechnung",
        ["Source"] = "Kopie von", ["GrossTotal"] = "Zahlbetrag", ["PdfSha256"] = "Prüfsumme (SHA-256)", ["PdfPath"] = "Ablage",
        ["PdfInDatabase"] = "PDF in der Datenbank", ["SentAt"] = "Versendet am",
        // Positionen
        ["Name"] = "Bezeichnung", ["Description"] = "Beschreibung", ["Quantity"] = "Menge", ["UnitKey"] = "Einheit",
        ["UnitPrice"] = "Einzelpreis", ["TaxCategory"] = "Umsatzsteuer", ["TaxRate"] = "Steuersatz", ["ExemptionReason"] = "Hinweis",
        // Anschrift und Stammdaten
        ["Address.Name"] = "Name", ["Address.Line2"] = "Zusatz", ["Address.Street"] = "Straße", ["Address.Postcode"] = "PLZ",
        ["Address.City"] = "Ort", ["Address.CountryCode"] = "Land", ["CustomerNumber"] = "Kundennummer", ["VatId"] = "USt-IdNr.",
        ["DefaultContact"] = "Ansprechpartner", ["ElectronicAddress"] = "Rechnungs-E-Mail", ["ShortName"] = "Kurzname",
        ["TaxNumber"] = "Steuernummer", ["CommercialRegister"] = "Handelsregister", ["Iban"] = "IBAN", ["Bic"] = "BIC",
        ["BankName"] = "Bank", ["ContactName"] = "Kontakt", ["ContactPhone"] = "Telefon", ["ContactEmail"] = "E-Mail",
        // Briefbogen, Einstellungen
        ["Template.FileName"] = "Briefbogen", ["Template.Size"] = "Briefbogen – Größe", ["Template.Sha256"] = "Briefbogen – Prüfsumme",
        ["admin_pin"] = "Admin-PIN", ["pdf_storage"] = "PDF-Ablage",
    };

    private static readonly Dictionary<string, string> LayoutFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SenderLine"] = "Absenderzeile", ["Address"] = "Anschriftfeld", ["Info"] = "Informationsblock", ["Body"] = "Rechnungsinhalt",
        ["BodyBottom"] = "Untere Grenze", ["FontFamily"] = "Schrift", ["FontSize"] = "Schriftgröße",
        ["PrintSenderLine"] = "Absenderzeile drucken", ["PrintSellerTaxId"] = "USt-IdNr. im Informationsblock",
        ["X"] = "X", ["Y"] = "Y", ["Width"] = "Breite",
        ["Kind"] = "Aufbau", ["SmallFontSize"] = "kleine Schrift", ["TitleFontSize"] = "Schriftgröße Titel",
        ["TotalFontSize"] = "Schriftgröße Endbetrag", ["TotalBold"] = "Endbetrag fett", ["SmallTotalDetails"] = "Netto und Steuer klein",
        ["LineSpacing"] = "Zeilenabstand", ["TitleColor"] = "Farbe Titel", ["TitleUppercase"] = "Titel in Großbuchstaben",
        ["NumberInTitle"] = "Nummer hinter dem Titel", ["ValueIndent"] = "Einzug Nummer und Werte", ["LineColor"] = "Farbe Linien",
        ["ShowCustomerNumber"] = "Kundennummer anzeigen", ["ShowDueDate"] = "Fälligkeit anzeigen", ["ShowPriceNote"] = "Hinweis Preisart",
        ["ShowTaxColumn"] = "Spalte USt", ["BoldItemName"] = "Bezeichnung fett", ["LongDate"] = "Datum ausgeschrieben",
        ["QuantityInPieces"] = "Menge in Stück", ["PaymentTermsAtBottom"] = "Zahlungsbedingungen unten", ["Currency"] = "Währungszeichen",
        ["Labels"] = "Beschriftung", ["OrderNumber"] = "Bestellnummer", ["BuyerReference"] = "Referenz", ["ServiceDate"] = "Leistungsdatum",
        ["SellerVatId"] = "eigene USt-IdNr.", ["ContactPrefix"] = "zu Händen", ["PositionHeader"] = "Spalte Position",
        ["NameHeader"] = "Spalte Bezeichnung", ["QuantityHeader"] = "Spalte Menge", ["TaxHeader"] = "Spalte USt",
        ["UnitPriceHeader"] = "Spalte Einzelpreis", ["TotalHeader"] = "Spalte Gesamt", ["GrandTotal"] = "Endbetrag",
        ["NetTotal"] = "Nettobetrag", ["TaxLine"] = "Steuerzeile", ["SellerOrderReference"] = "Unsere Auftragsnummer",
        ["OfferReference"] = "Unser Angebot",
    };

    [GeneratedRegex(@"^Lines\[(?<i>\d+)\]\.(?<f>.+)$")]
    private static partial Regex LinePattern();

    /// <summary>Feldnamen, die bei Angeboten anders heißen.</summary>
    private static readonly Dictionary<string, string> OfferFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Number"] = "Angebotsnummer", ["InvoiceDate"] = "Angebotsdatum", ["FreeText"] = "Schlusstext", ["GrossTotal"] = "Gesamtbetrag",
    };

    /// <summary>Deutscher Feldname zu einem Schlüssel; unbekannte Schlüssel unverändert.</summary>
    /// <param name="offer">Feldnamen eines Angebots (z. B. „Angebotsnummer“).</param>
    public static string Field(string key, bool offer = false)
    {
        if (offer && OfferFields.TryGetValue(key, out var offerLabel)) return offerLabel;
        if (Fields.TryGetValue(key, out var label)) return label;
        if (LinePattern().Match(key) is { Success: true } line)
            return $"Position {int.Parse(line.Groups["i"].Value, CultureInfo.InvariantCulture) + 1} – {Field(line.Groups["f"].Value)}";
        if (key.StartsWith("Recipient.", StringComparison.Ordinal)) return "Empfänger – " + Field(key["Recipient.".Length..]);
        if (key.StartsWith("DeliveryAddress.", StringComparison.Ordinal)) return "Lieferanschrift – " + Field("Address." + key["DeliveryAddress.".Length..]);
        if (key.StartsWith("Layout.", StringComparison.Ordinal))
            return "Layout – " + string.Join(" ", key["Layout.".Length..].Split('.').Select(p => LayoutFields.GetValueOrDefault(p, p)));
        return key;
    }

    /// <summary>Lesbarer Wert; <paramref name="senderName"/> löst die Id einer Absendefirma auf.</summary>
    public static string Value(string key, string? value, Func<long, string?>? senderName = null)
    {
        if (value is null) return "–";
        var field = LinePattern().Match(key) is { Success: true } line ? line.Groups["f"].Value : key;
        switch (field)
        {
            case "PriceMode" when Enum.TryParse<PriceMode>(value, out var mode):
                return mode == PriceMode.Net ? "netto" : "brutto";
            case "TaxCategory" when Enum.TryParse<TaxCategory>(value, out var category):
                return TaxTexts.Label(category);
            case "UnitKey":
                return Units.Find(value)?.Label ?? value;
            case "Kind":
                return value == nameof(InvoiceKind.Correction) ? "Korrektur" : "Rechnung";
            case "SenderId" when senderName is not null && long.TryParse(value, out var id):
                return senderName(id) ?? value;
            case "GrossTotal" or "UnitPrice" when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount):
                return De.Euro(amount);
            case "Quantity" or "TaxRate" when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number):
                return De.Number(number) + (field == "TaxRate" ? " %" : "");
            case "Template.Size" when long.TryParse(value, out var bytes):
                return bytes.ToString("N0", De.Culture) + " Byte";
            case "DocumentType":
                return value == nameof(DocumentType.Offer) ? "Angebot" : "Rechnung";
            case "ReviewStatus":
                return value switch { nameof(ReviewStatus.InReview) => "zur Prüfung", nameof(ReviewStatus.Approved) => "freigegeben", _ => "–" };
            case "OfferDecision":
                return value switch { nameof(OfferDecision.Accepted) => "angenommen", nameof(OfferDecision.Rejected) => "abgelehnt", _ => "–" };
            case "Layout.Kind":
                return value == "ReferenceLine" ? "Bezugszeile" : "Informationsblock";
            case "pdf_storage":
                return value switch { "database_only" => "nur Datenbank", "database_and_file" => "Datenbank und Datei", _ => value };
        }
        if (value is "true" or "false") return value == "true" ? "ja" : "nein";
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return De.Date(date);
        if (value.Length > 19 && value[10] == 'T'
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
            return Time(time);
        return value;
    }

    /// <summary>Zeitpunkt in Ortszeit, z. B. „26.11.2026, 14:32“.</summary>
    public static string Time(DateTimeOffset value) => value.ToLocalTime().ToString("dd.MM.yyyy, HH:mm", De.Culture);

    /// <summary>Eine Änderung als Zeile, z. B. „Position 1 – Menge: 25 → 30“ (bei Anlage ohne alten Wert nur „Feld: neu“).</summary>
    public static string Change(AuditChange change, Func<long, string?>? senderName = null, bool offer = false)
    {
        var field = Field(change.Field, offer);
        var @new = Value(change.Field, change.New, senderName);
        return change.Old is null
            ? $"{field}: {@new}"
            : $"{field}: {Value(change.Field, change.Old, senderName)} → {@new}";
    }

    /// <summary>Benutzer ohne Domäne, z. B. „mmuster“ (Spalte der Rechnungsliste).</summary>
    public static string ShortUser(string userName) => userName[(userName.LastIndexOf('\\') + 1)..];
}
