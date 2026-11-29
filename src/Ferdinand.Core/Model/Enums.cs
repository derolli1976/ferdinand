namespace Ferdinand.Core.Model;

/// <summary>Umsatzsteuerkategorie nach EN 16931 (UNTDID 5305), Teilmenge für dieses Tool.</summary>
public enum TaxCategory
{
    /// <summary>Regelsatz / ermäßigter Satz.</summary>
    S,
    /// <summary>Steuerbefreit.</summary>
    E,
    /// <summary>Reverse Charge – Steuerschuldnerschaft des Leistungsempfängers.</summary>
    AE,
    /// <summary>Innergemeinschaftliche Lieferung/Leistung.</summary>
    K,
    /// <summary>Ausfuhr in ein Drittland.</summary>
    G,
    /// <summary>Nicht steuerbar.</summary>
    O,
}

/// <summary>Art des Belegs.</summary>
public enum InvoiceKind
{
    /// <summary>Rechnung (Typ 380).</summary>
    Invoice,
    /// <summary>
    /// Rechnungskorrektur oder Storno einer eigenen Rechnung (Typ 381, positive Beträge, Bezug auf Ursprungsrechnung).
    /// Storno vs. Teilkorrektur: <see cref="Invoice.IsCancellation"/>.
    /// </summary>
    Correction,
}

/// <summary>Stand der Korrekturen einer Rechnung (nur finalisierte Korrekturen zählen).</summary>
public enum CorrectionState
{
    None,
    /// <summary>Teilweise korrigiert.</summary>
    Partial,
    /// <summary>Durch Teilkorrekturen vollständig korrigiert.</summary>
    FullyCorrected,
    /// <summary>Storniert.</summary>
    Cancelled,
}

/// <summary>
/// Bearbeitungsstand. Bei Angeboten: Entwurf, erstellt (<see cref="Finalized"/>, PDF erzeugt und gesperrt), versendet.
/// Die Prüfung vor dem Finalisieren ist kein eigener Status: Rechnungen zur Prüfung oder freigegeben bleiben Entwürfe
/// (<see cref="ReviewStatus"/>).
/// </summary>
public enum InvoiceStatus
{
    Draft,
    Finalized,
    Sent,
}

/// <summary>Belegart (Spalte <c>document_type</c>): Rechnung (mit E-Rechnung) oder Angebot (nur PDF).</summary>
public enum DocumentType
{
    Invoice,
    Offer,
}

/// <summary>
/// Prüfung einer Rechnung vor dem Finalisieren (Vier-Augen-Prinzip). Nur bei Entwürfen von Bedeutung; der Entwurf
/// bleibt dabei änderbar.
/// </summary>
public enum ReviewStatus
{
    /// <summary>Keine Prüfung angefordert (normaler Entwurf).</summary>
    None,
    /// <summary>Zur Prüfung eingereicht.</summary>
    InReview,
    /// <summary>
    /// Freigegeben – gilt nur für den Stand mit <see cref="Invoice.ApprovedFingerprint"/>; jede Änderung macht daraus
    /// wieder „zur Prüfung“.
    /// </summary>
    Approved,
}

/// <summary>Entscheidung des Kunden über ein erstelltes Angebot (von Hand gesetzt).</summary>
public enum OfferDecision
{
    None,
    Accepted,
    Rejected,
}

/// <summary>
/// Preisart der Einzelpreise einer Rechnung. Eingestellt je Absendefirma; jede Rechnung speichert die Preisart, mit der
/// sie erfasst wurde – ein späterer Wechsel ändert bestehende Rechnungen nicht. Im JSON (Stammdaten der Absendefirma) als Text gespeichert.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<PriceMode>))]
public enum PriceMode
{
    /// <summary>Bruttopreise (inkl. USt): Die Steuer wird herausgerechnet, der Zahlbetrag entspricht dem erfassten Brutto.</summary>
    Gross,
    /// <summary>Nettopreise (zzgl. USt): Die Steuer wird je Steuersatz auf die Nettosumme aufgeschlagen.</summary>
    Net,
}
