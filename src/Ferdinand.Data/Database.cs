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

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor einer Umstellung von Version 4 anlegt.</summary>
    public string BackupPathV4 => FilePath + ".v4.bak";

    /// <summary>
    /// Legt das Schema in einer neuen, leeren Datei an. Eine Datenbank mit Schemaversion 4 (Ferdinand 0.3.0) wird nach
    /// einer Sicherungskopie (<see cref="BackupPathV4"/>) auf <see cref="Schema.Version"/> umgestellt. Jede andere
    /// Version sowie der WAL-Modus werden abgelehnt.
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
        if (version != 0 && version != Schema.Version && version != 4)
            throw new IncompatibleDatabaseException(FilePath,
                $"Sie hat die unbekannte Schemaversion {version} (erwartet: {Schema.Version}).");

        // WAL funktioniert auf Netzlaufwerken nicht zuverlässig; dieses Programm legt nie eine WAL-Datenbank an
        var mode = connection.ExecuteScalar<string>("PRAGMA journal_mode;");
        if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IncompatibleDatabaseException(FilePath,
                "Sie läuft im WAL-Modus, der auf Netzlaufwerken Daten beschädigen kann. Bitte den Support verständigen.");

        if (version == Schema.Version) return;

        // Schema 4 → 5: vorher kopieren; eine vorhandene Sicherung bleibt unverändert
        if (version == 4 && !File.Exists(BackupPathV4)) File.Copy(FilePath, BackupPathV4);

        using var tx = connection.BeginTransaction(deferred: false);
        connection.Execute(version == 4 ? Schema.MigrateFrom4() : Schema.Create(), transaction: tx);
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
