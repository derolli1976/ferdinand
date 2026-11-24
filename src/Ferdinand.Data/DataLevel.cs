using System.Globalization;
using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Datenstand: schützt im Mehrbenutzerbetrieb davor, dass eine ältere Programmversion Daten falsch liest oder
/// überschreibt, die eine neuere geschrieben hat (z. B. neue JSON-Felder mit Bedeutung). Unabhängig von der
/// Schemaversion, die nur die Tabellenstruktur beschreibt.
/// <para>
/// <see cref="Current"/> wird <b>nur</b> erhöht, wenn eine Version Daten so schreibt, dass ältere sie nicht mehr
/// verstehen – nicht bei jedem Release. Beim Start trägt jedes Programm seinen Stand ein, wenn er höher ist als der
/// gespeicherte; Programme mit niedrigerem Stand werden abgelehnt („Bitte Ferdinand aktualisieren“).
/// </para>
/// </summary>
public static class DataLevel
{
    /// <summary>Datenstand dieser Programmversion.</summary>
    public const int Current = 1;

    /// <summary>Schlüssel in der Tabelle <c>settings</c>.</summary>
    internal const string Key = "program.data_level";

    /// <summary>
    /// Prüft den Datenstand der Datenbank und trägt <paramref name="level"/> ein, wenn er höher ist (in einer
    /// Schreibtransaktion, damit zwei gleichzeitig startende Programme sich nicht gegenseitig zurücksetzen).
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">Die Datenbank wurde schon von einer neueren Programmversion genutzt.</exception>
    public static void Ensure(Database db, int level = Current)
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var stored = c.ExecuteScalar<string?>($"SELECT value FROM {db.Sql.Settings} WHERE \"key\" = @key;", new { key = Key }, tx);
        var storedLevel = int.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        if (storedLevel > level)
            throw new IncompatibleDatabaseException(db.Location,
                $"Sie wird bereits von einer neueren Ferdinand-Version genutzt (Datenstand {storedLevel}, dieses Programm kennt {level}). " +
                "Bitte Ferdinand aktualisieren.");
        if (storedLevel < level)
            c.Execute(db.Sql.UpsertSetting, new { key = Key, value = level.ToString(CultureInfo.InvariantCulture) }, tx);
        tx.Commit();
    }
}
