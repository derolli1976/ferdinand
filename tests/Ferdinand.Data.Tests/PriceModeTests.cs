using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Phase 11: Preisart je Absendefirma und Rechnung (Schema v5).</summary>
public sealed class PriceModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly long _senderId;

    public PriceModeTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "test.db"));
        _db.EnsureCreated();
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _senderId = _senders.Insert(Sender() with { PriceMode = PriceMode.Net });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static SenderCompany Sender() => new()
    {
        ShortName = "Netto GmbH",
        Address = new Address { Name = "Netto GmbH", Street = "Weg 1", Postcode = "12345", City = "Musterstadt" },
        VatId = "DE999999999",
        Iban = "DE02120300000000202051",
    };

    private Invoice Draft(PriceMode mode, string number = "RE-1", decimal price = 100m) => new()
    {
        SenderId = _senderId,
        PriceMode = mode,
        Number = number,
        InvoiceDate = new DateOnly(2026, 11, 23),
        ServiceDate = new DateOnly(2026, 11, 23),
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new() { Name = "Leistung", Quantity = 1, UnitKey = "STK", UnitPrice = price }],
    };

    private long Finalized(PriceMode mode, string number)
    {
        var id = _invoices.CreateDraft(Draft(mode, number));
        _invoices.MarkFinalized(id, Sender(), $"C:\\Ablage\\{number}.pdf", "hash", DateTimeOffset.Now);
        return id;
    }

    [Fact]
    public void Sender_PriceMode_RoundTrips_AsTextInJson()
    {
        Assert.Equal(PriceMode.Net, _senders.Get(_senderId)!.PriceMode);
        using var c = _db.Open();
        Assert.Contains("\"PriceMode\":\"Net\"", c.ExecuteScalar<string>("SELECT data FROM senders WHERE id = @_senderId;", new { _senderId }));
    }

    [Fact]
    public void Sender_WithoutPriceModeInJson_IsGross()
    {
        using (var c = _db.Open())
            c.Execute("UPDATE senders SET data = json_remove(data, '$.PriceMode') WHERE id = @_senderId;", new { _senderId });
        Assert.Equal(PriceMode.Gross, _senders.Get(_senderId)!.PriceMode);
    }

    [Fact]
    public void Invoice_PriceMode_RoundTrips_AndGrossTotalIsDuePayable()
    {
        var id = _invoices.CreateDraft(Draft(PriceMode.Net));
        Assert.Equal(PriceMode.Net, _invoices.Get(id)!.PriceMode);
        Assert.Equal(119m, _invoices.List().Single().GrossTotal); // 100 netto + 19 USt

        _invoices.UpdateDraft(_invoices.Get(id)! with { PriceMode = PriceMode.Gross });
        Assert.Equal(PriceMode.Gross, _invoices.Get(id)!.PriceMode);
        Assert.Equal(100m, _invoices.List().Single().GrossTotal);
    }

    [Fact]
    public void Duplicate_AndCorrection_KeepPriceModeOfSource()
    {
        var original = Finalized(PriceMode.Net, "RE-1");
        _senders.Update(Sender() with { Id = _senderId, PriceMode = PriceMode.Gross }); // spätere Umstellung der Firma

        Assert.Equal(PriceMode.Net, _invoices.Get(original)!.PriceMode);
        Assert.Equal(PriceMode.Net, _invoices.Get(_invoices.Duplicate(original, new DateOnly(2026, 11, 24)))!.PriceMode);
        Assert.Equal(PriceMode.Net, _invoices.Get(_invoices.CreateCorrection(original, new DateOnly(2026, 11, 24)))!.PriceMode);
    }

    [Fact]
    public void CorrectionState_FullyCorrected_ComparesNetInvoicesOnTheirTotal()
    {
        var original = Finalized(PriceMode.Net, "RE-1");
        var storno = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 24));
        _invoices.UpdateDraft(_invoices.Get(storno)! with { Number = "KO-1" });
        _invoices.MarkFinalized(storno, Sender(), "C:\\Ablage\\KO-1.pdf", "hash", DateTimeOffset.Now);
        Assert.Equal(CorrectionState.FullyCorrected, _invoices.CorrectionStateOf(original));
    }

    [Fact]
    public void ExternalCorrection_TakesGivenPriceMode() =>
        Assert.Equal(PriceMode.Net, _invoices.Get(_invoices.CreateExternalCorrection(_senderId, new DateOnly(2026, 11, 23), PriceMode.Net))!.PriceMode);

    [Fact]
    public void RecentLines_CarryPriceMode_PerMode()
    {
        _invoices.CreateDraft(Draft(PriceMode.Net, "RE-1", 100m));
        _invoices.CreateDraft(Draft(PriceMode.Gross, "RE-2", 119m));

        var lines = _invoices.RecentLines();
        Assert.Contains(lines, l => l is { PriceMode: PriceMode.Net, UnitPrice: 100m });
        Assert.Contains(lines, l => l is { PriceMode: PriceMode.Gross, UnitPrice: 119m });
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void MigrationV4ToV5_ExistingInvoicesAreGross_AndPriceModeIsLocked()
    {
        var path = Path.Combine(_dir, "v4.db");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            c.Execute(Schema.CreateV1());
            c.Execute(Schema.MigrateV2());
            c.Execute(Schema.MigrateV3);
            c.Execute(Schema.MigrateV4);
            c.Execute("PRAGMA user_version = 4;");
            c.Execute("INSERT INTO senders (id, short_name, data, updated_at) VALUES (1, 'A', '{\"ShortName\":\"A\"}', '2026-01-01');");
            c.Execute("""
                INSERT INTO invoices (id, status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total,
                                      created_at, finalized_at, pdf_path, pdf_sha256)
                VALUES (1, 'Finalized', 'Invoice', 1, '{}', '{"Address":{"Name":"K"}}', 'RE-1', '2026-11-01', '119',
                        '2026-11-01T10:00:00.0000000+01:00', '2026-11-01T10:00:00.0000000+01:00', 'a.pdf', 'h');
                """);
        }

        var db = new Database(path);
        db.EnsureCreated();

        Assert.Equal(path + ".v4.bak", db.MigrationBackupPath);
        Assert.Equal(PriceMode.Gross, new InvoiceRepository(db).Get(1)!.PriceMode);
        Assert.Equal(PriceMode.Gross, new SenderRepository(db).Get(1)!.PriceMode);
        using var conn = db.Open();
        var ex = Assert.Throws<SqliteException>(() => conn.Execute("UPDATE invoices SET price_mode = 'Net' WHERE id = 1;"));
        Assert.Contains("invoice_locked", ex.Message);
        Assert.Throws<SqliteException>(() => conn.Execute("UPDATE invoices SET status = 'Sent', sent_at = '2026-11-02T10:00:00.0000000+01:00', price_mode = 'Net' WHERE id = 1;"));
        conn.Execute("UPDATE invoices SET status = 'Sent', sent_at = '2026-11-02T10:00:00.0000000+01:00' WHERE id = 1;"); // Versand bleibt erlaubt
    }

    [Fact]
    public void PriceMode_CheckConstraint_RejectsUnknownValues()
    {
        var id = _invoices.CreateDraft(Draft(PriceMode.Net));
        using var c = _db.Open();
        Assert.Throws<SqliteException>(() => c.Execute("UPDATE invoices SET price_mode = 'Brutto' WHERE id = @id;", new { id }));
    }
}
