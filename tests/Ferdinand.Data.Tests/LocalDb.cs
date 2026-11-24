using Dapper;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Testdatenbanken auf SQL Server LocalDB 2019 (Pflicht in der Entwicklungsumgebung, siehe
/// <c>docs/ENTWICKLUNGSUMGEBUNG.md</c>). Jede Testdatenbank wird mit dem Einrichtungsskript angelegt und hat absichtlich
/// eine binäre Standard-Sortierfolge, damit jede fehlende <c>COLLATE</c>-Angabe im Schema auffällt.
/// </summary>
internal static class LocalDb
{
    /// <summary>Instanz: Standard <c>MSSQLLocalDB</c>, in CI eine eigene 2019-Instanz (Umgebungsvariable <c>FERDINAND_LOCALDB</c>).</summary>
    public static readonly string Server = @"(localdb)\" + (Environment.GetEnvironmentVariable("FERDINAND_LOCALDB") is { Length: > 0 } instance ? instance : "MSSQLLocalDB");
    private const string Prefix = "ferdinand_test_";

    /// <summary>
    /// Zeitlimit für Anlegen, Einrichten und Löschen. Auf dem GitHub-Runner (2 Kerne, parallel Mustang und App-Tests)
    /// dauert <c>CREATE DATABASE</c> unter Last deutlich länger als die Vorgabe von 30 s.
    /// </summary>
    private const int AdminCommandTimeoutSeconds = 300;

    /// <summary>
    /// Anlegen und Löschen nacheinander: SQL Server serialisiert <c>CREATE</c>/<c>DROP DATABASE</c> ohnehin (Sperre auf
    /// <c>model</c>); parallel gestartet warten sie nur gegenseitig bis zum Zeitlimit.
    /// </summary>
    private static readonly Lock AdminLock = new();
    private static bool _cleanedUp;

    public static string ConnectionString(string database, bool pooling = true) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        Encrypt = SqlConnectionEncryptOption.Optional,
        ConnectTimeout = 120, // LocalDB startet beim ersten Zugriff; auf dem Runner unter Last langsam
        Pooling = pooling,
    }.ConnectionString;

    /// <summary>Neue, eingerichtete Datenbank (Einrichtungsskript, Kompatibilitätsgrad 150 wie der Produktivserver).</summary>
    public static TestDatabase CreateDatabase(bool runSetupScript = true)
    {
        var name = Prefix + Guid.NewGuid().ToString("N");
        lock (AdminLock)
        {
            using var master = OpenMaster();
            if (!_cleanedUp)
            {
                RemoveStaleDatabases(master);
                _cleanedUp = true;
            }
            master.Execute($"CREATE DATABASE [{name}] COLLATE Latin1_General_100_BIN2;", commandTimeout: AdminCommandTimeoutSeconds);
            master.Execute($"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 150;", commandTimeout: AdminCommandTimeoutSeconds);
        }
        var database = new TestDatabase(name);
        if (runSetupScript) database.RunScript(SqlServerSchema.SetupScript());
        return database;
    }

    private static SqlConnection OpenMaster()
    {
        var connection = new SqlConnection(ConnectionString("master"));
        try
        {
            connection.Open();
        }
        catch (SqlException ex)
        {
            connection.Dispose();
            throw new InvalidOperationException(
                $"SQL Server LocalDB ({Server}) ist nicht erreichbar. Einrichtung siehe docs/ENTWICKLUNGSUMGEBUNG.md.", ex);
        }
        return connection;
    }

    /// <summary>Reste abgebrochener Testläufe (älter als eine Stunde) entfernen.</summary>
    private static void RemoveStaleDatabases(SqlConnection master)
    {
        var stale = master.Query<string>(
            "SELECT name FROM sys.databases WHERE name LIKE @prefix AND create_date < DATEADD(HOUR, -1, GETDATE());",
            new { prefix = Prefix + "%" }).ToList();
        foreach (var name in stale) Drop(master, name);
    }

    private static void Drop(SqlConnection master, string name)
    {
        try
        {
            master.Execute($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];",
                           commandTimeout: AdminCommandTimeoutSeconds);
        }
        catch (SqlException)
        {
            // Aufräumen ist nicht Gegenstand des Tests; Reste entfernt der nächste Lauf
        }
    }

    /// <summary>Batches eines Skripts mit <c>GO</c>-Trennzeilen.</summary>
    public static IEnumerable<string> Batches(string script) =>
        script.Replace("\r\n", "\n").Split("\nGO\n").Where(b => !string.IsNullOrWhiteSpace(b));

    public sealed class TestDatabase(string name) : IDisposable
    {
        public string Name { get; } = name;

        public string ConnectionString { get; } = LocalDb.ConnectionString(name);

        public SqlServerDatabase Db { get; } = new(LocalDb.ConnectionString(name));

        /// <summary>Führt ein Skript wie <c>sqlcmd</c> aus (eine Verbindung, Batches nacheinander).</summary>
        public void RunScript(string script)
        {
            using var c = new SqlConnection(ConnectionString);
            c.Open();
            foreach (var batch in Batches(script)) c.Execute(batch, commandTimeout: AdminCommandTimeoutSeconds);
        }

        public void Dispose()
        {
            using (var connection = new SqlConnection(ConnectionString)) SqlConnection.ClearPool(connection);
            lock (AdminLock)
            {
                using var master = OpenMaster();
                Drop(master, Name);
            }
        }
    }
}
