using System.Data.Common;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data;

/// <summary>
/// Zugriff auf die SQLite-Datei. Bewusst ohne WAL (Standard-Rollback-Journal), damit die Datenbank
/// auch auf einem Netzlaufwerk bzw. umgeleiteten Profilordner (Terminal Server) funktioniert.
/// </summary>
public sealed class SqliteDatabase : Database
{
    private readonly string _connectionString;

    public SqliteDatabase(string filePath)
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

    public override string Location => FilePath;

    internal override SqlDialect Sql => SqliteDialect.Instance;

    /// <summary>
    /// Öffnet eine Verbindung; Busy-Timeout und <c>synchronous=FULL</c> (jede Transaktion vor dem Bestätigen auf den
    /// Datenträger) werden bei jeder Verbindung gesetzt, Fremdschlüssel über den Connection-String (<c>Foreign Keys=True</c>).
    /// </summary>
    public override SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;");
        return connection;
    }

    /// <summary><c>BEGIN IMMEDIATE</c>: Schreibsperre ab dem ersten Befehl.</summary>
    internal override DbTransaction BeginWrite(DbConnection connection) =>
        ((SqliteConnection)connection).BeginTransaction(deferred: false);

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor einer Umstellung von Version 4 anlegt.</summary>
    public string BackupPathV4 => BackupPath(4);

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor einer Umstellung von Version 5 anlegt.</summary>
    public string BackupPathV5 => BackupPath(5);

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor einer Umstellung von Version 6 anlegt.</summary>
    public string BackupPathV6 => BackupPath(6);

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor einer Umstellung von Version 7 anlegt.</summary>
    public string BackupPathV7 => BackupPath(7);

    private string BackupPath(long version) => $"{FilePath}.v{version}.bak";

    /// <summary>
    /// Sicherung über eine Zwischendatei: Bricht das Kopieren ab (z. B. Netzlaufwerk weg), bleibt keine unvollständige
    /// <c>.bak</c> zurück, die beim nächsten Start als gültige Sicherung gälte (die Migration liefe dann ohne Sicherung).
    /// </summary>
    private void CopyBackup(string target)
    {
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(FilePath, temp);
            File.Move(temp, target, overwrite: false);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // ursprünglichen Fehler melden
        }
    }

    /// <summary>
    /// Legt das Schema in einer neuen, leeren Datei an. Eine Datenbank mit Schemaversion 4 (Ferdinand 0.3.0), 5, 6 oder 7
    /// (0.5.1–0.8.x) wird nach einer Sicherungskopie (<c>ferdinand.db.v&lt;alt&gt;.bak</c>, z. B. <see cref="BackupPathV7"/>) auf
    /// <see cref="SqliteSchema.Version"/> umgestellt. Jede andere Version sowie der WAL-Modus werden abgelehnt.
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">Andere Schemaversion oder WAL-Modus.</exception>
    public override void EnsureCreated()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var connection = Open();
        var version = connection.ExecuteScalar<long>("PRAGMA user_version;");
        if (version > SqliteSchema.Version)
            throw new IncompatibleDatabaseException(FilePath,
                $"Sie stammt von einer neueren Programmversion (Schemaversion {version}, dieses Programm kennt {SqliteSchema.Version}). " +
                "Bitte die aktuelle Programmversion verwenden.");
        if (version != 0 && version != SqliteSchema.Version && version is not (4 or 5 or 6 or 7))
            throw new IncompatibleDatabaseException(FilePath,
                $"Sie hat die unbekannte Schemaversion {version} (erwartet: {SqliteSchema.Version}).");

        // WAL funktioniert auf Netzlaufwerken nicht zuverlässig; dieses Programm legt nie eine WAL-Datenbank an
        var mode = connection.ExecuteScalar<string>("PRAGMA journal_mode;");
        if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IncompatibleDatabaseException(FilePath,
                "Sie läuft im WAL-Modus, der auf Netzlaufwerken Daten beschädigen kann. Bitte den Support verständigen.");

        if (version == SqliteSchema.Version) return;

        // Umstellung einer vorhandenen Datenbank: vorher kopieren; eine vorhandene Sicherung bleibt unverändert
        if (version != 0 && !File.Exists(BackupPath(version))) CopyBackup(BackupPath(version));

        using var tx = connection.BeginTransaction(deferred: false);
        connection.Execute(version switch
        {
            4 => SqliteSchema.MigrateFrom4(),   // 4 → 5 → 6 → 7 → 8
            5 => SqliteSchema.MigrateFrom5(),   // 5 → 6 → 7 → 8
            6 => SqliteSchema.MigrateFrom6(),   // 6 → 7 → 8
            7 => SqliteSchema.MigrateFrom7(),
            _ => SqliteSchema.Create(),
        }, transaction: tx);
        connection.Execute($"PRAGMA user_version = {SqliteSchema.Version};", transaction: tx);
        tx.Commit();
    }
}
