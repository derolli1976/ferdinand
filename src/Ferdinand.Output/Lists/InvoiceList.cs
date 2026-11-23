using System.Globalization;

namespace Ferdinand.Output.Lists;

/// <summary>
/// Eine Zeile der exportierten Rechnungsliste. Beträge mit Vorzeichen: Korrekturen und Stornos negativ, damit die
/// Summen stimmen (wie die offene Summe in der Statusleiste).
/// </summary>
public sealed record InvoiceListEntry(
    string Number, string Kind, DateOnly InvoiceDate, string Sender, string? CustomerNumber, string Recipient,
    decimal Net, decimal Tax, decimal Gross, string Status, string Correction, DateOnly? SentAt);

/// <summary>Kopfangaben der Liste: Titel, Filterbeschreibung, Erstellungszeitpunkt.</summary>
/// <param name="Demo">Demo-Modus: Titel mit „DEMO“, in der PDF zusätzlich das Wasserzeichen.</param>
public sealed record InvoiceListInfo(string Title, string Filter, DateTime CreatedAt, bool Demo = false)
{
    /// <summary>Überschrift in PDF und Excel.</summary>
    public string Heading => Demo ? $"{Title} – DEMO (fiktive Daten)" : Title;

    public string Stand => "Stand: " + CreatedAt.ToString("dd.MM.yyyy HH:mm", InvoiceListFormat.Culture) + " Uhr";
}

internal static class InvoiceListFormat
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("de-DE");

    public static string Euro(decimal value) => value.ToString("N2", Culture) + " €";
    public static string Date(DateOnly? value) => value?.ToString("dd.MM.yyyy", Culture) ?? "";

    /// <summary>Spaltenköpfe (Excel und PDF).</summary>
    public static readonly string[] Headers =
        ["Nummer", "Art", "Datum", "Firma", "Kundennr.", "Empfänger", "Netto", "USt", "Brutto", "Status", "Korrektur", "Versendet am"];
}
