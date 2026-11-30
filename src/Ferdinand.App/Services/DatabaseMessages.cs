using Ferdinand.Application;
using Ferdinand.Data;
using Microsoft.Data.SqlClient;

namespace Ferdinand.App.Services;

/// <summary>Meldungen, wenn die Datenbank beim Start oder während der Arbeit nicht erreichbar ist.</summary>
public static class DatabaseMessages
{
    /// <summary>Schaltflächen der Startmeldung bei SQL Server (Reihenfolge = Rückgabe von <see cref="StartChoice"/>).</summary>
    public static readonly string[] StartChoices = ["Erneut versuchen", "Einstellungen ändern", "Beenden"];

    /// <summary>Gewählte Schaltfläche der Startmeldung.</summary>
    public enum StartChoice { Retry = 0, EditSettings = 1, Exit = 2 }

    /// <summary>
    /// Fehler, die beim Start mit SQL Server zur Meldung „Erneut versuchen / Einstellungen ändern / Beenden“ führen:
    /// ungültige Verbindungsangaben, Server nicht erreichbar, Schema fehlt oder passt nicht.
    /// </summary>
    public static bool IsSqlServerStartFailure(Exception ex) =>
        ex is ArgumentException or FormatException or KeyNotFoundException or IOException or UnauthorizedAccessException
              or System.Data.Common.DbException or InvalidOperationException;

    /// <summary>Text der Startmeldung bei SQL Server.</summary>
    public static string SqlServerStartFailure(AppSettings settings, Exception ex) => ex switch
    {
        ArgumentException or FormatException or KeyNotFoundException =>
            $"Die Verbindungsangaben für SQL Server sind ungültig:\n{ex.Message}\n\nBitte die Einstellungen ändern.",
        IncompatibleDatabaseException => ex.Message,
        SqlException sql =>
            $"Die Datenbank ({settings.DatabaseDisplay}) ist nicht erreichbar.\n\n{SqlServerErrors.Describe(sql, settings.SqlServer?.Database ?? "")}",
        _ => $"Die Datenbank ({settings.DatabaseDisplay}) ist nicht erreichbar.\n\n{ex.Message}",
    };

    /// <summary>
    /// Meldung, wenn eine Aktion während der Arbeit scheitert, weil die Datenbank nicht erreichbar ist; <c>null</c>, wenn
    /// <paramref name="ex"/> kein Verbindungsfehler ist.
    /// </summary>
    public static string? Unavailable(AppSettings settings, Exception ex)
    {
        if (!SqlServerErrors.IsUnavailable(ex)) return null;
        var sql = FindSqlException(ex);
        var cause = sql is null ? ex.Message : SqlServerErrors.Describe(sql, settings.SqlServer?.Database ?? "");
        return $"Die Datenbank ({settings.DatabaseDisplay}) ist gerade nicht erreichbar. Die Aktion wurde nicht ausgeführt.\n\n" +
               $"{cause}\n\nBitte später erneut versuchen. Bleibt das Problem bestehen, bitte die IT verständigen.";
    }

    private static SqlException? FindSqlException(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is SqlException sql) return sql;
        return null;
    }

    /// <summary>
    /// Zugriff auf Datenbank oder Netzlaufwerk gescheitert (nicht erreichbar, Zeitlimit, Datei gesperrt). Im Setter
    /// einer Bindung fängt WPF solche Ausnahmen still ab – dort gezielt fangen und mit <see cref="AccessFailed"/> melden.
    /// </summary>
    public static bool IsAccessFailure(Exception ex) =>
        ex is System.Data.Common.DbException or IOException or UnauthorizedAccessException or TimeoutException;

    /// <summary>Meldung zu <see cref="IsAccessFailure"/>.</summary>
    public static string AccessFailed(AppSettings settings, Exception ex) =>
        Unavailable(settings, ex) ?? $"Der Zugriff auf die Daten ist fehlgeschlagen:\n\n{ex.Message}";
}
