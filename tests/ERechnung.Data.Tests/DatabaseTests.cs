using Dapper;
using ERechnung.Core.Model;
using Microsoft.Data.Sqlite;

namespace ERechnung.Data.Tests;

/// <summary>Phase 5b – Soll: Schema v3 (C2), Journal-Modus, neuere Version, Sicherung vor Migration (C3), eindeutiges Kürzel.</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-tests", Guid.NewGuid().ToString("N"));

    public DatabaseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static readonly string Finalized = """
        INSERT INTO invoices (status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total, created_at, finalized_at, pdf_path, pdf_sha256)
        VALUES ('Finalized', 'Invoice', 1, '{}', '{"Address":{"Name":"Kunde"}}', @number, '2026-11-01', '11.90',
                '2026-11-01T00:00:00.0000000+01:00', '2026-11-01T00:00:00.0000000+01:00', @path, 'h');
        """;

    /// <summary>Datenbank im Stand von Version 2 mit zwei finalisierten Rechnungen.</summary>
    private string CreateV2(string path2)
    {
        var path = Path.Combine(_dir, "alt.db");
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        c.Execute(Schema.CreateV1());
        c.Execute(Schema.MigrateV2());
        c.Execute("PRAGMA user_version = 2;");
        c.Execute("INSERT INTO senders (id, short_name, data, updated_at) VALUES (1, 'F', '{}', '2026-11-01');");
        c.Execute(Finalized, new { number = "RE-1", path = @"F\2026\RE-1.pdf" });
        c.Execute(Finalized, new { number = "RE-2", path = path2 });
        return path;
    }

    private static long UserVersion(Database db)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("PRAGMA user_version;");
    }

    [Fact]
    public void MigrationV2ToV3_CreatesBackup_AndUniquePdfPathIndex()
    {
        var path = CreateV2(@"F\2026\RE-2.pdf");
        var db = new Database(path);
        db.EnsureCreated();

        Assert.Equal(Schema.Version, UserVersion(db));
        Assert.Equal(path + ".v2.bak", db.MigrationBackupPath);
        Assert.True(File.Exists(path + ".v2.bak"));
        using (var backup = new SqliteConnection($"Data Source={path}.v2.bak;Pooling=False"))
        {
            backup.Open();
            Assert.Equal(2, backup.ExecuteScalar<long>("PRAGMA user_version;"));
            Assert.Equal(2, backup.ExecuteScalar<long>("SELECT COUNT(*) FROM invoices;"));
        }

        using var c = db.Open();
        var ex = Assert.Throws<SqliteException>(() => c.Execute(Finalized, new { number = "RE-3", path = @"f\2026\re-1.PDF" }));
        Assert.Contains("invoices.pdf_path", ex.Message);
        // Entwürfe und fehlende Pfade sind nicht betroffen
        c.Execute("""
            INSERT INTO invoices (status, kind, sender_id, recipient, invoice_date, gross_total, created_at, pdf_path)
            VALUES ('Draft', 'Invoice', 1, '{}', '2026-11-01', '0', '2026-11-01T00:00:00.0000000+01:00', 'F\2026\RE-1.pdf');
            """);
    }

    [Fact]
    public void Migration_KeepsExistingBackup()
    {
        var path = CreateV2(@"F\2026\RE-2.pdf");
        File.WriteAllText(path + ".v2.bak", "ältere Sicherung");
        new Database(path).EnsureCreated();
        Assert.Equal("ältere Sicherung", File.ReadAllText(path + ".v2.bak"));
    }

    [Fact]
    public void Migration_WithDuplicatePdfPaths_FailsClearly_AndLeavesDatabaseUnchanged()
    {
        var path = CreateV2(@"f\2026\RE-1.PDF"); // gleicher Pfad wie RE-1, andere Schreibweise
        var db = new Database(path);

        var ex = Assert.Throws<DatabaseMigrationException>(db.EnsureCreated);
        Assert.Contains("dieselbe Ablagedatei", ex.Message);
        Assert.Contains("RE-1", ex.Message);
        Assert.Equal(2, UserVersion(db));
        Assert.True(File.Exists(path + ".v2.bak"));
    }

    [Fact]
    public void NewerSchemaVersion_IsRejected()
    {
        var path = Path.Combine(_dir, "neu.db");
        var db = new Database(path);
        db.EnsureCreated();
        using (var c = db.Open()) c.Execute($"PRAGMA user_version = {Schema.Version + 1};");

        var ex = Assert.Throws<NewerDatabaseVersionException>(db.EnsureCreated);
        Assert.StartsWith("Die Datenbank stammt von einer neueren Programmversion", ex.Message);
        Assert.Equal(Schema.Version + 1, ex.FileVersion);
        Assert.Equal(Schema.Version + 1, UserVersion(db)); // unverändert
        Assert.False(File.Exists(db.BackupPath(Schema.Version + 1)));
    }

    [Fact]
    public void NewDatabase_HasNoBackup_AndNoJournalReset()
    {
        var db = new Database(Path.Combine(_dir, "frisch.db"));
        db.EnsureCreated();
        Assert.Null(db.MigrationBackupPath);
        Assert.False(db.JournalModeWasReset);
        Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
    }

    [Fact]
    public void WalMode_IsResetToDelete_SynchronousFull()
    {
        var path = Path.Combine(_dir, "wal.db");
        var db = new Database(path);
        db.EnsureCreated();
        using (var c = db.Open())
            Assert.Equal("wal", c.ExecuteScalar<string>("PRAGMA journal_mode = WAL;"));

        var reopened = new Database(path);
        reopened.EnsureCreated();
        Assert.True(reopened.JournalModeWasReset);
        using (var c = reopened.Open())
        {
            Assert.Equal("delete", c.ExecuteScalar<string>("PRAGMA journal_mode;"));
            Assert.Equal(2, c.ExecuteScalar<long>("PRAGMA synchronous;")); // 2 = FULL
        }

        var again = new Database(path);
        again.EnsureCreated();
        Assert.False(again.JournalModeWasReset);
    }

    [Fact]
    public void MarkFinalized_SamePdfPath_ThrowsDuplicatePdfPath()
    {
        var db = new Database(Path.Combine(_dir, "pfad.db"));
        db.EnsureCreated();
        var senders = new SenderRepository(db);
        var invoices = new InvoiceRepository(db);
        var senderId = senders.Insert(new SenderCompany { ShortName = "F" });
        Invoice Draft(string number) => new()
        {
            SenderId = senderId, Number = number, InvoiceDate = new DateOnly(2026, 11, 21),
            Lines = [new InvoiceLine { Name = "A", Quantity = 1, GrossUnitPrice = 1m }],
        };

        invoices.MarkFinalized(invoices.CreateDraft(Draft("RE-1")), new SenderCompany(), @"F\2026\RE-1.pdf", "h", DateTimeOffset.Now);
        var second = invoices.CreateDraft(Draft("RE-2"));
        var ex = Assert.Throws<DuplicatePdfPathException>(() =>
            invoices.MarkFinalized(second, new SenderCompany(), @"f\2026\re-1.pdf", "h", DateTimeOffset.Now));
        Assert.Equal(@"f\2026\re-1.pdf", ex.PdfPath);
        Assert.Equal(InvoiceStatus.Draft, invoices.Get(second)!.Status);
    }

    [Fact]
    public void ShortNameInUse_ComparesArchiveFolderCaseInsensitive()
    {
        var db = new Database(Path.Combine(_dir, "kurz.db"));
        db.EnsureCreated();
        var senders = new SenderRepository(db);
        var etiketten = senders.Insert(new SenderCompany { ShortName = "Etiketten" });
        senders.Insert(new SenderCompany { ShortName = "", Address = new Address { Name = "Druck GmbH" } });

        Assert.True(senders.ShortNameInUse("etiketten", 0));
        Assert.True(senders.ShortNameInUse(" ETIKETTEN. ", 0));   // gleicher Ordnername nach SafeName
        Assert.False(senders.ShortNameInUse("Etiketten", etiketten)); // die Firma selbst
        Assert.True(senders.ShortNameInUse("druck gmbh", 0));      // Ordner aus dem Firmennamen
        Assert.False(senders.ShortNameInUse("Verpackung", 0));
    }
}
