using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data;

/// <summary>
/// SQL-Dialekt von SQL Server ab 2019 (Kompatibilitätsgrad 150): keine Sprachmittel aus 2022 wie <c>RTRIM</c> mit
/// Zeichenliste. SQL Server meldet verletzte eindeutige Indizes mit Fehler 2601/2627 und dem Indexnamen in der (je nach
/// Serversprache übersetzten) Meldung, die Sperr-Trigger mit <see cref="SqlServerSchema.LockedErrorNumber"/>.
/// </summary>
internal sealed class SqlServerDialect : SqlDialect
{
    public static readonly SqlServerDialect Instance = new();

    private SqlServerDialect() { }

    private const string Ci = "COLLATE " + SqlServerSchema.CaseInsensitive;

    protected override string Table(string name) => $"{SqlServerSchema.Name}.{name}";

    /// <summary><c>datetimeoffset</c> vergleicht in UTC.</summary>
    public override string Chronological(string column) => $"CAST({column} AS datetimeoffset)";

    public override string NoCase(string expression) => $"{expression} {Ci}";

    public override string SearchText(string expression) => $"{expression} {Ci}";

    public override string Limit(string parameter) => $"OFFSET 0 ROWS FETCH NEXT {parameter} ROWS ONLY";

    /// <summary><c>SCOPE_IDENTITY</c> statt <c>OUTPUT</c>: <c>OUTPUT</c> ohne <c>INTO</c> ist bei Tabellen mit Triggern verboten.</summary>
    public override string InsertReturningId(string insert) => $"{insert}; SELECT CAST(SCOPE_IDENTITY() AS bigint);";

    public override string UpsertSetting => $"""
        MERGE {Settings} WITH (HOLDLOCK) AS t
        USING (SELECT @key AS k, @value AS v) AS s ON t."key" = s.k
        WHEN MATCHED THEN UPDATE SET value = s.v
        WHEN NOT MATCHED THEN INSERT ("key", value) VALUES (s.k, s.v);
        """;

    public override string CurrentUser => "ORIGINAL_LOGIN()";

    public override string UpsertUserSetting => $"""
        MERGE {UserSettings} WITH (HOLDLOCK) AS t
        USING (SELECT ORIGINAL_LOGIN() AS u, @key AS k, @value AS v) AS s ON t.user_name = s.u AND t."key" = s.k
        WHEN MATCHED THEN UPDATE SET value = s.v
        WHEN NOT MATCHED THEN INSERT (user_name, "key", value) VALUES (s.u, s.k, s.v);
        """;

    public override string JsonArrayValues(string parameter) => $"SELECT CAST(value AS bigint) FROM OPENJSON({parameter})";

    public override string JsonValue(string column, string path) => $"JSON_VALUE({column}, '{path}')";

    public override string GroupConcat(string expression, string separator) => $"STRING_AGG({expression}, '{separator}')";

    /// <summary>Ziffernprüfung binär, damit z. B. „²“ nicht als Ziffer gilt.</summary>
    public override string IsShortDigits(string column, int maxDigits) =>
        $"{column} <> '' AND {column} COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND LEN({column}) <= {maxDigits}";

    /// <summary><c>TRY_CAST</c>: SQL Server garantiert nicht, dass die WHERE-Bedingung vor dem Umwandeln geprüft wird.</summary>
    public override string ToInteger(string expression) => $"TRY_CAST({expression} AS bigint)";

    /// <summary>Nullen am Ende über <c>REVERSE</c>/<c>PATINDEX</c> abschneiden, danach einen übrigen Punkt.</summary>
    public override string TrimDecimal(string column)
    {
        var trimmed = $"REVERSE(SUBSTRING(REVERSE({column}), PATINDEX('%[^0]%', REVERSE({column})), 4000))";
        return $"(CASE WHEN CHARINDEX('.', {column}) > 0 " +
               $"THEN (CASE WHEN RIGHT({trimmed}, 1) = '.' THEN LEFT({trimmed}, LEN({trimmed}) - 1) ELSE {trimmed} END) " +
               $"ELSE {column} END)";
    }

    /// <summary><c>\</c>, <c>%</c>, <c>_</c> und <c>[</c> werden mit <c>\</c> maskiert.</summary>
    public override string LikeContains(string? term) =>
        "%" + (term ?? "").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%";

    public override bool SupportsPdfStorage => true;

    /// <summary>Zeitpunkt, Benutzer (<c>ORIGINAL_LOGIN()</c>) und Rechner im Protokoll sind Vorgabewerte des Servers.</summary>
    public override bool ServerSetsAuditActor => true;

    public override bool IsLocked(DbException ex) => ex is SqlException { Number: SqlServerSchema.LockedErrorNumber };

    public override bool IsDuplicateNumber(DbException ex) => IsDuplicate(ex, "ux_invoices_sender_number");

    public override bool IsDuplicatePdfPath(DbException ex) => IsDuplicate(ex, "ux_invoices_pdf_path");

    public override bool IsDuplicateCustomerNumber(DbException ex) => IsDuplicate(ex, "ux_recipients_customer_number");

    private static bool IsDuplicate(DbException ex, string index) =>
        ex is SqlException { Number: 2601 or 2627 } && ex.Message.Contains(index, StringComparison.Ordinal);
}
