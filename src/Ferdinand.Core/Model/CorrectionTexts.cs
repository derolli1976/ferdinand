namespace Ferdinand.Core.Model;

/// <summary>
/// Bezeichnungen der Belegarten an einer Stelle (PDF, Maske, Liste). Bewusst nie „Gutschrift“ – das bedeutet im
/// deutschen Umsatzsteuerrecht Self-Billing (Abrechnung durch den Leistungsempfänger).
/// </summary>
public static class CorrectionTexts
{
    /// <summary>Vorbelegung der Zahlungsbedingungen einer Korrektur/eines Stornos (änderbar).</summary>
    public const string RefundNote = "Den Betrag erstatten wir Ihnen auf Ihr Konto bzw. verrechnen ihn mit offenen Rechnungen.";

    /// <summary>Titel auf dem PDF bzw. in der Maske.</summary>
    public static string Title(Invoice invoice) =>
        invoice.DocumentType == DocumentType.Offer ? Offer : Title(invoice.Kind, invoice.IsCancellation);

    /// <summary>Titel eines Angebots.</summary>
    public const string Offer = "Angebot";

    public static string Title(InvoiceKind kind, bool isCancellation) =>
        kind != InvoiceKind.Correction ? "Rechnung" : isCancellation ? "Stornorechnung" : "Rechnungskorrektur";

    /// <summary>Kurzbezeichnung für die Rechnungsliste.</summary>
    public static string Short(InvoiceKind kind, bool isCancellation) =>
        kind != InvoiceKind.Correction ? "Rechnung" : isCancellation ? "Storno" : "Korrektur";

    /// <summary>Beschriftung der Belegnummer im Informationsblock.</summary>
    public static string NumberLabel(Invoice invoice) =>
        invoice.DocumentType == DocumentType.Offer ? "Angebotsnr."
        : invoice.Kind != InvoiceKind.Correction ? "Rechnungsnr." : invoice.IsCancellation ? "Storno-Nr." : "Korrektur-Nr.";

    /// <summary>Bezeichnung der Belegnummer in Meldungen („Rechnungsnummer“ bzw. „Angebotsnummer“).</summary>
    public static string NumberName(DocumentType type) => type == DocumentType.Offer ? "Angebotsnummer" : "Rechnungsnummer";

    /// <summary>Beschriftung des Belegdatums („Rechnungsdatum“ bzw. „Angebotsdatum“).</summary>
    public static string DateLabel(DocumentType type) => type == DocumentType.Offer ? "Angebotsdatum" : "Rechnungsdatum";

    /// <summary>Letzte (fette) Zeile des Summenblocks. Ein Angebot nennt nie einen „Zahlbetrag“.</summary>
    public static string TotalLabel(Invoice invoice, bool withRounding) =>
        invoice.DocumentType == DocumentType.Offer ? "Gesamtbetrag"
        : invoice.Kind != InvoiceKind.Correction ? (withRounding ? "Zahlbetrag" : "Gesamtbetrag")
        : invoice.IsCancellation ? "Stornobetrag" : "Korrekturbetrag";

    /// <summary>Text für den Korrekturstand in der Rechnungsliste.</summary>
    public static string State(CorrectionState state) => state switch
    {
        CorrectionState.Partial => "teilweise korrigiert",
        CorrectionState.FullyCorrected => "vollständig korrigiert",
        CorrectionState.Cancelled => "storniert",
        _ => "",
    };
}
