using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Phase 5: Storno/Korrektur mit festem Bezug, Korrekturstand, Schema-Migration v1 → v2.</summary>
public sealed class CorrectionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly long _senderId;
    private static readonly DateOnly Today = new(2026, 11, 23);

    public CorrectionTests()
    {
        _db = new Database(Path.Combine(_dir, "test.db"));
        _db.EnsureCreated();
        _invoices = new InvoiceRepository(_db);
        _senderId = new SenderRepository(_db).Insert(new SenderCompany
        {
            ShortName = "Firma", Address = new Address { Name = "Firma GmbH", Street = "Weg 1", Postcode = "12345", City = "Ort" },
            VatId = "DE999999999", Iban = "DE02120300000000202051",
        });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static InvoiceLine Line(decimal qty, decimal price, decimal rate = 19m) =>
        new() { Name = "Artikel", Quantity = qty, UnitKey = "STK", GrossUnitPrice = price, TaxRate = rate };

    private long Finalized(string number, Invoice? template = null)
    {
        var id = _invoices.CreateDraft((template ?? new Invoice
        {
            SenderId = _senderId, InvoiceDate = Today, ServiceDate = Today, PaymentTerms = "14 Tage netto", DueDate = Today.AddDays(14),
            FreeText = "Vielen Dank für Ihren Auftrag.",
            Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
            Lines = [Line(10, 11.90m), Line(2, 10.70m, 7m)],
        }) with { Number = number });
        _invoices.MarkFinalized(id, new SenderCompany(), $"{number}.pdf", "hash", DateTimeOffset.Now);
        return id;
    }

    private void Finalize(long draftId, string number)
    {
        _invoices.UpdateDraft(_invoices.Get(draftId)! with { Number = number });
        _invoices.MarkFinalized(draftId, new SenderCompany(), $"{number}.pdf", "hash", DateTimeOffset.Now);
    }

    [Fact]
    public void CreateCorrection_SetsLinkFlagAndRefundNote_RoundTrips()
    {
        var original = Finalized("RE-1");
        var storno = _invoices.Get(_invoices.CreateCorrection(original, Today, cancellation: true))!;

        Assert.Equal(InvoiceKind.Correction, storno.Kind);
        Assert.Equal(original, storno.CorrectedInvoiceId);
        Assert.True(storno.IsCancellation);
        Assert.Equal("RE-1", storno.CorrectedInvoiceNumber);
        Assert.Equal(CorrectionTexts.RefundNote, storno.PaymentTerms);
        Assert.Null(storno.DueDate);
        Assert.Null(storno.FreeText);
        Assert.Equal(2, storno.Lines.Count);

        _invoices.UpdateDraft(storno with { FreeText = "geändert" });   // Speichern behält Bezug und Kennzeichen
        var reloaded = _invoices.Get(storno.Id)!;
        Assert.Equal(original, reloaded.CorrectedInvoiceId);
        Assert.True(reloaded.IsCancellation);
    }

    [Fact]
    public void CorrectionState_And_Summary()
    {
        var original = Finalized("RE-1");
        var draft = _invoices.CreateCorrection(original, Today);
        Assert.Equal(CorrectionState.None, _invoices.CorrectionStateOf(original)); // Entwürfe zählen nicht
        Assert.Empty(_invoices.FinalCorrectionsOf(original));

        _invoices.UpdateDraft(_invoices.Get(draft)! with { Lines = [Line(1, 11.90m)] });
        Finalize(draft, "KO-1");
        Assert.Equal(CorrectionState.Partial, _invoices.CorrectionStateOf(original));
        var summary = _invoices.List().Single(s => s.Id == original);
        Assert.Equal(CorrectionState.Partial, summary.CorrectionState);
        var corr = _invoices.List().Single(s => s.Id == draft);
        Assert.Equal("RE-1", corr.CorrectedInvoiceNumber);
        Assert.False(corr.IsCancellation);

        // Rest vollständig korrigieren → „vollständig korrigiert“
        var rest = _invoices.CreateCorrection(original, Today);
        _invoices.UpdateDraft(_invoices.Get(rest)! with { Lines = [Line(9, 11.90m), Line(2, 10.70m, 7m)] });
        Finalize(rest, "KO-2");
        Assert.Equal(CorrectionState.FullyCorrected, _invoices.List().Single(s => s.Id == original).CorrectionState);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today));
    }

    [Fact]
    public void Storno_MarksOriginalCancelled_BlocksFurtherCorrections()
    {
        var original = Finalized("RE-1");
        Finalize(_invoices.CreateCorrection(original, Today, cancellation: true), "ST-1");

        Assert.Equal(CorrectionState.Cancelled, _invoices.List().Single(s => s.Id == original).CorrectionState);
        Assert.True(_invoices.List().Single(s => s.Number == "ST-1").IsCancellation);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today));
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today, cancellation: true));
    }

    [Fact]
    public void Storno_AfterPartial_And_CorrectionOfCorrection_AreRejected()
    {
        var original = Finalized("RE-1");
        var partial = _invoices.CreateCorrection(original, Today);
        _invoices.UpdateDraft(_invoices.Get(partial)! with { Lines = [Line(1, 11.90m)] });
        Finalize(partial, "KO-1");

        Assert.Contains("teilweise korrigiert",
            Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today, cancellation: true)).Message);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(partial, Today));
        Assert.Throws<InvalidOperationException>(() => _invoices.Duplicate(partial, Today));
    }

    [Fact]
    public void ExternalCorrection_HasNoLink()
    {
        var id = _invoices.CreateExternalCorrection(_senderId, Today);
        var inv = _invoices.Get(id)!;
        Assert.Equal(InvoiceKind.Correction, inv.Kind);
        Assert.Null(inv.CorrectedInvoiceId);
        Assert.False(inv.IsCancellation);
        Assert.Equal(CorrectionTexts.RefundNote, inv.PaymentTerms);
    }

    [Fact]
    public void FinalizedCorrection_LinkAndFlag_AreLocked()
    {
        var original = Finalized("RE-1");
        var other = Finalized("RE-2");
        var storno = _invoices.CreateCorrection(original, Today, cancellation: true);
        Finalize(storno, "ST-1");

        using var c = _db.Open();
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoices SET corrected_invoice_id = @other WHERE id = @storno;", new { other, storno })).Message);
        Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE invoices SET is_cancellation = 0 WHERE id = @storno;", new { storno })).Message);
        // Finalized → Sent bleibt erlaubt
        _invoices.MarkSent(storno, DateTimeOffset.Now);
    }

    [Fact]
    public void Migration_FromV1_KeepsData_OldCorrectionsBecomeExternal()
    {
        var path = Path.Combine(_dir, "alt.db");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            c.Execute(Schema.CreateV1());
            c.Execute("PRAGMA user_version = 1;");
            c.Execute("""
                INSERT INTO senders (id, short_name, data, updated_at) VALUES (1, 'F', '{}', '2026-11-01');
                INSERT INTO invoices (id, status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total, created_at, finalized_at, pdf_sha256)
                VALUES (1, 'Finalized', 'Invoice', 1, '{}', '{"Address":{"Name":"Kunde"}}', 'RE-1', '2026-11-01', '11.90', '2026-11-01T00:00:00.0000000+01:00', '2026-11-01T00:00:00.0000000+01:00', 'h');
                INSERT INTO invoices (id, status, kind, sender_id, recipient, number, invoice_date, corrected_invoice_number, gross_total, created_at)
                VALUES (2, 'Draft', 'Correction', 1, '{"Address":{"Name":"Kunde"}}', NULL, '2026-11-02', 'ALT-7', '0', '2026-11-02T00:00:00.0000000+01:00');
                """);
        }

        var db = new Database(path);
        db.EnsureCreated();
        db.EnsureCreated(); // idempotent
        var repo = new InvoiceRepository(db);

        using (var c = db.Open())
        {
            Assert.Equal(Schema.Version, c.ExecuteScalar<long>("PRAGMA user_version;"));
            Assert.Contains("invoice_locked", Assert.Throws<SqliteException>(() =>
                c.Execute("UPDATE invoices SET corrected_invoice_id = 2 WHERE id = 1;")).Message);
        }
        var old = repo.Get(2)!;
        Assert.Equal(InvoiceKind.Correction, old.Kind);
        Assert.Null(old.CorrectedInvoiceId);        // alte Korrektur → wie Altrechnungs-Korrektur
        Assert.False(old.IsCancellation);
        Assert.Equal("ALT-7", old.CorrectedInvoiceNumber);
        Assert.Equal(CorrectionState.None, repo.List().Single(s => s.Id == 1).CorrectionState);
    }

    [Fact]
    public void FreshAndMigratedSchema_AreIdentical()
    {
        static string Dump(Database db)
        {
            using var c = db.Open();
            return string.Join("\n", c.Query<string>("SELECT type || ':' || name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name;"))
                   + "\n" + string.Join(",", c.Query<string>("SELECT name FROM pragma_table_info('invoices') ORDER BY name;"));
        }

        var path = Path.Combine(_dir, "v1.db");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            c.Execute(Schema.CreateV1());
            c.Execute("PRAGMA user_version = 1;");
        }
        var migrated = new Database(path);
        migrated.EnsureCreated();
        Assert.Equal(Dump(_db), Dump(migrated));
    }

    // ------------------------------------------------------------------ Phase 5b (B1, B2)

    [Fact]
    public void UpdateDraft_DoesNotChangeKindLinkOrCancellationFlag_ButLegacyReference()
    {
        var original = Finalized("RE-1");
        var storno = _invoices.Get(_invoices.CreateCorrection(original, Today, cancellation: true))!;

        _invoices.UpdateDraft(storno with { Kind = InvoiceKind.Invoice, CorrectedInvoiceId = null, IsCancellation = false });
        var reloaded = _invoices.Get(storno.Id)!;
        Assert.Equal(InvoiceKind.Correction, reloaded.Kind);
        Assert.Equal(original, reloaded.CorrectedInvoiceId);
        Assert.True(reloaded.IsCancellation);

        // Korrektur zu einer Altrechnung: Nummer/Datum der Ursprungsrechnung bleiben änderbar
        var external = _invoices.Get(_invoices.CreateExternalCorrection(_senderId, Today))!;
        _invoices.UpdateDraft(external with { CorrectedInvoiceNumber = "ALT-1", CorrectedInvoiceDate = Today.AddDays(-30) });
        Assert.Equal("ALT-1", _invoices.Get(external.Id)!.CorrectedInvoiceNumber);
        Assert.Equal(Today.AddDays(-30), _invoices.Get(external.Id)!.CorrectedInvoiceDate);
    }

    [Fact]
    public void MarkFinalized_ChangedDraft_IsRejected_AndNothingChanges()
    {
        var id = _invoices.CreateDraft(_invoices.Get(Finalized("RE-1"))! with { Id = 0, Number = "RE-2", Status = InvoiceStatus.Draft });
        var rendered = _invoices.Get(id)!;
        _invoices.UpdateDraft(rendered with { FreeText = "nachträglich geändert" }); // z. B. andere Sitzung

        Assert.Throws<FinalizeConflictException>(() =>
            _invoices.MarkFinalized(id, new SenderCompany(), "RE-2.pdf", "hash", DateTimeOffset.Now, InvoiceRepository.Fingerprint(rendered)));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);

        _invoices.MarkFinalized(id, new SenderCompany(), "RE-2.pdf", "hash", DateTimeOffset.Now, InvoiceRepository.Fingerprint(_invoices.Get(id)!));
        Assert.Equal(InvoiceStatus.Finalized, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void MarkFinalized_RechecksCorrectionLimit_InSameTransaction()
    {
        // Zwei Sitzungen haben je eine Korrektur über den ganzen Betrag geprüft; nur die erste darf gesperrt werden
        var original = Finalized("RE-1");
        var first = _invoices.CreateCorrection(original, Today);
        var second = _invoices.CreateCorrection(original, Today);
        Finalize(first, "KO-1");

        _invoices.UpdateDraft(_invoices.Get(second)! with { Number = "KO-2" });
        var ex = Assert.Throws<FinalizeConflictException>(() =>
            _invoices.MarkFinalized(second, new SenderCompany(), "KO-2.pdf", "hash", DateTimeOffset.Now));
        Assert.Contains("übersteigt", ex.Message);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(second)!.Status);

        // Storno nach Teilkorrektur ebenso
        var storno = _invoices.CreateCorrection(Finalized("RE-3"), Today, cancellation: true);
        var partial = _invoices.CreateCorrection(_invoices.Get(storno)!.CorrectedInvoiceId!.Value, Today);
        _invoices.UpdateDraft(_invoices.Get(partial)! with { Lines = [Line(1, 11.90m)] });
        Finalize(partial, "KO-3");
        _invoices.UpdateDraft(_invoices.Get(storno)! with { Number = "ST-3" });
        Assert.Throws<FinalizeConflictException>(() => _invoices.MarkFinalized(storno, new SenderCompany(), "ST-3.pdf", "hash", DateTimeOffset.Now));
    }

    [Fact]
    public void BeginTransaction_NotDeferred_TakesWriteLockImmediately()
    {
        // Grundlage für MarkFinalized: BeginTransaction(deferred: false) entspricht BEGIN IMMEDIATE
        using var a = _db.Open();
        using var tx = a.BeginTransaction(deferred: false);
        using var b = _db.Open();
        b.Execute("PRAGMA busy_timeout = 0;");
        // Microsoft.Data.Sqlite wiederholt bei SQLITE_BUSY bis zum CommandTimeout (Standard 30 s)
        var ex = Assert.Throws<SqliteException>(() => b.Execute("BEGIN IMMEDIATE;", commandTimeout: 1));
        Assert.Equal(5, ex.SqliteErrorCode); // SQLITE_BUSY
    }
}
