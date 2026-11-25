using System.ComponentModel;
using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data;

/// <summary>
/// Verständliche Meldungen zu Verbindungsfehlern mit SQL Server (Start, Verbindungstest, Ausfall im Betrieb) und der
/// Verbindungstest des Einstellungsdialogs.
/// </summary>
public static class SqlServerErrors
{
    /// <summary>Anmeldung abgelehnt (Windows-Konto ohne Zugang zum Server).</summary>
    internal const int LoginFailed = 18456;
    /// <summary>Datenbank existiert nicht oder Benutzer hat keinen Zugang.</summary>
    internal const int CannotOpenDatabase = 4060;

    /// <summary>Netzwerk, Zeitüberschreitung, Server nicht gefunden oder Verbindung abgebrochen.</summary>
    private static readonly HashSet<int> NetworkErrors =
        [-2, -1, 2, 26, 40, 53, 64, 121, 233, 258, 1225, 10053, 10054, 10060, 10061, 11001];

    /// <summary>SEC_E_UNTRUSTED_ROOT / CERT_E_CN_NO_MATCH: Zertifikat des Servers nicht vertrauenswürdig.</summary>
    private static readonly HashSet<int> CertificateErrors = [unchecked((int)0x80090325), unchecked((int)0x800B010F)];

    /// <summary>
    /// <c>true</c>, wenn die Ausnahme (oder eine innere) bedeutet, dass die Datenbank gerade nicht erreichbar ist –
    /// nicht ein Fehler der Aktion selbst.
    /// </summary>
    public static bool IsUnavailable(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is SqlException sql && (sql.Class >= 20 || IsConnectionNumber(sql) || IsCertificateError(sql)))
                return true;
        }
        return false;
    }

    private static bool IsConnectionNumber(SqlException ex) =>
        ex.Errors.Cast<SqlError>().Any(e => NetworkErrors.Contains(e.Number) || e.Number is LoginFailed or CannotOpenDatabase)
        || NetworkErrors.Contains(ex.Number) || ex.Number is LoginFailed or CannotOpenDatabase;

    private static bool IsCertificateError(SqlException ex)
    {
        for (Exception? inner = ex; inner is not null; inner = inner.InnerException)
        {
            if (inner is Win32Exception w && CertificateErrors.Contains(w.NativeErrorCode)) return true;
            if (inner is System.Security.Authentication.AuthenticationException) return true;
        }
        return false;
    }

    /// <summary>Ursache eines Verbindungsfehlers in Worten, mit Hinweis, was zu tun ist.</summary>
    public static string Describe(SqlException ex, string database)
    {
        if (IsCertificateError(ex))
            return "Das Zertifikat des Servers ist nicht vertrauenswürdig. Bitte als Verschlüsselung „ohne Zertifikatsprüfung“ " +
                   "wählen oder die IT bitten, ein gültiges Zertifikat einzurichten.";
        // vor 18456: bei unbekannter Datenbank meldet SQL Server beide Fehler
        if (Has(ex, CannotOpenDatabase))
            return $"Die Datenbank „{database}“ gibt es auf dem Server nicht, oder Ihr Windows-Konto hat keinen Zugang. " +
                   "Bitte den Namen prüfen bzw. die IT um Berechtigung bitten.";
        if (Has(ex, LoginFailed))
            return "Der Server lehnt die Anmeldung mit Ihrem Windows-Konto ab. Bitte die IT bitten, Sie für FERDInAND zu berechtigen.";
        if (Has(ex, -2))
            return "Der Server antwortet nicht rechtzeitig. Bitte den Servernamen und die Netzwerkverbindung prüfen.";
        if (IsConnectionNumber(ex) || ex.Class >= 20)
            return "Der Server ist nicht erreichbar. Bitte den Servernamen (ggf. mit Instanz, z. B. sql01\\SQLEXPRESS) und die " +
                   "Netzwerkverbindung prüfen.";
        return ex.Message;
    }

    private static bool Has(SqlException ex, int number) =>
        ex.Number == number || ex.Errors.Cast<SqlError>().Any(e => e.Number == number);

    /// <summary>
    /// Verbindungstest des Einstellungsdialogs: Anmeldung, Schema <c>ferdinand</c> mit passender Version, Rechte der
    /// Programmrolle und Datenstand. Schreibt nichts in die Datenbank.
    /// </summary>
    /// <param name="timeout">Zeitlimit für den Verbindungsaufbau (kurz, damit der Dialog nicht lange wartet).</param>
    public static ConnectionCheck Check(string connectionString, TimeSpan? timeout = null)
    {
        SqlServerDatabase db;
        string name;
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (timeout is { } t) builder.ConnectTimeout = Math.Max(1, (int)t.TotalSeconds);
            name = builder.InitialCatalog;
            if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(name))
                return ConnectionCheck.Fail("Bitte Server und Datenbank angeben.");
            db = new SqlServerDatabase(builder.ConnectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            return ConnectionCheck.Fail($"Die Verbindungsangaben sind ungültig: {ex.Message}");
        }
        return Check(db, name);
    }

    /// <summary>Prüfung einer geöffneten Verbindungsbeschreibung (Tests: mit <c>SessionSetup</c> als anderer Benutzer).</summary>
    internal static ConnectionCheck Check(SqlServerDatabase db, string name)
    {
        try
        {
            db.EnsureCreated();
            using var c = db.Open();
            var missing = new[] { "SELECT", "INSERT", "UPDATE", "DELETE" }
                .Where(p => c.ExecuteScalar<int?>("SELECT HAS_PERMS_BY_NAME(@schema, N'SCHEMA', @p);",
                                                  new { schema = SqlServerSchema.Name, p }) != 1)
                .ToList();
            if (missing.Count > 0)
                return ConnectionCheck.Fail(
                    $"Ihr Windows-Konto darf im Schema „{SqlServerSchema.Name}“ nicht alles, was FERDInAND braucht " +
                    $"(fehlt: {string.Join(", ", missing)}). Bitte die IT bitten, Sie der Rolle ferdinand_benutzer hinzuzufügen.");
            var level = c.ExecuteScalar<string?>($"SELECT value FROM {db.Sql.Settings} WHERE \"key\" = @key;", new { key = DataLevel.Key });
            if (int.TryParse(level, out var stored) && stored > DataLevel.Current)
                return ConnectionCheck.Fail(
                    $"Die Datenbank wird bereits von einer neueren FERDInAND-Version genutzt (Datenstand {stored}). Bitte FERDInAND aktualisieren.");
            return ConnectionCheck.Ok($"Die Verbindung zu {db.Location} funktioniert. Das Schema „{SqlServerSchema.Name}“ ist " +
                                      $"eingerichtet (Version {SqlServerSchema.Version}), die Rechte reichen aus.");
        }
        catch (IncompatibleDatabaseException ex)
        {
            return ConnectionCheck.Fail(ex.Message);
        }
        catch (SqlException ex)
        {
            return ConnectionCheck.Fail(Describe(ex, name));
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or TimeoutException)
        {
            return ConnectionCheck.Fail(ex.Message);
        }
    }
}

/// <summary>Ergebnis des Verbindungstests.</summary>
public sealed record ConnectionCheck(bool Success, string Message)
{
    public static ConnectionCheck Ok(string message) => new(true, message);
    public static ConnectionCheck Fail(string message) => new(false, message);
}
