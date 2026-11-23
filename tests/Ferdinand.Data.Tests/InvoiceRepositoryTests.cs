using System.Globalization;
using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

public sealed class InvoiceRepositoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly RecipientRepository _recipients;
    private readonly long _senderId;

    public InvoiceRepositoryTests()
    {
        _db = new Database(Path.Combine(_dir, "test.db"));
        _db.EnsureCreated();
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _recipients = new RecipientRepository(_db);
        _senderId = _senders.Insert(Sender());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ------------------------------------------------------------------ Testdaten

    private static SenderCompany Sender(string name = "Muster Etiketten GmbH") => new()
    {
        ShortName = name,
        Address = new Address { Name = name, Street = "Industriestraße 12", Postcode = "12345", City = "Musterstadt" },
        VatId = "DE999999999",
        CommercialRegister = "HRB 12345 AG Musterstadt",
        Iban = "DE02120300000000202051",
    };

    private Invoice Draft(string? number = "RE-2026-0001", long? senderId = null) => new()
    {
        SenderId = senderId ?? _senderId,
        Number = number,
        InvoiceDate = new DateOnly(2026, 11, 21),
        ServiceDate = new DateOnly(2026, 11, 20),
        Recipient = new Recipient
        {
            Address = new Address { Name = "Kunde AG", Street = "Kundenweg 5", Postcode = "54321", City = "Kundenstadt" },
            VatId = "DE123456789",
        },
        OrderNumber = "BEST-4711",
        BuyerReference = "Projekt X",
        ContactPerson = "Frau Beispiel",
        PaymentTerms = "Zahlbar innerhalb 14 Tagen ohne Abzug",
        FreeText = "Vielen Dank für Ihren Auftrag.",
        Lines =
        [
            new() { Name = "Etiketten", Description = "Format 50x30 mm\nweiß", Quantity = 25.0000m, UnitKey = "TSD", UnitPrice = 12.50m },
            new() { Name = "Kleinteil", Quantity = 12_500m, UnitKey = "STK", UnitPrice = 0.0279m },
            new() { Name = "Schulung", Quantity = 1.5m, UnitKey = "STD", UnitPrice = 10.5044m, TaxCategory = TaxCategory.E, TaxRate = 0m, ExemptionReason = "Steuerfrei gemäß § 4 UStG" },
        ],
    };

    private long CreateFinalized(string number = "RE-2026-0001", long? senderId = null)
    {
        var id = _invoices.CreateDraft(Draft(number, senderId));
        // Ablagepfad je Firma wie in der echten Ablage – eindeutig über alle finalisierten Rechnungen (Schema v3)
        _invoices.MarkFinalized(id, Sender(), $"C:\\Ablage\\{senderId ?? _senderId}\\{number}.pdf", "abc123", DateTimeOffset.Now);
        return id;
    }

    private SqliteException RawSqlFails(string sql, object? args = null)
    {
        using var c = _db.Open();
        return Assert.Throws<SqliteException>(() => c.Execute(sql, args));
    }

    // ------------------------------------------------------------------ Verlustfreie Speicherung

    [Fact]
    public void Decimals_RoundTripExactly_EvenUnderGermanCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var id = _invoices.CreateDraft(Draft());
            var loaded = _invoices.Get(id)!;

            Assert.Equal(25.0000m, loaded.Lines[0].Quantity);
            Assert.Equal("25.0000", loaded.Lines[0].Quantity.ToString(CultureInfo.InvariantCulture)); // Skalierung bleibt
            Assert.Equal(0.0279m, loaded.Lines[1].UnitPrice);
            Assert.Equal(10.5044m, loaded.Lines[2].UnitPrice);
            Assert.Equal(1.5m, loaded.Lines[2].Quantity);

            using var c = _db.Open();
            var stored = c.Query<string>("SELECT gross_unit_price FROM invoice_lines WHERE invoice_id = @id ORDER BY position", new { id }).ToList();
            Assert.Equal(["12.50", "0.0279", "10.5044"], stored);
            Assert.Equal("text", c.ExecuteScalar<string>("SELECT typeof(quantity) FROM invoice_lines LIMIT 1"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Draft_RoundTripsAllFields()
    {
        var draft = Draft() with
        {
            Kind = InvoiceKind.Correction,
            CorrectedInvoiceNumber = "RE-2026-0000",
            CorrectedInvoiceDate = new DateOnly(2026, 10, 1),
            ServicePeriodStart = new DateOnly(2026, 11, 1),
            ServicePeriodEnd = new DateOnly(2026, 11, 30),
            DueDate = new DateOnly(2026, 12, 5),
            DeliveryAddress = new Address { Name = "Lager", Street = "Hof 1", Postcode = "1010", City = "Wien", CountryCode = "AT" },
            RecipientId = 42,
        };
        var id = _invoices.CreateDraft(draft);
        var loaded = _invoices.Get(id)!;

        Assert.Equal(InvoiceStatus.Draft, loaded.Status);
        Assert.Equal(draft.Kind, loaded.Kind);
        Assert.Equal(draft.Recipient, loaded.Recipient);
        Assert.Equal(draft.DeliveryAddress, loaded.DeliveryAddress);
        Assert.Equal(draft.CorrectedInvoiceNumber, loaded.CorrectedInvoiceNumber);
        Assert.Equal(draft.CorrectedInvoiceDate, loaded.CorrectedInvoiceDate);
        Assert.Equal(draft.ServicePeriodEnd, loaded.ServicePeriodEnd);
        Assert.Equal(draft.DueDate, loaded.DueDate);
        Assert.Equal(draft.OrderNumber, loaded.OrderNumber);
        Assert.Equal(draft.BuyerReference, loaded.BuyerReference);
        Assert.Equal(draft.ContactPerson, loaded.ContactPerson);
        Assert.Equal(draft.PaymentTerms, loaded.PaymentTerms);
        Assert.Equal(draft.FreeText, loaded.FreeText);
        Assert.Equal(42, loaded.RecipientId);
        Assert.Equal(draft.Lines, loaded.Lines);
    }

    [Fact]
    public void UpdateDraft_ReplacesLines()
    {
        var id = _invoices.CreateDraft(Draft());
        var updated = _invoices.Get(id)! with { Lines = [new InvoiceLine { Name = "Neu", Quantity = 2, UnitPrice = 5m }], Number = "RE-X" };
        _invoices.UpdateDraft(updated);

        var loaded = _invoices.Get(id)!;
        Assert.Equal("RE-X", loaded.Number);
        Assert.Equal("Neu", Assert.Single(loaded.Lines).Name);
        Assert.Equal(10m, _invoices.List().Single().GrossTotal);
    }

    [Fact]
    public void Draft_WithoutNumber_IsAllowed()
    {
        var id = _invoices.CreateDraft(Draft(number: null));
        Assert.Null(_invoices.Get(id)!.Number);
    }

    // ------------------------------------------------------------------ Sperre nach Finalisierung (GoBD)

    [Fact]
    public void Finalized_StoresSenderSnapshot_AndIsLockedForRepository()
    {
        var id = CreateFinalized();
        var inv = _invoices.Get(id)!;

        Assert.Equal(InvoiceStatus.Finalized, inv.Status);
        Assert.Equal("Muster Etiketten GmbH", inv.SenderSnapshot!.Address.Name);
        Assert.Throws<InvoiceLockedException>(() => _invoices.UpdateDraft(inv with { FreeText = "geändert" }));
        Assert.Throws<InvoiceLockedException>(() => _invoices.DeleteDraft(id));
        Assert.Throws<InvoiceLockedException>(() => _invoices.MarkFinalized(id, Sender(), "x", "y", DateTimeOffset.Now));
    }

    [Fact]
    public void Finalized_SenderSnapshot_IsIndependentOfLaterMasterDataChanges()
    {
        var id = CreateFinalized();
        _senders.Update(_senders.Get(_senderId)! with { Iban = "DE89370400440532013000" });

        Assert.Equal("DE02120300000000202051", _invoices.Get(id)!.SenderSnapshot!.Iban);
    }

    [Theory]
    [InlineData("UPDATE invoices SET free_text = 'x' WHERE id = @id")]
    [InlineData("UPDATE invoices SET status = 'Draft' WHERE id = @id")]
    [InlineData("UPDATE invoices SET gross_total = '0' WHERE id = @id")]
    [InlineData("UPDATE invoices SET price_mode = 'Net' WHERE id = @id")]
    [InlineData("UPDATE invoices SET status = 'Sent', sent_at = '2026-11-22T10:00:00.0000000+01:00', number = 'X' WHERE id = @id")]
    [InlineData("DELETE FROM invoices WHERE id = @id")]
    [InlineData("UPDATE invoice_lines SET gross_unit_price = '1' WHERE invoice_id = @id")]
    [InlineData("DELETE FROM invoice_lines WHERE invoice_id = @id")]
    [InlineData("INSERT INTO invoice_lines (invoice_id, position, name, quantity, unit_key, gross_unit_price, tax_category, tax_rate) VALUES (@id, 3, 'x', '1', 'STK', '1', 'S', '19')")]
    public void Finalized_IsLockedAgainstRawSql(string sql)
    {
        var id = _invoices.CreateDraft(Draft() with { Lines = Draft().Lines.Take(2).ToList() });
        _invoices.MarkFinalized(id, Sender(), "x.pdf", "hash", DateTimeOffset.Now);

        var ex = RawSqlFails(sql, new { id });
        Assert.Contains("invoice_locked", ex.Message);
    }

    [Fact]
    public void Sent_IsTheOnlyAllowedTransition_AndThenLockedToo()
    {
        var id = CreateFinalized();
        var sentAt = new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(1));
        _invoices.MarkSent(id, sentAt);

        var inv = _invoices.Get(id)!;
        Assert.Equal(InvoiceStatus.Sent, inv.Status);
        Assert.Equal(sentAt, inv.SentAt);

        RawSqlFails("UPDATE invoices SET status = 'Finalized' WHERE id = @id", new { id });
        RawSqlFails("UPDATE invoices SET sent_at = '2027-01-01T00:00:00.0000000+00:00' WHERE id = @id", new { id });
        Assert.Throws<InvalidOperationException>(() => _invoices.MarkSent(id, sentAt));
    }

    [Fact]
    public void MarkSent_OnDraft_Fails()
    {
        var id = _invoices.CreateDraft(Draft());
        Assert.Throws<InvalidOperationException>(() => _invoices.MarkSent(id, DateTimeOffset.Now));
    }

    [Fact]
    public void Finalize_WithoutNumber_Fails()
    {
        var id = _invoices.CreateDraft(Draft(number: null));
        Assert.Throws<InvalidOperationException>(() => _invoices.MarkFinalized(id, Sender(), "x", "y", DateTimeOffset.Now));
    }

    // ------------------------------------------------------------------ Rechnungsnummern

    [Fact]
    public void Number_UniquePerSender_AmongNonDrafts()
    {
        CreateFinalized("RE-1");
        var second = _invoices.CreateDraft(Draft("RE-1")); // Entwurf mit gleicher Nummer ist erlaubt

        Assert.True(_invoices.NumberExists(_senderId, "RE-1"));
        Assert.True(_invoices.NumberExists(_senderId, " RE-1 "));
        var ex = Assert.Throws<DuplicateInvoiceNumberException>(() =>
            _invoices.MarkFinalized(second, Sender(), "x", "y", DateTimeOffset.Now));
        Assert.Equal("RE-1", ex.Number);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(second)!.Status);

        // gleiche Nummer bei anderer Absendefirma ist erlaubt
        var otherSender = _senders.Insert(Sender("Muster Service GmbH"));
        CreateFinalized("RE-1", otherSender);
        Assert.False(_invoices.NumberExists(_senderId, "RE-2"));
    }

    [Fact]
    public void Number_IsTrimmedOnSave()
    {
        var id = _invoices.CreateDraft(Draft("  RE-7  "));
        Assert.Equal("RE-7", _invoices.Get(id)!.Number);
    }

    // ------------------------------------------------------------------ Korrektur, Duplikat

    [Fact]
    public void CreateCorrection_ReferencesOriginal()
    {
        var original = CreateFinalized("RE-1");
        var corrId = _invoices.CreateCorrection(original, new DateOnly(2026, 12, 1));
        var corr = _invoices.Get(corrId)!;

        Assert.Equal(InvoiceStatus.Draft, corr.Status);
        Assert.Equal(InvoiceKind.Correction, corr.Kind);
        Assert.Null(corr.Number);
        Assert.Equal("RE-1", corr.CorrectedInvoiceNumber);
        Assert.Equal(new DateOnly(2026, 11, 21), corr.CorrectedInvoiceDate);
        Assert.Equal(new DateOnly(2026, 12, 1), corr.InvoiceDate);
        Assert.Equal(_invoices.Get(original)!.Lines, corr.Lines);
        Assert.Null(corr.SenderSnapshot);
        Assert.Equal(CorrectionTexts.RefundNote, corr.PaymentTerms); // statt der Zahlungsbedingungen der Ursprungsrechnung
        Assert.Null(corr.DueDate);
    }

    [Fact]
    public void CreateCorrection_OfDraft_Fails()
    {
        var id = _invoices.CreateDraft(Draft());
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(id, new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void Duplicate_CreatesDraftWithoutNumber()
    {
        var original = CreateFinalized("RE-1");
        var copy = _invoices.Get(_invoices.Duplicate(original, new DateOnly(2026, 12, 1)))!;

        Assert.Equal(InvoiceStatus.Draft, copy.Status);
        Assert.Null(copy.Number);
        Assert.Null(copy.PdfSha256);
        Assert.Equal(new DateOnly(2026, 12, 1), copy.InvoiceDate);
        Assert.Equal(3, copy.Lines.Count);
    }

    // ------------------------------------------------------------------ Liste, Wiederverwendung

    [Fact]
    public void List_FiltersByStatusSenderAndSearch()
    {
        CreateFinalized("RE-1");
        var sent = CreateFinalized("RE-2");
        _invoices.MarkSent(sent, DateTimeOffset.Now);
        _invoices.CreateDraft(Draft(null) with { Recipient = new Recipient { Address = new Address { Name = "Andere GmbH" } } });

        Assert.Equal(3, _invoices.List().Count);
        Assert.Equal("RE-2", Assert.Single(_invoices.List(InvoiceStatus.Sent)).Number);
        Assert.Single(_invoices.List(search: "andere"));
        Assert.Single(_invoices.List(search: "RE-1"));
        Assert.Empty(_invoices.List(senderId: 999));

        var summary = _invoices.List(InvoiceStatus.Finalized).Single();
        Assert.Equal("Kunde AG", summary.RecipientName);
        Assert.Equal(312.50m + 348.75m + 15.76m, summary.GrossTotal); // 1,5 × 10,5044 = 15,7566 → 15,76
    }

    [Fact]
    public void Reuse_RecentTextsAndLines_AreDistinct()
    {
        _invoices.CreateDraft(Draft());
        _invoices.CreateDraft(Draft() with { PaymentTerms = "Sofort fällig" });

        Assert.Equal(["Sofort fällig", "Zahlbar innerhalb 14 Tagen ohne Abzug"], _invoices.RecentPaymentTerms());
        Assert.Equal(["Vielen Dank für Ihren Auftrag."], _invoices.RecentFreeTexts());
        Assert.Equal(3, _invoices.RecentLines().Count);
    }

    // ------------------------------------------------------------------ Datenbank allgemein

    [Fact]
    public void ForeignKeys_AreEnforced() =>
        Assert.Throws<SqliteException>(() => _invoices.CreateDraft(Draft(senderId: 999)));

    [Fact]
    public void JournalMode_IsNotWal()
    {
        using var c = _db.Open();
        Assert.NotEqual("wal", c.ExecuteScalar<string>("PRAGMA journal_mode;"), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void LockTrigger_CoversEveryInvoiceColumn()
    {
        // Schutz für spätere Migrationen: jede neue Spalte muss in die Sperrliste (Schema.LockedInvoiceColumns)
        using var c = _db.Open();
        var columns = c.Query<string>("SELECT name FROM pragma_table_info('invoices')").ToHashSet();
        var trigger = c.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'trg_invoices_locked'")!;

        foreach (var col in columns.Except(["status", "sent_at"]))
            Assert.Contains($"NEW.{col} IS OLD.{col}", trigger);
    }

    [Fact]
    public void EnsureCreated_IsIdempotent()
    {
        _db.EnsureCreated();
        Assert.Single(_senders.List());
    }

    // ------------------------------------------------------------------ Stammdaten

    [Fact]
    public void Recipients_InsertSearchUpdateDelete()
    {
        var id = _recipients.Insert(new Recipient { Address = new Address { Name = "Kunde AG", City = "Kundenstadt" }, VatId = "DE123" });
        _recipients.Insert(new Recipient { Address = new Address { Name = "Beispiel 100% GmbH" } });

        Assert.Equal("Kunde AG", Assert.Single(_recipients.Search("kunde")).Address.Name);
        Assert.Single(_recipients.Search("100%"));
        Assert.Equal(2, _recipients.Search(null).Count);

        _recipients.Update(_recipients.Get(id)! with { VatId = "DE456" });
        Assert.Equal("DE456", _recipients.Get(id)!.VatId);

        _recipients.Delete(id);
        Assert.Null(_recipients.Get(id));
    }

    [Fact]
    public void Recipient_Delete_DoesNotTouchFinalizedInvoices()
    {
        var rid = _recipients.Insert(new Recipient { Address = new Address { Name = "Kunde AG" } });
        var id = _invoices.CreateDraft(Draft() with { RecipientId = rid });
        _invoices.MarkFinalized(id, Sender(), "x", "y", DateTimeOffset.Now);

        _recipients.Delete(rid);
        Assert.Equal("Kunde AG", _invoices.Get(id)!.Recipient.Address.Name);
    }

    [Fact]
    public void Senders_TemplateRoundTrip()
    {
        Assert.Null(_senders.GetTemplate(_senderId));
        byte[] pdf = [0x25, 0x50, 0x44, 0x46];
        _senders.SetTemplate(_senderId, "briefbogen.pdf", pdf);

        var t = _senders.GetTemplate(_senderId)!.Value;
        Assert.Equal("briefbogen.pdf", t.FileName);
        Assert.Equal(pdf, t.Pdf);
    }

    [Fact]
    public void Senders_LayoutIsIndependentOfTemplate()
    {
        Assert.Null(_senders.GetLayout(_senderId));
        _senders.SetLayout(_senderId, "{\"x\":1}");
        Assert.Null(_senders.GetTemplate(_senderId));          // Layout ohne Briefbogen
        Assert.Equal("{\"x\":1}", _senders.GetLayout(_senderId));

        _senders.SetTemplate(_senderId, "neu.pdf", [0x25, 0x50, 0x44, 0x46]);
        Assert.Equal("{\"x\":1}", _senders.GetLayout(_senderId)); // neuer Briefbogen behält das Layout

        _senders.RemoveTemplate(_senderId);
        Assert.Null(_senders.GetTemplate(_senderId));
        Assert.Equal("{\"x\":1}", _senders.GetLayout(_senderId));

        _senders.SetLayout(_senderId, null);
        Assert.Null(_senders.GetLayout(_senderId));
    }

    [Fact]
    public void Senders_SetLayout_UnknownSender_Throws() =>
        Assert.Throws<KeyNotFoundException>(() => _senders.SetLayout(9999, "{}"));
}
