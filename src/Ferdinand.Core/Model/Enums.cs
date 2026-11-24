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

public enum InvoiceStatus
{
    Draft,
    Finalized,
    Sent,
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
