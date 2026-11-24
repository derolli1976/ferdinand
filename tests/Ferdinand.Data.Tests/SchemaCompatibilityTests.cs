using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Eine neu angelegte Datenbank muss genau die Struktur der bereits im Einsatz befindlichen Datenbanken mit der
/// aktuellen Schemaversion haben (Spalten, Fremdschlüssel, CHECK-Regeln, Indizes, Sperr-Trigger). Die Momentaufnahme
/// <c>schema-v5.txt</c> stammt aus einer Datenbank, die das ausgelieferte Programm angelegt hat. Ändert sich das Schema,
/// braucht es eine neue Schemaversion samt Migration – und eine neue Momentaufnahme.
/// </summary>
public sealed partial class SchemaCompatibilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));

    public SchemaCompatibilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void NewDatabase_MatchesSnapshotOfDeployedSchema()
    {
        Assert.Equal(5, Schema.Version);
        var db = new Database(Path.Combine(_dir, "neu.db"));
        db.EnsureCreated();

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema-v5.txt")).ReplaceLineEndings("\n");
        Assert.Equal(expected, Dump(db));
    }

    /// <summary>Struktur der Datenbank als Text (gleiches Format wie die Momentaufnahme).</summary>
    internal static string Dump(Database db)
    {
        using var c = db.Open();
        var lines = new List<string> { $"user_version={c.ExecuteScalar<long>("PRAGMA user_version;")}" };
        foreach (var table in c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;").ToList())
        {
            lines.Add("TABLE " + table);
            foreach (var col in c.Query($"SELECT name, type, \"notnull\" AS nn, dflt_value AS dflt, pk FROM pragma_table_info('{table}') ORDER BY cid;"))
                lines.Add($"  col {col.name}|{col.type}|{col.nn}|{col.dflt ?? ""}|{col.pk}");
            foreach (var fk in c.Query($"SELECT \"table\" AS target, \"from\" AS source, \"to\" AS dest, on_update, on_delete FROM pragma_foreign_key_list('{table}') ORDER BY id, seq;"))
                lines.Add($"  fk {fk.target}|{fk.source}|{fk.dest}|{fk.on_update}|{fk.on_delete}");
            var sql = c.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = @table;", new { table })!;
            lines.AddRange(CheckPattern().Matches(sql).Select(m => "  " + Normalize(m.Value)).Order(StringComparer.Ordinal));
        }
        foreach (var item in c.Query("SELECT type, name, sql FROM sqlite_master WHERE type IN ('index', 'trigger') AND sql IS NOT NULL ORDER BY type, name;"))
            lines.Add($"{((string)item.type).ToUpperInvariant()} {item.name}: {Normalize((string)item.sql)}");
        return string.Join("\n", lines) + "\n";
    }

    private static string Normalize(string sql) => WhitespacePattern().Replace(sql, " ").Trim();

    [GeneratedRegex(@"CHECK \((?:[^()]|\([^()]*\))*\)")]
    private static partial Regex CheckPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
