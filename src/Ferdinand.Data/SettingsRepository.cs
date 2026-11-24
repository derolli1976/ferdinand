using Dapper;

namespace Ferdinand.Data;

/// <summary>Zentrale Einstellungen in der Datenbank (gelten für alle Benutzer), z. B. der Hash der Admin-PIN.</summary>
public sealed class SettingsRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    public string? Get(string key)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT value FROM {Sql.Settings} WHERE \"key\" = @key;", new { key });
    }

    /// <summary>Setzt den Wert; <c>null</c> entfernt den Eintrag.</summary>
    public void Set(string key, string? value)
    {
        using var c = db.Open();
        if (value is null) c.Execute($"DELETE FROM {Sql.Settings} WHERE \"key\" = @key;", new { key });
        else c.Execute(Sql.UpsertSetting, new { key, value });
    }
}
