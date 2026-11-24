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
    public static string Title(Invoice invoice) => Title(invoice.Kind, invoice.IsCancellation);

    public static string Title(InvoiceKind kind, bool isCancellation) =>
        kind != InvoiceKind.Correction ? "Rechnung" : isCancellation ? "Stornorechnung" : "Rechnungskorrektur";

    /// <summary>Kurzbezeichnung für die Rechnungsliste.</summary>
    public static string Short(InvoiceKind kind, bool isCancellation) =>
        kind != InvoiceKind.Correction ? "Rechnung" : isCancellation ? "Storno" : "Korrektur";

    /// <summary>Beschriftung der Belegnummer im Informationsblock.</summary>
    public static string NumberLabel(Invoice invoice) =>
        invoice.Kind != InvoiceKind.Correction ? "Rechnungsnr." : invoice.IsCancellation ? "Storno-Nr." : "Korrektur-Nr.";

    /// <summary>Letzte (fette) Zeile des Summenblocks.</summary>
    public static string TotalLabel(Invoice invoice, bool withRounding) =>
        invoice.Kind != InvoiceKind.Correction ? (withRounding ? "Zahlbetrag" : "Gesamtbetrag")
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
