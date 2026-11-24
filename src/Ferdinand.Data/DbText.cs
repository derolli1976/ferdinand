using System.Globalization;
using System.Text.Json;

namespace Ferdinand.Data;

/// <summary>Verlustfreie Text-Konvertierung für die Datenbank (invariante Kultur, ISO-Datumsformate).</summary>
internal static class DbText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string Dec(decimal value) => value.ToString(Inv);
    public static decimal Dec(string value) => decimal.Parse(value, NumberStyles.Number, Inv);

    public static string? Date(DateOnly? value) => value?.ToString("yyyy-MM-dd", Inv);
    public static DateOnly? Date(string? value) => value is null ? null : DateOnly.ParseExact(value, "yyyy-MM-dd", Inv);

    public static string? Time(DateTimeOffset? value) => value?.ToString("O", Inv);
    public static DateTimeOffset? Time(string? value) =>
        value is null ? null : DateTimeOffset.ParseExact(value, "O", Inv, DateTimeStyles.RoundtripKind);

    public static string? ToJson<T>(T? value) where T : class => value is null ? null : JsonSerializer.Serialize(value, Json);
    public static T? FromJson<T>(string? json) where T : class => json is null ? null : JsonSerializer.Deserialize<T>(json, Json);

    public static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>
/// Der Datensatz wurde seit dem Laden in einer anderen Sitzung geändert (Mehrbenutzerbetrieb); es wurde nichts
/// gespeichert. Die Oberfläche bietet „neu laden“ oder „weiter bearbeiten“ an, kein Überschreiben.
/// </summary>
public sealed class ConcurrencyConflictException(string message) : InvalidOperationException(message);

/// <summary>
/// Der Datensatz existiert nicht (mehr), z. B. weil er in einer anderen Sitzung gelöscht wurde. Abgeleitet von
/// <see cref="KeyNotFoundException"/>, wie es die Repositories bisher für fehlende Datensätze werfen.
/// </summary>
public sealed class RecordDeletedException(string message) : KeyNotFoundException(message);

/// <summary>Die Rechnung ist finalisiert und darf nicht mehr geändert oder gelöscht werden.</summary>
public sealed class InvoiceLockedException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>
/// Beim Sperren stimmt der Entwurf nicht mehr mit dem erzeugten Dokument überein oder die Korrekturgrenze ist
/// inzwischen überschritten (gleichzeitige Änderung). Es wurde nichts gespeichert.
/// </summary>
public sealed class FinalizeConflictException(string message) : InvalidOperationException(message);

/// <summary>Die Rechnungsnummer ist für diese Absendefirma bereits vergeben.</summary>
public sealed class DuplicateInvoiceNumberException(string number, Exception? inner = null)
    : InvalidOperationException($"Die Rechnungsnummer „{number}“ ist für diese Absendefirma bereits vergeben.", inner)
{
    public string Number { get; } = number;
}

/// <summary>Der Ablagepfad ist bereits einer anderen finalisierten Rechnung zugeordnet (eindeutiger Index <c>ux_invoices_pdf_path</c>).</summary>
public sealed class DuplicatePdfPathException(string pdfPath, Exception? inner = null)
    : InvalidOperationException($"In der Ablage ist bereits eine finalisierte Rechnung unter „{pdfPath}“ eingetragen.", inner)
{
    public string PdfPath { get; } = pdfPath;
}
