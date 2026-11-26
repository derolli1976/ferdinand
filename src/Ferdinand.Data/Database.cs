using System.Data.Common;
using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Zugang zu einem Ferdinand-Datenbestand. Umsetzungen: <see cref="SqliteDatabase"/> (Datei, Einzelplatz und Demo) und
/// <see cref="SqlServerDatabase"/> (Mehrbenutzerbetrieb).
/// Die Repositories schreiben ihr SQL über den Dialekt <see cref="Sql"/> (Tabellennamen, Abweichungen der Datenbanken,
/// Fehlerauswertung) und schreiben in Transaktionen aus <see cref="BeginWrite"/>.
/// </summary>
public abstract class Database
{
    // Spalten wie "invoice_date" auf Eigenschaften wie "InvoiceDate" abbilden
    static Database() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    private protected Database() { }

    /// <summary>Öffnet eine neue Verbindung (je Vorgang eine, kein Offenhalten).</summary>
    public abstract DbConnection Open();

    /// <summary>
    /// Legt das Schema in einem leeren Datenbestand an bzw. prüft einen vorhandenen auf die passende Schemaversion.
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">Der Datenbestand passt nicht zu diesem Programm.</exception>
    public abstract void EnsureCreated();

    /// <summary>Datei (SQLite) bzw. Server/Datenbank (SQL Server) für Meldungen.</summary>
    public abstract string Location { get; }

    /// <summary>
    /// Wer mit dieser Datenbank arbeitet – für das Bearbeitungsprotokoll (SQLite; bei SQL Server setzt der Server Benutzer
    /// und Rechner selbst). Standard: der angemeldete Windows-Benutzer.
    /// </summary>
    public AuditActor Actor { get; set; } = AuditActor.Current;

    /// <summary>SQL-Dialekt dieser Datenbank.</summary>
    internal abstract SqlDialect Sql { get; }

    /// <summary>
    /// Beginnt eine Schreibtransaktion, die die Schreibsperre sofort nimmt: Zwischen Lesen und Schreiben innerhalb der
    /// Transaktion kann keine andere Sitzung schreiben (SQLite: <c>BEGIN IMMEDIATE</c>).
    /// </summary>
    internal abstract DbTransaction BeginWrite(DbConnection connection);
}

/// <summary>
/// Die Datenbank passt nicht zu diesem Programm (andere Schemaversion, WAL-Modus, Schema fehlt) und wird nicht geöffnet,
/// damit keine Daten beschädigt werden. Die Oberfläche meldet das und beendet sich (kein Problem der Speicherorte).
/// </summary>
public sealed class IncompatibleDatabaseException(string location, string reason)
    : IOException($"Die Datenbank {location} kann mit dieser Programmversion nicht geöffnet werden. {reason}")
{
    /// <summary>Datei (SQLite) bzw. Server/Datenbank (SQL Server).</summary>
    public string Location { get; } = location;
}
