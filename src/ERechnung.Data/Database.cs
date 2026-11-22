using Dapper;
using Microsoft.Data.Sqlite;

namespace ERechnung.Data;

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

    /// <summary>Öffnet eine Verbindung; Fremdschlüssel und Busy-Timeout werden bei jeder Verbindung gesetzt.</summary>
    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        return connection;
    }

    /// <summary>Legt das Schema an bzw. migriert es auf die aktuelle Version.</summary>
    public void EnsureCreated()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var connection = Open();
        var version = connection.ExecuteScalar<long>("PRAGMA user_version;");
        if (version >= Schema.Version) return;

        using var tx = connection.BeginTransaction();
        if (version < 1)
            connection.Execute(Schema.CreateV1(), transaction: tx);
        if (version < 2)
            connection.Execute(Schema.MigrateV2(), transaction: tx);
        connection.Execute($"PRAGMA user_version = {Schema.Version};", transaction: tx);
        tx.Commit();
    }
}
