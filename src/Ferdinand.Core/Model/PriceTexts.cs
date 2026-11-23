namespace Ferdinand.Core.Model;

/// <summary>Bezeichnungen der Preisart an einer Stelle (Maske, Stammdaten, PDF, Prüfmeldungen).</summary>
public static class PriceTexts
{
    /// <summary>„brutto“ bzw. „netto“.</summary>
    public static string Adjective(PriceMode mode) => mode == PriceMode.Net ? "netto" : "brutto";

    /// <summary>„Bruttopreisen“ bzw. „Nettopreisen“ (Dativ Plural, „mit …“).</summary>
    public static string Plural(PriceMode mode) => mode == PriceMode.Net ? "Nettopreisen" : "Bruttopreisen";

    /// <summary>Auswahl in den Stammdaten der Absendefirma.</summary>
    public static string Label(PriceMode mode) => mode == PriceMode.Net
        ? "Nettopreise (zzgl. USt)"
        : "Bruttopreise (inkl. USt)";

    /// <summary>Hinweis über der Positionstabelle im PDF (nur bei steuerpflichtigen Positionen).</summary>
    public static string TableNote(PriceMode mode) => mode == PriceMode.Net
        ? "Einzelpreise und Positionswerte in Euro zzgl. Umsatzsteuer."
        : "Alle Beträge in Euro inkl. Umsatzsteuer.";

    /// <summary>Spaltenüberschrift des Einzelpreises im PDF.</summary>
    public static string UnitPriceHeader(PriceMode mode) => $"Einzelpreis {Adjective(mode)}";
}
