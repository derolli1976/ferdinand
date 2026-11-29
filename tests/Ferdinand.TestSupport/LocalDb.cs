using Dapper;
using Ferdinand.Data;
using Microsoft.Data.SqlClient;

namespace Ferdinand.TestSupport;

/// <summary>
/// Testdatenbanken auf SQL Server LocalDB 2019 (Pflicht in der Entwicklungsumgebung, siehe
/// <c>docs/ENTWICKLUNGSUMGEBUNG.md</c>). Jede Testdatenbank wird mit dem Einrichtungsskript angelegt und hat absichtlich
/// eine binäre Standard-Sortierfolge, damit jede fehlende <c>COLLATE</c>-Angabe im Schema auffällt.
/// </summary>
public static class LocalDb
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
    /// Anlegen und Löschen nacheinander – auch über Prozesse hinweg (Data-, Integrations- und App-Tests laufen bei
    /// <c>dotnet test Ferdinand.slnx</c> parallel): SQL Server serialisiert <c>CREATE</c>/<c>DROP DATABASE</c> ohnehin
    /// (Sperre auf <c>model</c>); parallel gestartet warten sie nur gegenseitig bis zum Zeitlimit.
    /// </summary>
    private const string AdminMutexName = @"Local\Ferdinand.Tests.LocalDb";
    private static bool _cleanedUp;

    /// <summary>Prozessübergreifende Sperre für Anlegen und Löschen (benannter Mutex, threadgebunden: synchron verwenden).</summary>
    private static IDisposable AdminGate()
    {
        var mutex = new Mutex(false, AdminMutexName);
        try
        {
            mutex.WaitOne(TimeSpan.FromSeconds(AdminCommandTimeoutSeconds * 2));
        }
        catch (AbandonedMutexException)
        {
            // Testprozess abgebrochen, während er die Sperre hielt – sie gehört jetzt diesem Thread
        }
        return new Gate(mutex);
    }

    private sealed class Gate(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            try { mutex.ReleaseMutex(); }
            catch (ApplicationException) { } // Zeitlimit abgelaufen, nie besessen
            mutex.Dispose();
        }
    }

    public static string ConnectionString(string database, bool pooling = true) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        Encrypt = SqlConnectionEncryptOption.Optional,
        ConnectTimeout = 120, // LocalDB startet beim ersten Zugriff; auf dem Runner unter Last langsam
        Pooling = pooling,
    }.ConnectionString;

    /// <summary>
    /// Eingerichtete Datenbank aus dem Pool dieses Prozesses (bzw. neu angelegt, wenn keine frei ist). Nach dem Test
    /// (<see cref="TestDatabase.Dispose"/>) wird sie auf den Stand einer frischen zurückgesetzt (<see cref="Reset"/>)
    /// und wiederverwendet – statt <c>CREATE</c>/<c>DROP DATABASE</c> je Test (Sekunden, über alle Testprozesse
    /// nacheinander). Für Tests, die Daten und Sperren prüfen, nicht für Tests von Schema, Rollen oder Benutzern
    /// (dafür <see cref="CreateDatabase"/>).
    /// </summary>
    public static TestDatabase Rent()
    {
        if (Pool.TryTake(out var name)) return new TestDatabase(name, pooled: true);
        var created = CreateDatabase();
        Pooled.Add(created.Name);
        return new TestDatabase(created.Name, pooled: true);
    }

    /// <summary>Freie Datenbanken des Pools.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentBag<string> Pool = [];

    /// <summary>Alle Pool-Datenbanken dieses Prozesses (werden beim Beenden gelöscht).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentBag<string> Pooled = CreatePooledList();

    private static System.Collections.Concurrent.ConcurrentBag<string> CreatePooledList()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DropPool();
        return [];
    }

    private static void DropPool()
    {
        try
        {
            using var master = OpenMaster();
            foreach (var name in Pooled) Drop(master, name);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // Reste entfernt der nächste Lauf (RemoveStaleDatabases)
        }
    }

    /// <summary>
    /// Setzt eine Testdatenbank auf den Stand nach dem Einrichtungsskript zurück: alle Tabellen im Schema
    /// <c>ferdinand</c> leer (Sperr-Trigger und Fremdschlüssel dafür kurz aus), Identitätszähler wie neu,
    /// <c>schema_info</c> mit der aktuellen Version. Nur für Datenbanken ohne zusätzliche Benutzer, Rollen oder Objekte.
    /// </summary>
    public static void Reset(string connectionString)
    {
        using var c = new SqlConnection(connectionString);
        c.Open();
        c.Execute($"""
            SET NOCOUNT ON;
            DECLARE @off nvarchar(max) = N'', @delete nvarchar(max) = N'', @reseed nvarchar(max) = N'', @on nvarchar(max) = N'';
            SELECT @off += N'DISABLE TRIGGER ALL ON ' + q.t + N'; ALTER TABLE ' + q.t + N' NOCHECK CONSTRAINT ALL; ',
                   @delete += N'DELETE FROM ' + q.t + N'; ',
                   @on += N'ALTER TABLE ' + q.t + N' WITH CHECK CHECK CONSTRAINT ALL; ENABLE TRIGGER ALL ON ' + q.t + N'; '
            FROM (SELECT QUOTENAME(s.name COLLATE DATABASE_DEFAULT) + N'.' + QUOTENAME(t.name COLLATE DATABASE_DEFAULT) AS t
                  FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
                  WHERE s.name = N'{SqlServerSchema.Name}') AS q;
            SELECT @reseed += N'DBCC CHECKIDENT (''' + QUOTENAME(s.name COLLATE DATABASE_DEFAULT) + N'.'
                              + QUOTENAME(t.name COLLATE DATABASE_DEFAULT) + N''', RESEED, 0) WITH NO_INFOMSGS; '
            FROM sys.identity_columns ic JOIN sys.tables t ON t.object_id = ic.object_id
                 JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'{SqlServerSchema.Name}' AND ic.last_value IS NOT NULL;
            EXEC (@off);
            EXEC (@delete);
            EXEC (@reseed);
            INSERT INTO {SqlServerSchema.Name}.schema_info (version) VALUES ({SqlServerSchema.Version});
            EXEC (@on);
            """, commandTimeout: AdminCommandTimeoutSeconds);
    }

    /// <summary>Neue, eingerichtete Datenbank (Einrichtungsskript, Kompatibilitätsgrad 150 wie der Produktivserver).</summary>
    public static TestDatabase CreateDatabase(bool runSetupScript = true)
    {
        var name = Prefix + Guid.NewGuid().ToString("N");
        using (AdminGate())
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

    /// <summary>Nimmt eine Testdatenbank vom Netz bzw. wieder ans Netz (Ausfall im Betrieb nachstellen).</summary>
    public static void SetOffline(string database, bool offline)
    {
        using var master = OpenMaster();
        master.Execute($"ALTER DATABASE [{database}] SET {(offline ? "OFFLINE WITH ROLLBACK IMMEDIATE" : "ONLINE")};",
                       commandTimeout: AdminCommandTimeoutSeconds);
        if (!offline) SqlConnection.ClearAllPools();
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

    /// <param name="pooled">Aus dem Pool (<see cref="Rent"/>): beim Freigeben zurücksetzen und zurücklegen statt löschen.</param>
    public sealed class TestDatabase(string name, bool pooled = false) : IDisposable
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

        /// <summary>
        /// Führt ein Skript aus wie <c>sqlcmd</c> ohne <c>-b</c> oder Management Studio: Nach einem Fehler geht es mit
        /// dem nächsten Batch weiter. Liefert die Fehlermeldungen in der Reihenfolge ihres Auftretens.
        /// </summary>
        public IReadOnlyList<string> RunScriptContinuing(string script)
        {
            var errors = new List<string>();
            // eigene Verbindung ohne Pool: NOEXEC und eine offene Transaktion enden sicher mit ihr
            using var c = new SqlConnection(LocalDb.ConnectionString(Name, pooling: false));
            c.Open();
            foreach (var batch in Batches(script))
            {
                try { c.Execute(batch, commandTimeout: AdminCommandTimeoutSeconds); }
                catch (SqlException ex) { errors.Add(ex.Message); }
            }
            return errors;
        }

        public void Dispose()
        {
            if (pooled)
            {
                try
                {
                    Reset(ConnectionString);
                    Pool.Add(Name);
                    return;
                }
                catch (SqlException)
                {
                    // nicht zurücksetzbar (z. B. offline geblieben): löschen statt wiederverwenden
                }
            }
            using (var connection = new SqlConnection(ConnectionString)) SqlConnection.ClearPool(connection);
            using (AdminGate())
            {
                using var master = OpenMaster();
                Drop(master, Name);
            }
        }
    }
}
