using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data;

/// <summary>
/// Zugriff auf eine SQL-Server-Datenbank (Mehrbenutzerbetrieb). Tabellen im Schema <see cref="SqlServerSchema.Name"/>;
/// angelegt wird es von der IT mit dem Einrichtungsskript, nie vom Programm.
/// </summary>
public sealed class SqlServerDatabase : Database
{
    private readonly string _connectionString;

    /// <param name="connectionString">Verbindung, z. B. <c>Server=…;Database=…;Integrated Security=True</c>.</param>
    public SqlServerDatabase(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrEmpty(builder.ApplicationName) || builder.ApplicationName == new SqlConnectionStringBuilder().ApplicationName)
            builder.ApplicationName = "Ferdinand";
        // Rechner im Bearbeitungsprotokoll (HOST_NAME()): auf dem Terminal Server der RDP-Client statt des Servers
        if (string.IsNullOrEmpty(builder.WorkstationID) && AuditActor.Current.Machine is { Length: > 0 } machine)
            builder.WorkstationID = machine;
        _connectionString = builder.ConnectionString;
        Location = $"{builder.DataSource} / {builder.InitialCatalog}";
    }

    /// <summary>Server und Datenbank für Meldungen.</summary>
    public override string Location { get; }

    /// <summary>
    /// Wartezeit auf die Schreibsperre (<see cref="BeginWrite"/>), wie <c>busy_timeout</c> bei SQLite. Danach
    /// <see cref="DatabaseBusyException"/>.
    /// </summary>
    internal TimeSpan WriteLockTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Nur für Tests: SQL, das nach dem Öffnen jeder Verbindung läuft (z. B. <c>EXECUTE AS USER</c>).</summary>
    internal string? SessionSetup { get; init; }

    internal override SqlDialect Sql => SqlServerDialect.Instance;

    public override SqlConnection Open()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        if (SessionSetup is not null) connection.Execute(SessionSetup);
        return connection;
    }

    /// <summary>
    /// Transaktion mit exklusiver Anwendungssperre (<c>sp_getapplock</c>, bis zum Ende der Transaktion): wie
    /// <c>BEGIN IMMEDIATE</c> bei SQLite schreibt immer nur eine Sitzung, Lesen bleibt möglich. Bei höchstens fünf Benutzern
    /// und kurzen Transaktionen genügt das und vermeidet Deadlocks.
    /// </summary>
    /// <exception cref="DatabaseBusyException">Die Sperre war innerhalb von <see cref="WriteLockTimeout"/> nicht frei.</exception>
    internal override DbTransaction BeginWrite(DbConnection connection)
    {
        var tx = ((SqlConnection)connection).BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            var result = connection.ExecuteScalar<int>("""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = N'ferdinand.write', @LockMode = 'Exclusive',
                                             @LockOwner = 'Transaction', @LockTimeout = @timeout;
                SELECT @result;
                """, new { timeout = (int)WriteLockTimeout.TotalMilliseconds }, tx);
            if (result < 0)
                throw new DatabaseBusyException("Die Datenbank ist gerade durch eine andere Sitzung zum Schreiben gesperrt. Bitte erneut versuchen.");
            return tx;
        }
        catch
        {
            tx.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Prüft, ob das Schema eingerichtet ist und zur Programmversion passt. Legt nichts an (keine DDL-Rechte).
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">Schema fehlt oder hat eine andere Version.</exception>
    public override void EnsureCreated()
    {
        using var connection = Open();
        if (connection.ExecuteScalar<int?>($"SELECT OBJECT_ID(N'{SqlServerSchema.Name}.schema_info', N'U');") is null)
            throw new IncompatibleDatabaseException(Location,
                $"Das Datenbankschema „{SqlServerSchema.Name}“ fehlt oder ist für diesen Benutzer nicht sichtbar. " +
                "Bitte die IT bitten, das Einrichtungsskript auszuführen und die Benutzer zu berechtigen.");
        var version = connection.ExecuteScalar<int?>($"SELECT MAX(version) FROM {SqlServerSchema.Name}.schema_info;") ?? 0;
        if (version > SqlServerSchema.Version)
            throw new IncompatibleDatabaseException(Location,
                $"Sie stammt von einer neueren Programmversion (Schemaversion {version}, dieses Programm kennt {SqlServerSchema.Version}). " +
                "Bitte die aktuelle Programmversion verwenden.");
        if (version < SqlServerSchema.Version)
            throw new IncompatibleDatabaseException(Location,
                $"Sie hat die Schemaversion {version} (erwartet: {SqlServerSchema.Version}). Bitte die IT bitten, das Update-Skript auszuführen.");
    }
}

/// <summary>Die Schreibsperre der Datenbank ist zu lange belegt (andere Sitzung schreibt gerade).</summary>
public sealed class DatabaseBusyException(string message) : DbException(message);
