using Dapper;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data;

/// <summary>
/// Zugriff auf die SQLite-Datei. Bewusst ohne WAL (Standard-Rollback-Journal), damit die Datenbank
/// auch auf einem Netzlaufwerk bzw. umgeleiteten Profilordner (Terminal Server) funktioniert.
/// </summary>
public sealed class Database
{
    private readonly string _connectionString;

    // Spalten wie "invoice_date" auf Eigenschaften wie "InvoiceDate" abbilden
    static Database() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    public Database(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false, // Datei nicht offen halten (Netzlaufwerk, Sicherung)
        }.ToString();
    }

    public string FilePath { get; }

    /// <summary>
    /// Öffnet eine Verbindung; Busy-Timeout und <c>synchronous=FULL</c> (jede Transaktion vor dem Bestätigen auf den
    /// Datenträger) werden bei jeder Verbindung gesetzt, Fremdschlüssel über den Connection-String (<c>Foreign Keys=True</c>).
    /// </summary>
    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;");
        return connection;
    }

    /// <summary>
    /// Legt das Schema in einer neuen, leeren Datei an. Eine vorhandene Datenbank muss genau die Schemaversion
    /// <see cref="Schema.Version"/> haben und im Standard-Journal (nicht WAL) laufen, sonst wird sie nicht geöffnet.
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">Andere Schemaversion oder WAL-Modus.</exception>
    public void EnsureCreated()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var connection = Open();
        var version = connection.ExecuteScalar<long>("PRAGMA user_version;");
        if (version > Schema.Version)
            throw new IncompatibleDatabaseException(FilePath,
                $"Sie stammt von einer neueren Programmversion (Schemaversion {version}, dieses Programm kennt {Schema.Version}). " +
                "Bitte die aktuelle Programmversion verwenden.");
        if (version != 0 && version != Schema.Version)
            throw new IncompatibleDatabaseException(FilePath,
                $"Sie hat die unbekannte Schemaversion {version} (erwartet: {Schema.Version}).");

        // WAL funktioniert auf Netzlaufwerken nicht zuverlässig; dieses Programm legt nie eine WAL-Datenbank an
        var mode = connection.ExecuteScalar<string>("PRAGMA journal_mode;");
        if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IncompatibleDatabaseException(FilePath,
                "Sie läuft im WAL-Modus, der auf Netzlaufwerken Daten beschädigen kann. Bitte den Support verständigen.");

        if (version == Schema.Version) return;

        using var tx = connection.BeginTransaction(deferred: false);
        connection.Execute(Schema.Create(), transaction: tx);
        connection.Execute($"PRAGMA user_version = {Schema.Version};", transaction: tx);
        tx.Commit();
    }
}

/// <summary>
/// Die Datenbank passt nicht zu diesem Programm (andere Schemaversion, WAL-Modus) und wird nicht geöffnet, damit keine
/// Daten beschädigt werden. Die Oberfläche meldet das und beendet sich (kein Problem der Speicherorte).
/// </summary>
public sealed class IncompatibleDatabaseException(string filePath, string reason)
    : IOException($"Die Datenbank {filePath} kann mit dieser Programmversion nicht geöffnet werden. {reason}")
{
    public string FilePath { get; } = filePath;
}
