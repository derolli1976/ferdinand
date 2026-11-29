using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data;

/// <summary>
/// SQL-Dialekt von SQLite. SQLite meldet verletzte eindeutige Indizes mit den Spalten („UNIQUE constraint failed:
/// Tabelle.Spalte, …“), nicht mit dem Indexnamen; die Sperr-Trigger mit <see cref="SqlDialect.LockedMessage"/>.
/// </summary>
internal sealed class SqliteDialect : SqlDialect
{
    public static readonly SqliteDialect Instance = new();

    private SqliteDialect() { }

    /// <summary>SQLite-Fehlercode SQLITE_CONSTRAINT (UNIQUE, CHECK, RAISE(ABORT) in Triggern).</summary>
    private const int Constraint = 19;

    /// <summary>Meldungsteil zum Index <c>ux_invoices_sender_number</c>.</summary>
    private const string DuplicateNumberColumns = "invoices.sender_id, invoices.document_type, invoices.number";

    /// <summary>Meldungsteil zum Index <c>ux_invoices_pdf_path</c>.</summary>
    private const string DuplicatePdfPathColumns = "invoices.pdf_path";

    /// <summary>Meldungsteil zum Index <c>ux_recipients_customer_number</c>.</summary>
    private const string DuplicateCustomerNumberColumns = "customer_number";

    protected override string Table(string name) => name;

    /// <summary><c>julianday</c> rechnet den Offset ein.</summary>
    public override string Chronological(string column) => $"julianday({column})";

    public override string NoCase(string expression) => $"{expression} COLLATE NOCASE";

    public override string Limit(string parameter) => $"LIMIT {parameter}";

    public override string InsertReturningId(string insert) => $"{insert} RETURNING id;";

    public override string UpsertSetting =>
        $"INSERT INTO {Settings} (\"key\", value) VALUES (@key, @value) ON CONFLICT(\"key\") DO UPDATE SET value = excluded.value;";

    public override string CurrentUser => "@user";

    public override string UpsertUserSetting =>
        $"INSERT INTO {UserSettings} (user_name, \"key\", value) VALUES (@user, @key, @value) " +
        "ON CONFLICT(user_name, \"key\") DO UPDATE SET value = excluded.value;";

    public override string JsonArrayValues(string parameter) => $"SELECT value FROM json_each({parameter})";

    public override string JsonValue(string column, string path) => $"json_extract({column}, '{path}')";

    public override string GroupConcat(string expression, string separator) => $"group_concat({expression}, '{separator}')";

    public override string IsShortDigits(string column, int maxDigits) =>
        $"{column} <> '' AND {column} NOT GLOB '*[^0-9]*' AND length({column}) <= {maxDigits}";

    public override string ToInteger(string expression) => $"CAST({expression} AS INTEGER)";

    public override string TrimDecimal(string column) =>
        $"(CASE WHEN instr({column}, '.') > 0 THEN rtrim(rtrim({column}, '0'), '.') ELSE {column} END)";

    /// <summary><c>\</c>, <c>%</c> und <c>_</c> werden mit <c>\</c> maskiert.</summary>
    public override string LikeContains(string? term) =>
        "%" + (term ?? "").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public override bool IsLocked(DbException ex) => IsConstraint(ex, LockedMessage);

    public override bool IsDuplicateNumber(DbException ex) => IsConstraint(ex, DuplicateNumberColumns);

    public override bool IsDuplicatePdfPath(DbException ex) => IsConstraint(ex, DuplicatePdfPathColumns);

    public override bool IsDuplicateCustomerNumber(DbException ex) => IsConstraint(ex, DuplicateCustomerNumberColumns);

    private static bool IsConstraint(DbException ex, string messagePart) =>
        ex is SqliteException { SqliteErrorCode: Constraint } && ex.Message.Contains(messagePart, StringComparison.Ordinal);
}
