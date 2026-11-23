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
    /// <c>true</c>, wenn <see cref="EnsureCreated"/> die Datenbank aus dem WAL-Modus auf das Standard-Journal (DELETE)
    /// zurückgestellt hat. WAL funktioniert auf Netzlaufwerken nicht zuverlässig; die Oberfläche zeigt dazu einmalig
    /// einen Hinweis.
    /// </summary>
    public bool JournalModeWasReset { get; private set; }

    /// <summary>Pfad der Sicherung, die <see cref="EnsureCreated"/> vor der letzten Migration angelegt hat (sonst <c>null</c>).</summary>
    public string? MigrationBackupPath { get; private set; }

    /// <summary>
    /// Öffnet eine Verbindung; Fremdschlüssel, Busy-Timeout und <c>synchronous=FULL</c> (jede Transaktion vor dem
    /// Bestätigen auf den Datenträger) werden bei jeder Verbindung gesetzt.
    /// </summary>
    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;");
        return connection;
    }

    /// <summary>Pfad der Sicherung vor einer Migration von Version <paramref name="version"/>: &lt;Datei&gt;.v&lt;N&gt;.bak</summary>
    public string BackupPath(long version) => $"{FilePath}.v{version}.bak";

    /// <summary>
    /// Legt das Schema an bzw. migriert es auf die aktuelle Version. Vorher: WAL → DELETE zurückstellen
    /// (<see cref="JournalModeWasReset"/>); eine Datenbank einer neueren Programmversion wird abgelehnt
    /// (<see cref="NewerDatabaseVersionException"/>); vor einer Migration wird die Datei kopiert (<see cref="BackupPath"/>).
    /// </summary>
    /// <exception cref="NewerDatabaseVersionException">Schemaversion der Datei ist neuer als <see cref="Schema.Version"/>.</exception>
    /// <exception cref="DatabaseMigrationException">Die Migration ist mit dem vorhandenen Datenbestand nicht möglich.</exception>
    public void EnsureCreated()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        long version;
        using (var connection = Open())
        {
            version = connection.ExecuteScalar<long>("PRAGMA user_version;");
            if (version > Schema.Version) throw new NewerDatabaseVersionException(FilePath, version, Schema.Version);

            // Außerhalb einer Transaktion; der Wechsel aus WAL schreibt die WAL-Datei vorher in die Datenbank zurück
            var mode = connection.ExecuteScalar<string>("PRAGMA journal_mode;");
            if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                var newMode = connection.ExecuteScalar<string>("PRAGMA journal_mode = DELETE;");
                if (!string.Equals(newMode, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"Die Datenbank {FilePath} konnte nicht vom WAL-Modus auf das Standard-Journal umgestellt werden (Modus: {newMode}). Ist sie noch in einem anderen Programm geöffnet?");
                JournalModeWasReset = true;
            }
        }
        if (version == Schema.Version) return;

        // Sicherung vor der Migration (nicht bei einer neuen, leeren Datei); eine vorhandene Sicherung bleibt unverändert
        if (version >= 1)
        {
            var backup = BackupPath(version);
            if (!File.Exists(backup)) File.Copy(FilePath, backup, overwrite: false);
            MigrationBackupPath = backup;
        }

        using var c = Open();
        using var tx = c.BeginTransaction(deferred: false);
        if (version < 1)
            c.Execute(Schema.CreateV1(), transaction: tx);
        if (version < 2)
            c.Execute(Schema.MigrateV2(), transaction: tx);
        if (version < 3)
        {
            var duplicates = c.Query<string>(Schema.DuplicatePdfPaths, transaction: tx).ToList();
            if (duplicates.Count > 0)
                throw new DatabaseMigrationException(FilePath,
                    $"Mehrere finalisierte Rechnungen verweisen auf dieselbe Ablagedatei ({string.Join(", ", duplicates)}). " +
                    "Die Datenbank wurde nicht verändert. Bitte den Support verständigen.");
            c.Execute(Schema.MigrateV3, transaction: tx);
        }
        if (version < 4)
            c.Execute(Schema.MigrateV4, transaction: tx);
        if (version < 5)
            c.Execute(Schema.MigrateV5(), transaction: tx);
        c.Execute($"PRAGMA user_version = {Schema.Version};", transaction: tx);
        tx.Commit();
    }
}

/// <summary>
/// Die Datenbank stammt von einer neueren Programmversion (Schemaversion höher als bekannt) und wird nicht geöffnet,
/// damit diese Version keine Daten beschädigt. Abgeleitet von <see cref="IOException"/>: Die Oberfläche behandelt sie
/// wie einen nicht nutzbaren Datenordner.
/// </summary>
public sealed class NewerDatabaseVersionException(string filePath, long fileVersion, long supportedVersion)
    : IOException($"Die Datenbank stammt von einer neueren Programmversion (Schemaversion {fileVersion}, dieses Programm kennt bis {supportedVersion}): " +
                  $"{filePath}. Bitte die aktuelle Programmversion verwenden.")
{
    public string FilePath { get; } = filePath;
    public long FileVersion { get; } = fileVersion;
    public long SupportedVersion { get; } = supportedVersion;
}

/// <summary>Die Migration auf die aktuelle Schemaversion ist nicht möglich; die Datenbank bleibt unverändert.</summary>
public sealed class DatabaseMigrationException(string filePath, string reason)
    : IOException($"Die Datenbank {filePath} kann nicht auf die aktuelle Version umgestellt werden: {reason}")
{
    public string FilePath { get; } = filePath;
}
