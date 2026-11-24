using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data;

/// <summary>Verlustfreie Text-Konvertierung für SQLite (invariante Kultur, ISO-Datumsformate).</summary>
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

    /// <summary>
    /// Suchmuster „enthält“ für <c>LIKE … ESCAPE '\'</c>: <c>\</c>, <c>%</c> und <c>_</c> im Suchbegriff werden maskiert
    /// und gelten damit wörtlich (die Suche nach „RE_1“ findet nicht „RE-1“).
    /// </summary>
    public static string LikeContains(string? term) =>
        "%" + (term ?? "").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>
    /// SQL-Ausdruck für die chronologische Sortierung eines gespeicherten Zeitstempels (<see cref="Time(DateTimeOffset?)"/>,
    /// ISO 8601 mit Offset). Als Text sortiert wäre die Reihenfolge um die Zeitumstellung falsch (02:30+02:00 liegt vor
    /// 02:10+01:00); <c>julianday</c> rechnet den Offset ein.
    /// </summary>
    public static string Chronological(string column) => $"julianday({column})";
}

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

/// <summary>Der Ablagepfad ist bereits einer anderen finalisierten Rechnung zugeordnet (UNIQUE-Index, Schema v3).</summary>
public sealed class DuplicatePdfPathException(string pdfPath, Exception? inner = null)
    : InvalidOperationException($"In der Ablage ist bereits eine finalisierte Rechnung unter „{pdfPath}“ eingetragen.", inner)
{
    public string PdfPath { get; } = pdfPath;
}

internal static class SqliteErrors
{
    private const int Constraint = 19;

    public static bool IsLocked(SqliteException ex) => ex.SqliteErrorCode == Constraint && ex.Message.Contains("invoice_locked");

    public static bool IsDuplicateNumber(SqliteException ex) =>
        ex.SqliteErrorCode == Constraint && ex.Message.Contains("invoices.sender_id, invoices.number");

    public static bool IsDuplicatePdfPath(SqliteException ex) =>
        ex.SqliteErrorCode == Constraint && ex.Message.Contains("invoices.pdf_path");
}
