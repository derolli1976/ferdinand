using Dapper;

namespace ERechnung.Data;

/// <summary>Zentrale Einstellungen in der Datenbank (gelten für alle Benutzer), z. B. der Hash der Admin-PIN.</summary>
public sealed class SettingsRepository(Database db)
{
    public string? Get(string key)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key = @key;", new { key });
    }

    /// <summary>Setzt den Wert; <c>null</c> entfernt den Eintrag.</summary>
    public void Set(string key, string? value)
    {
        using var c = db.Open();
        if (value is null) c.Execute("DELETE FROM settings WHERE key = @key;", new { key });
        else c.Execute("INSERT INTO settings (key, value) VALUES (@key, @value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;",
            new { key, value });
    }
}
