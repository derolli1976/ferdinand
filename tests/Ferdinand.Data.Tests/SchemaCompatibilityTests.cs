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
        Assert.Equal(5, SqliteSchema.Version);
        var db = new SqliteDatabase(Path.Combine(_dir, "neu.db"));
        db.EnsureCreated();

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema-v5.txt")).ReplaceLineEndings("\n");
        Assert.Equal(expected, Dump(db));
    }

    /// <summary>
    /// Kopie von <c>schema-v4.db</c>: angelegt mit dem SQL von Ferdinand 0.3.0 (Version 1 + Migrationen 2–4) mit einer
    /// finalisierten Rechnung (2 Positionen), einem Entwurf, einer Absendefirma ohne Preisart und einem Kunden 10001.
    /// </summary>
    private SqliteDatabase CopyOfVersion4()
    {
        var path = Path.Combine(_dir, "ferdinand.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "schema-v4.db"), path);
        return new SqliteDatabase(path);
    }

    [Fact]
    public void Version4_IsMigrated_ToExactlyTheSnapshotStructure_WithBackup()
    {
        var db = CopyOfVersion4();
        db.EnsureCreated();

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema-v5.txt")).ReplaceLineEndings("\n");
        Assert.Equal(expected, Dump(db));

        using var backup = new SqliteConnection($"Data Source={db.BackupPathV4};Pooling=False;Mode=ReadOnly");
        backup.Open();
        Assert.Equal(4, backup.ExecuteScalar<long>("PRAGMA user_version;"));
        Assert.Equal(2, backup.ExecuteScalar<long>("SELECT COUNT(*) FROM invoices;"));
    }

    [Fact]
    public void Version4_KeepsAllData_InvoicesAndSendersBecomeGross()
    {
        var db = CopyOfVersion4();
        db.EnsureCreated();
        db.EnsureCreated(); // erneutes Öffnen ändert nichts

        var invoices = new InvoiceRepository(db);
        var finalized = invoices.Get(1)!;
        Assert.Equal((Core.Model.InvoiceStatus.Finalized, "RE-2026-0001", 2), (finalized.Status, finalized.Number, finalized.Lines.Count));
        Assert.Equal(Core.Model.PriceMode.Gross, finalized.PriceMode);
        Assert.Equal(119m, finalized.Lines[0].UnitPrice);
        Assert.Equal(Core.Model.InvoiceStatus.Draft, invoices.Get(2)!.Status);
        Assert.Equal(2, invoices.List().Count);
        Assert.Equal(Core.Model.PriceMode.Gross, new SenderRepository(db).Get(1)!.PriceMode);
        Assert.Equal("Kunde AG", new RecipientRepository(db).GetByCustomerNumber("10001")!.Address.Name);
    }

    [Fact]
    public void Version4_AfterMigration_FinalizedInvoiceStaysLocked_IncludingPriceMode()
    {
        var db = CopyOfVersion4();
        db.EnsureCreated();
        using var c = db.Open();
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoices SET price_mode = 'Net' WHERE id = 1;")).Message);
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoice_lines SET gross_unit_price = '1' WHERE invoice_id = 1;")).Message);
        c.Execute("UPDATE invoices SET status = 'Sent', sent_at = '2026-11-25T10:00:00.0000000+01:00' WHERE id = 1;");
    }

    [Fact]
    public void Version4_ExistingBackup_IsNotOverwritten()
    {
        var db = CopyOfVersion4();
        File.WriteAllText(db.BackupPathV4, "ältere Sicherung");
        db.EnsureCreated();
        Assert.Equal("ältere Sicherung", File.ReadAllText(db.BackupPathV4));
    }

    /// <summary>Struktur der Datenbank als Text (gleiches Format wie die Momentaufnahme).</summary>
    internal static string Dump(SqliteDatabase db)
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
