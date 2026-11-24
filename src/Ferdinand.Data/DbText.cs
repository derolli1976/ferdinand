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

/// <summary>Der Ablagepfad ist bereits einer anderen finalisierten Rechnung zugeordnet (eindeutiger Index <c>ux_invoices_pdf_path</c>).</summary>
public sealed class DuplicatePdfPathException(string pdfPath, Exception? inner = null)
    : InvalidOperationException($"In der Ablage ist bereits eine finalisierte Rechnung unter „{pdfPath}“ eingetragen.", inner)
{
    public string PdfPath { get; } = pdfPath;
}

/// <summary>
/// Auswertung von SQLite-Fehlern. SQLite meldet verletzte eindeutige Indizes mit den Spalten („UNIQUE constraint failed:
/// Tabelle.Spalte, …“), nicht mit dem Indexnamen; die Sperr-Trigger mit <see cref="LockedMessage"/>.
/// </summary>
internal static class SqliteErrors
{
    /// <summary>SQLite-Fehlercode SQLITE_CONSTRAINT (UNIQUE, CHECK, RAISE(ABORT) in Triggern).</summary>
    public const int Constraint = 19;

    /// <summary>Meldung der Sperr-Trigger für finalisierte Rechnungen (<c>RAISE(ABORT, …)</c> in <see cref="Schema"/>).</summary>
    public const string LockedMessage = "invoice_locked";

    /// <summary>Meldungsteil zum Index <c>ux_invoices_sender_number</c>.</summary>
    private const string DuplicateNumberColumns = "invoices.sender_id, invoices.number";

    /// <summary>Meldungsteil zum Index <c>ux_invoices_pdf_path</c>.</summary>
    private const string DuplicatePdfPathColumns = "invoices.pdf_path";

    /// <summary>Meldungsteil zum Index <c>ux_recipients_customer_number</c>.</summary>
    private const string DuplicateCustomerNumberColumns = "customer_number";

    public static bool IsLocked(SqliteException ex) => IsConstraint(ex, LockedMessage);

    public static bool IsDuplicateNumber(SqliteException ex) => IsConstraint(ex, DuplicateNumberColumns);

    public static bool IsDuplicatePdfPath(SqliteException ex) => IsConstraint(ex, DuplicatePdfPathColumns);

    public static bool IsDuplicateCustomerNumber(SqliteException ex) => IsConstraint(ex, DuplicateCustomerNumberColumns);

    private static bool IsConstraint(SqliteException ex, string messagePart) =>
        ex.SqliteErrorCode == Constraint && ex.Message.Contains(messagePart, StringComparison.Ordinal);
}
