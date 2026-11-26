using System.Data.Common;

namespace Ferdinand.Data;

/// <summary>
/// SQL-Bausteine, in denen sich die unterstützten Datenbanken unterscheiden, und die Auswertung ihrer Fehler. Die
/// Repositories setzen ihre Abfragen daraus zusammen; alles übrige SQL ist für alle Datenbanken gleich.
/// </summary>
internal abstract class SqlDialect
{
    /// <summary>Meldung der Sperr-Trigger für finalisierte Rechnungen (im Schema jeder Datenbank).</summary>
    public const string LockedMessage = "invoice_locked";

    /// <summary>Meldung der Sperr-Trigger des Bearbeitungsprotokolls (Einträge sind unveränderbar).</summary>
    public const string AuditLockedMessage = "audit_log_locked";

    /// <summary>Tabellenname, wie er in Abfragen steht (ggf. mit Datenbankschema).</summary>
    protected abstract string Table(string name);

    public string Senders => Table("senders");
    public string Recipients => Table("recipients");
    public string Settings => Table("settings");
    public string Invoices => Table("invoices");
    public string InvoiceLines => Table("invoice_lines");
    public string InvoiceDocuments => Table("invoice_documents");
    public string AuditLog => Table("audit_log");
    public string UserSettings => Table("user_settings");
    public string InvoiceTotals => Table("invoice_totals");

    /// <summary>
    /// Der Server setzt Zeitpunkt, Benutzer und Rechner im Bearbeitungsprotokoll selbst (SQL Server); sonst schreibt sie
    /// das Programm (SQLite).
    /// </summary>
    public virtual bool ServerSetsAuditActor => false;

    /// <summary>
    /// Ausdruck für die chronologische Sortierung eines gespeicherten Zeitstempels (<see cref="DbText.Time(DateTimeOffset?)"/>,
    /// ISO 8601 mit Offset). Als Text sortiert wäre die Reihenfolge um die Zeitumstellung falsch (02:30+02:00 liegt vor
    /// 02:10+01:00); der Ausdruck muss den Offset einrechnen.
    /// </summary>
    public abstract string Chronological(string column);

    /// <summary>Ausdruck, der ohne Groß-/Kleinschreibung verglichen bzw. sortiert wird.</summary>
    public abstract string NoCase(string expression);

    /// <summary>
    /// Linke Seite eines <c>LIKE</c>-Vergleichs, ohne Groß-/Kleinschreibung (SQLite: <c>LIKE</c> ignoriert sie ohnehin).
    /// </summary>
    public virtual string SearchText(string expression) => expression;

    /// <summary>Begrenzung der Zeilenzahl, steht am Ende der Abfrage hinter <c>ORDER BY</c>.</summary>
    public abstract string Limit(string parameter);

    /// <summary>Wert für <see cref="Limit"/>: negativ = alle Zeilen.</summary>
    public static int LimitValue(int limit) => limit < 0 ? int.MaxValue : limit;

    /// <summary>
    /// Einfügebefehl (ohne abschließendes Semikolon), der die neue <c>id</c> als einzigen Wert liefert.
    /// </summary>
    public abstract string InsertReturningId(string insert);

    /// <summary>Setzt <c>@value</c> unter <c>@key</c> in der Tabelle <c>settings</c> (anlegen oder überschreiben).</summary>
    public abstract string UpsertSetting { get; }

    /// <summary>
    /// Benutzer der Tabelle <c>user_settings</c>: bei SQL Server der Login (<c>ORIGINAL_LOGIN()</c>, vom Programm nicht
    /// wählbar), bei SQLite der Parameter <c>@user</c> (Windows-Anmeldename aus <see cref="Database.Actor"/>).
    /// </summary>
    public abstract string CurrentUser { get; }

    /// <summary>Setzt <c>@value</c> unter <c>@key</c> für <see cref="CurrentUser"/> (anlegen oder überschreiben).</summary>
    public abstract string UpsertUserSetting { get; }

    /// <summary>Unterabfrage mit den Zahlen eines JSON-Arrays (Parameter <paramref name="parameter"/>) als Spalte <c>value</c>.</summary>
    public abstract string JsonArrayValues(string parameter);

    /// <summary>Skalarer Wert unter <paramref name="path"/> (z. B. <c>$.Address.Name</c>) in einer JSON-Spalte.</summary>
    public abstract string JsonValue(string column, string path);

    /// <summary>Aggregat: Werte einer Gruppe als Text, getrennt durch <paramref name="separator"/>.</summary>
    public abstract string GroupConcat(string expression, string separator);

    /// <summary>Bedingung: Spalte besteht nur aus Ziffern (nicht leer) und ist höchstens <paramref name="maxDigits"/> lang.</summary>
    public abstract string IsShortDigits(string column, int maxDigits);

    /// <summary>Ganzzahl (64 Bit) aus einem Textausdruck.</summary>
    public abstract string ToInteger(string expression);

    /// <summary>Dezimaltext ohne Nullen am Ende vergleichbar machen ("10.50" = "10.5", "3.0" = "3").</summary>
    public abstract string TrimDecimal(string column);

    /// <summary>
    /// Suchmuster „enthält“ für <c>LIKE … ESCAPE '\'</c>: Platzhalter im Suchbegriff werden maskiert und gelten damit
    /// wörtlich (die Suche nach „RE_1“ findet nicht „RE-1“).
    /// </summary>
    public abstract string LikeContains(string? term);

    /// <summary>Die Datenbank kann Rechnungs-PDFs speichern (Tabelle <c>invoice_documents</c>).</summary>
    public virtual bool SupportsPdfStorage => false;

    // ------------------------------------------------------------------ Fehler

    /// <summary>Ein Sperr-Trigger hat das Ändern einer finalisierten Rechnung verhindert.</summary>
    public abstract bool IsLocked(DbException ex);

    /// <summary>Eindeutiger Index <c>ux_invoices_sender_number</c> verletzt.</summary>
    public abstract bool IsDuplicateNumber(DbException ex);

    /// <summary>Eindeutiger Index <c>ux_invoices_pdf_path</c> verletzt.</summary>
    public abstract bool IsDuplicatePdfPath(DbException ex);

    /// <summary>Eindeutiger Index <c>ux_recipients_customer_number</c> verletzt.</summary>
    public abstract bool IsDuplicateCustomerNumber(DbException ex);
}
