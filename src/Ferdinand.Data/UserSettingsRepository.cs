using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Einstellungen des angemeldeten Benutzers in der Datenbank (z. B. Spalten der Rechnungsliste) – an jedem Arbeitsplatz
/// gleich. Bei SQL Server bestimmt der Server den Benutzer (<c>ORIGINAL_LOGIN()</c>), bei SQLite der Windows-Anmeldename
/// aus <see cref="Database.Actor"/>. Reine Anzeige: nicht im Bearbeitungsprotokoll.
/// </summary>
public sealed class UserSettingsRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    private object Args(string key, string? value = null) => new { user = db.Actor.UserName, key, value };

    public string? Get(string key)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>(
            $"SELECT value FROM {Sql.UserSettings} WHERE user_name = {Sql.CurrentUser} AND \"key\" = @key;", Args(key));
    }

    /// <summary>Setzt den Wert; <c>null</c> entfernt den Eintrag.</summary>
    public void Set(string key, string? value)
    {
        using var c = db.Open();
        c.Execute(value is null
                ? $"DELETE FROM {Sql.UserSettings} WHERE user_name = {Sql.CurrentUser} AND \"key\" = @key;"
                : Sql.UpsertUserSetting,
            Args(key, value));
    }
}
