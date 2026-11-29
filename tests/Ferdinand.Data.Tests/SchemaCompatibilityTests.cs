using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Eine neu angelegte Datenbank muss genau die Struktur haben, auf die ältere Datenbanken umgestellt werden (Spalten,
/// Fremdschlüssel, CHECK-Regeln, Indizes, Sperr-Trigger) – festgehalten in der Momentaufnahme
/// <c>schema-v8.txt</c>. Ändert sich das Schema, braucht es eine neue Schemaversion samt Migration – und eine neue
/// Momentaufnahme (Umgebungsvariable <c>FERDINAND_UPDATE_SNAPSHOTS=1</c>). Umgestellt werden Datenbanken mit Schema 4
/// (<c>schema-v4.db</c>, Ferdinand 0.3.0), 5 (<c>schema-v5.db</c>, FERDInAND 0.6.0) und 6
/// (<c>schema-v6.db</c>, FERDInAND 0.7.0) und 7 (<c>schema-v7.db</c>, Schema 7, angelegt mit Stand b934fb2).
/// </summary>
public sealed partial class SchemaCompatibilityTests : IDisposable
{
    private static readonly bool UpdateSnapshots = Environment.GetEnvironmentVariable("FERDINAND_UPDATE_SNAPSHOTS") == "1";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));

    public SchemaCompatibilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string SnapshotPath => RepoPaths.File(Path.Combine("tests", "Ferdinand.Data.Tests", $"schema-v{SqliteSchema.Version}.txt"));

    private static string Expected() => File.ReadAllText(SnapshotPath).ReplaceLineEndings("\n");

    [Fact]
    public void NewDatabase_MatchesSnapshot()
    {
        Assert.Equal(8, SqliteSchema.Version);
        var db = new SqliteDatabase(Path.Combine(_dir, "neu.db"));
        db.EnsureCreated();

        if (UpdateSnapshots) File.WriteAllText(SnapshotPath, Dump(db));
        Assert.Equal(Expected(), Dump(db));
    }

    /// <summary>
    /// Kopie von <c>schema-v5.db</c>: angelegt von FERDInAND 0.6.0 (Schema 5) mit Absendefirma, Kunde 10001, einer
    /// finalisierten Rechnung RE-2026-0001, einem Entwurf RE-2026-0002 und einer Admin-PIN.
    /// </summary>
    private SqliteDatabase CopyOfVersion5()
    {
        var path = Path.Combine(_dir, "ferdinand.db");
        File.Copy(RepoPaths.File(Path.Combine("tests", "Ferdinand.Data.Tests", "schema-v5.db")), path);
        return new SqliteDatabase(path);
    }

    [Fact]
    public void Version5_IsMigrated_ToExactlyTheSnapshotStructure_WithBackup_KeepingAllData()
    {
        var db = CopyOfVersion5();
        db.EnsureCreated();
        db.EnsureCreated(); // erneutes Öffnen ändert nichts

        Assert.Equal(Expected(), Dump(db));
        using (var backup = new SqliteConnection($"Data Source={db.BackupPathV5};Pooling=False;Mode=ReadOnly"))
        {
            backup.Open();
            Assert.Equal(5, backup.ExecuteScalar<long>("PRAGMA user_version;"));
        }

        var invoices = new InvoiceRepository(db);
        Assert.Equal((Core.Model.InvoiceStatus.Finalized, "RE-2026-0001"), (invoices.Get(1)!.Status, invoices.Get(1)!.Number));
        Assert.Equal(Core.Model.InvoiceStatus.Draft, invoices.Get(2)!.Status);
        Assert.Equal("Kunde AG", new RecipientRepository(db).GetByCustomerNumber("10001")!.Address.Name);
        Assert.Equal("prüfwert", new SettingsRepository(db).Get("admin_pin"));
        using var c = db.Open();
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log;")); // kein nachträglicher Bestand
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoices SET free_text = 'x' WHERE id = 1;")).Message);
    }

    [Fact]
    public void Version5_ExistingBackup_IsNotOverwritten()
    {
        var db = CopyOfVersion5();
        File.WriteAllText(db.BackupPathV5, "ältere Sicherung");
        db.EnsureCreated();
        Assert.Equal("ältere Sicherung", File.ReadAllText(db.BackupPathV5));
    }

    /// <summary>
    /// Kopie von <c>schema-v6.db</c>: angelegt von FERDInAND 0.7.0 (Schema 6) mit Absendefirma, Kunde 10001, einer
    /// finalisierten Rechnung RE-2026-0001, einem Entwurf RE-2026-0002, einer Admin-PIN und Protokolleinträgen.
    /// </summary>
    private SqliteDatabase CopyOfVersion6()
    {
        var path = Path.Combine(_dir, "ferdinand.db");
        File.Copy(RepoPaths.File(Path.Combine("tests", "Ferdinand.Data.Tests", "schema-v6.db")), path);
        return new SqliteDatabase(path) { Actor = new AuditActor(@"MUSTER\mmuster", "TS01") };
    }

    [Fact]
    public void Version6_IsMigrated_ToExactlyTheSnapshotStructure_WithBackup_KeepingAllData()
    {
        var db = CopyOfVersion6();
        db.EnsureCreated();
        db.EnsureCreated(); // erneutes Öffnen ändert nichts

        Assert.Equal(Expected(), Dump(db));
        using (var backup = new SqliteConnection($"Data Source={db.BackupPathV6};Pooling=False;Mode=ReadOnly"))
        {
            backup.Open();
            Assert.Equal(6, backup.ExecuteScalar<long>("PRAGMA user_version;"));
        }

        var invoices = new InvoiceRepository(db);
        Assert.Equal((Core.Model.InvoiceStatus.Finalized, "RE-2026-0001"), (invoices.Get(1)!.Status, invoices.Get(1)!.Number));
        Assert.Equal(Core.Model.InvoiceStatus.Draft, invoices.Get(2)!.Status);
        Assert.Equal("Kunde AG", new RecipientRepository(db).GetByCustomerNumber("10001")!.Address.Name);
        Assert.Equal("prüfwert", new SettingsRepository(db).Get("admin_pin"));
        Assert.Equal(@"MUSTER\mmuster", new AuditRepository(db).ForEntity(AuditEntity.Invoice, 1)[0].UserName);

        // Summen je Steuergruppe der vor Schema 7 finalisierten Rechnung werden beim Start ergänzt
        Assert.Equal(1, invoices.CompleteTotals());
        Assert.Equal(0, invoices.CompleteTotals());

        var settings = new UserSettingsRepository(db);
        settings.Set("invoice_list.columns", "[]");
        Assert.Equal("[]", settings.Get("invoice_list.columns"));
    }

    /// <summary>
    /// Kopie von <c>schema-v7.db</c>: Schema 7, angelegt mit dem Stand b934fb2 (Struktur wie 0.8.x) mit Absendefirma, Kunde 10001, einer
    /// versendeten Rechnung RE-2026-0001, einer finalisierten Korrektur RK-2026-0001 (mit Summen), einem Entwurf
    /// RE-2026-0002, Admin-PIN, Benutzereinstellung und Protokoll.
    /// </summary>
    private SqliteDatabase CopyOfVersion7()
    {
        var path = Path.Combine(_dir, "ferdinand.db");
        File.Copy(RepoPaths.File(Path.Combine("tests", "Ferdinand.Data.Tests", "schema-v7.db")), path);
        return new SqliteDatabase(path) { Actor = new AuditActor(@"MUSTER\mmuster", "TS01") };
    }

    [Fact]
    public void Version7_IsMigrated_ToExactlyTheSnapshotStructure_WithBackup_KeepingAllData()
    {
        var db = CopyOfVersion7();
        db.EnsureCreated();
        db.EnsureCreated(); // erneutes Öffnen ändert nichts

        Assert.Equal(Expected(), Dump(db));
        using (var backup = new SqliteConnection($"Data Source={db.BackupPathV7};Pooling=False;Mode=ReadOnly"))
        {
            backup.Open();
            Assert.Equal(7, backup.ExecuteScalar<long>("PRAGMA user_version;"));
        }

        var invoices = new InvoiceRepository(db);
        var sent = invoices.Get(1)!;
        Assert.Equal((Core.Model.InvoiceStatus.Sent, "RE-2026-0001", Core.Model.DocumentType.Invoice), (sent.Status, sent.Number, sent.DocumentType));
        Assert.Equal((Core.Model.ReviewStatus.None, Core.Model.OfferDecision.None), (sent.ReviewStatus, sent.OfferDecision));
        Assert.Equal(Core.Model.InvoiceKind.Correction, invoices.Get(2)!.Kind);
        Assert.Equal(Core.Model.InvoiceStatus.Draft, invoices.Get(3)!.Status);
        Assert.Equal(3, invoices.List().Count);
        Assert.Equal(0, invoices.CompleteTotals());
        Assert.Equal("[]", new UserSettingsRepository(db).Get("invoice_list.columns"));
        Assert.Equal("prüfwert", new SettingsRepository(db).Get("admin_pin"));
        Assert.NotEmpty(new AuditRepository(db).ForEntity(AuditEntity.Invoice, 1));
        using var c = db.Open();
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoices SET seller_order_reference = 'x' WHERE id = 1;")).Message);
        Assert.Equal(0, c.ExecuteScalar<long>("PRAGMA foreign_key_check;"));
    }

    [Fact]
    public void Version7_ExistingBackup_IsNotOverwritten()
    {
        var db = CopyOfVersion7();
        File.WriteAllText(db.BackupPathV7, "ältere Sicherung");
        db.EnsureCreated();
        Assert.Equal("ältere Sicherung", File.ReadAllText(db.BackupPathV7));
    }

    [Fact]
    public void AuditLog_EntriesCanBeAdded_ButNeverChangedOrDeleted()
    {
        var db = new SqliteDatabase(Path.Combine(_dir, "neu.db"));
        db.EnsureCreated();
        using var c = db.Open();
        c.Execute("""
            INSERT INTO audit_log (at, user_name, machine, entity, entity_id, label, action, changes)
            VALUES ('2026-11-26T09:00:00.0000000+01:00', 'DOMAENE\mmuster', 'TS01', 'invoice', 1, 'RE-1', 'created', NULL);
            """);
        Assert.Contains("audit_log_locked", Assert.Throws<SqliteException>(() => c.Execute("UPDATE audit_log SET user_name = 'x';")).Message);
        Assert.Contains("audit_log_locked", Assert.Throws<SqliteException>(() => c.Execute("DELETE FROM audit_log;")).Message);
        Assert.Contains("CHECK", Assert.Throws<SqliteException>(() => c.Execute("""
            INSERT INTO audit_log (at, user_name, entity, action) VALUES ('2026-11-26T09:00:00.0000000+01:00', 'x', 'unbekannt', 'created');
            """)).Message);
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log;"));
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

        Assert.Equal(Expected(), Dump(db)); // 4 → 5 → 6 → 7 → 8 in einem Schritt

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
