using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Zentrale Einstellungen in der Datenbank (gelten für alle Benutzer), z. B. der Hash der Admin-PIN. Jede Änderung wird
/// protokolliert; geheime Werte (<see cref="SecretKeys"/>) nur als „•••“, nie mit Wert oder Prüfwert.
/// </summary>
public sealed class SettingsRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    /// <summary>Einstellungen, deren Wert nie ins Protokoll gelangt.</summary>
    public static readonly IReadOnlySet<string> SecretKeys = new HashSet<string>(StringComparer.Ordinal) { "admin_pin" };

    /// <summary>Platzhalter für einen geheimen Wert im Protokoll.</summary>
    public const string Hidden = "•••";

    public string? Get(string key)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT value FROM {Sql.Settings} WHERE \"key\" = @key;", new { key });
    }

    /// <summary>Setzt den Wert; <c>null</c> entfernt den Eintrag. Unveränderte Werte werden nicht protokolliert.</summary>
    public void Set(string key, string? value)
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var old = c.ExecuteScalar<string?>($"SELECT value FROM {Sql.Settings} WHERE \"key\" = @key;", new { key }, tx);
        if (value is null) c.Execute($"DELETE FROM {Sql.Settings} WHERE \"key\" = @key;", new { key }, tx);
        else c.Execute(Sql.UpsertSetting, new { key, value }, tx);
        if (old != value)
        {
            var secret = SecretKeys.Contains(key);
            AuditLog.Write(db, c, tx, AuditEntity.Setting, null, key, AuditActions.SettingChanged,
                [new AuditChange(key, secret && old is not null ? Hidden : old, secret && value is not null ? Hidden : value)]);
        }
        tx.Commit();
    }
}
