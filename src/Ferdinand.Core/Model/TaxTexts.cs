namespace Ferdinand.Core.Model;

/// <summary>Vorbelegungen für Steuerkategorien (in der Maske editierbar).</summary>
public static class TaxTexts
{
    public static string Label(TaxCategory category) => category switch
    {
        TaxCategory.S => "Steuerpflichtig",
        TaxCategory.E => "Steuerfrei",
        TaxCategory.AE => "Reverse Charge (§ 13b UStG)",
        TaxCategory.K => "Innergemeinschaftliche Lieferung",
        TaxCategory.G => "Ausfuhr (Drittland)",
        TaxCategory.O => "Nicht steuerbar",
        _ => category.ToString(),
    };

    /// <summary>Standardtext für den Befreiungsgrund (BT-120); bei S <c>null</c>.</summary>
    public static string? DefaultExemptionReason(TaxCategory category) => category switch
    {
        TaxCategory.E => "Steuerfrei gemäß § 4 UStG",
        TaxCategory.AE => "Steuerschuldnerschaft des Leistungsempfängers (§ 13b UStG)",
        TaxCategory.K => "Steuerfreie innergemeinschaftliche Lieferung (§ 4 Nr. 1b i. V. m. § 6a UStG)",
        TaxCategory.G => "Steuerfreie Ausfuhrlieferung (§ 4 Nr. 1a i. V. m. § 6 UStG)",
        TaxCategory.O => "Nicht im Inland steuerbare Leistung",
        _ => null,
    };

    /// <summary>VATEX-Code (BT-121) für das XML.</summary>
    public static string? ExemptionReasonCode(TaxCategory category) => category switch
    {
        TaxCategory.AE => "VATEX-EU-AE",
        TaxCategory.K => "VATEX-EU-IC",
        TaxCategory.G => "VATEX-EU-G",
        TaxCategory.O => "VATEX-EU-O",
        _ => null,
    };
}
