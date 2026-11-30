using System.Globalization;

namespace Ferdinand.Output.Lists;

/// <summary>
/// Eine Zeile der exportierten Rechnungsliste. Beträge mit Vorzeichen: Korrekturen und Stornos negativ, damit die
/// Summen stimmen (wie die offene Summe in der Statusleiste). Angebote stehen in der Liste, zählen aber nicht zu den
/// Summen.
/// </summary>
/// <param name="Note">Vermerk: Korrekturstand einer Rechnung (z. B. „storniert“) bzw. Stand eines Angebots (z. B. „angenommen“).</param>
public sealed record InvoiceListEntry(
    string Number, string Kind, DateOnly InvoiceDate, string Sender, string? CustomerNumber, string Recipient,
    decimal Net, decimal Tax, decimal Gross, string Status, string Note, DateOnly? SentAt, bool IsOffer = false)
{
    /// <summary>Spalte „Belegart“.</summary>
    public string DocumentType => IsOffer ? InvoiceListFormat.OfferType : InvoiceListFormat.InvoiceType;
}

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

    /// <summary>Belegarten in der Spalte „Belegart“ (die Summen in Excel zählen nur <see cref="InvoiceType"/>).</summary>
    public const string InvoiceType = "Rechnung", OfferType = "Angebot";

    /// <summary>Spaltenköpfe (Excel und PDF).</summary>
    public static readonly string[] Headers =
        ["Nummer", "Belegart", "Art", "Datum", "Firma", "Kundennr.", "Empfänger", "Netto", "USt", "Brutto", "Status", "Vermerk", "Versendet am"];

    /// <summary>Text der Summenzeile, z. B. „Summe (3 Rechnungen, ohne 2 Angebote)“.</summary>
    public static string SumLabel(IReadOnlyList<InvoiceListEntry> entries)
    {
        var invoices = entries.Count(e => !e.IsOffer);
        var offers = entries.Count - invoices;
        var text = $"Summe ({invoices} {(invoices == 1 ? "Rechnung" : "Rechnungen")}";
        return text + (offers == 0 ? ")" : $", ohne {offers} {(offers == 1 ? "Angebot" : "Angebote")})");
    }
}
