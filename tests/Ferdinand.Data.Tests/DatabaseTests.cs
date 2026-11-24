using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Anlegen und Öffnen der Datenbank, Schutz vor unpassenden Dateien, eindeutige Ablagepfade und Kürzel.</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));

    public DatabaseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private const string FinalizedInsert = """
        INSERT INTO invoices (status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total, created_at, finalized_at, pdf_path, pdf_sha256)
        VALUES ('Finalized', 'Invoice', 1, '{}', '{"Address":{"Name":"Kunde"}}', @number, '2026-11-01', '11.90',
                '2026-11-01T00:00:00.0000000+01:00', '2026-11-01T00:00:00.0000000+01:00', @path, 'h');
        """;

    private SqliteDatabase Create(string name)
    {
        var db = new SqliteDatabase(Path.Combine(_dir, name));
        db.EnsureCreated();
        return db;
    }

    private static long UserVersion(SqliteDatabase db)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("PRAGMA user_version;");
    }

    [Fact]
    public void NewDatabase_HasCurrentVersion_DeleteJournal_SynchronousFull()
    {
        var db = Create("frisch.db");
        db.EnsureCreated(); // erneutes Öffnen ändert nichts

        Assert.Equal(SqliteSchema.Version, UserVersion(db));
        using var c = db.Open();
        Assert.Equal("delete", c.ExecuteScalar<string>("PRAGMA journal_mode;"));
        Assert.Equal(2, c.ExecuteScalar<long>("PRAGMA synchronous;")); // 2 = FULL
        Assert.Equal(1, c.ExecuteScalar<long>("PRAGMA foreign_keys;"));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Amounts_AreStoredAsText_AndPdfsAreNotStored()
    {
        var db = Create("text.db");
        var senderId = new SenderRepository(db).Insert(new Ferdinand.Core.Model.SenderCompany { ShortName = "F" });
        var invoices = new InvoiceRepository(db);
        var id = invoices.CreateDraft(new Ferdinand.Core.Model.Invoice
        {
            SenderId = senderId, InvoiceDate = new DateOnly(2026, 11, 24), Number = "RE-1",
            Lines = [new() { Name = "A", Quantity = 1.5m, UnitKey = "STK", UnitPrice = 2.50m }],
        });
        using (var c = db.Open())
            Assert.Equal("text", c.ExecuteScalar<string>("SELECT typeof(quantity) FROM invoice_lines LIMIT 1"));

        // SQLite legt PDFs nur im Dateisystem ab
        Assert.Throws<NotSupportedException>(() =>
            invoices.MarkFinalized(id, new Ferdinand.Core.Model.SenderCompany(), "RE-1.pdf", "hash", DateTimeOffset.Now, pdf: [1]));
        Assert.Null(invoices.GetPdf(id));
    }

    [Theory]
    [InlineData(SqliteSchema.Version + 1, "neueren Programmversion")]
    [InlineData(3, "unbekannte Schemaversion")]
    [InlineData(1, "unbekannte Schemaversion")]
    public void OtherSchemaVersion_IsRejected_AndLeftUnchanged(int version, string expected)
    {
        var db = Create("andere.db");
        using (var c = db.Open()) c.Execute($"PRAGMA user_version = {version};");

        var ex = Assert.Throws<IncompatibleDatabaseException>(db.EnsureCreated);
        Assert.Contains(expected, ex.Message);
        Assert.Equal(db.FilePath, ex.Location);
        Assert.Equal(version, UserVersion(db));
    }

    [Fact]
    public void WalDatabase_IsRejected()
    {
        var db = Create("wal.db");
        using (var c = db.Open())
            Assert.Equal("wal", c.ExecuteScalar<string>("PRAGMA journal_mode = WAL;"));

        var ex = Assert.Throws<IncompatibleDatabaseException>(new SqliteDatabase(db.FilePath).EnsureCreated);
        Assert.Contains("WAL", ex.Message);
    }

    [Fact]
    public void PdfPath_IsUniqueAmongFinalized_IgnoringCase_DraftsExcluded()
    {
        var db = Create("pfade.db");
        using var c = db.Open();
        c.Execute("INSERT INTO senders (id, short_name, data, updated_at) VALUES (1, 'F', '{}', '2026-11-01');");
        c.Execute(FinalizedInsert, new { number = "RE-1", path = @"F\2026\RE-1.pdf" });

        var ex = Assert.Throws<SqliteException>(() => c.Execute(FinalizedInsert, new { number = "RE-2", path = @"f\2026\re-1.PDF" }));
        Assert.Contains("invoices.pdf_path", ex.Message);
        // Entwürfe sind nicht betroffen
        c.Execute("""
            INSERT INTO invoices (status, kind, sender_id, recipient, invoice_date, gross_total, created_at, pdf_path)
            VALUES ('Draft', 'Invoice', 1, '{}', '2026-11-01', '0', '2026-11-01T00:00:00.0000000+01:00', 'F\2026\RE-1.pdf');
            """);
    }

    [Fact]
    public void MarkFinalized_SamePdfPath_ThrowsDuplicatePdfPath()
    {
        var db = Create("pfad.db");
        var senders = new SenderRepository(db);
        var invoices = new InvoiceRepository(db);
        var senderId = senders.Insert(new SenderCompany { ShortName = "F" });
        Invoice Draft(string number) => new()
        {
            SenderId = senderId, Number = number, InvoiceDate = new DateOnly(2026, 11, 21),
            Lines = [new InvoiceLine { Name = "A", Quantity = 1, UnitPrice = 1m }],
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
        var db = Create("kurz.db");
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
