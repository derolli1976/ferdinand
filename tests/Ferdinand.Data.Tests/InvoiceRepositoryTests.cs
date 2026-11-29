using System.Globalization;
using Dapper;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using System.Data.Common;

namespace Ferdinand.Data.Tests;

/// <summary>Rechnungen und Stammdaten, gegen SQLite und SQL Server.</summary>
public abstract class InvoiceRepositoryTests : IDisposable
{
    public sealed class Sqlite() : InvoiceRepositoryTests(TestStore.Sqlite());

    public sealed class SqlServer() : InvoiceRepositoryTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly RecipientRepository _recipients;
    private readonly long _senderId;

    private InvoiceRepositoryTests(TestStore store)
    {
        _store = store;
        _db = store.Db;
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _recipients = new RecipientRepository(_db);
        _senderId = _senders.Insert(Sender());
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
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
        // Ablagepfad je Firma wie in der echten Ablage – die Datenbank erzwingt ihn eindeutig über alle finalisierten Rechnungen
        _invoices.MarkFinalized(id, Sender(), $"C:\\Ablage\\{senderId ?? _senderId}\\{number}.pdf", "abc123", DateTimeOffset.Now);
        return id;
    }

    private DbException RawSqlFails(string sql, object? args = null) => _store.Fails(sql, args);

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
            var stored = c.Query<string>(_store.Raw("SELECT gross_unit_price FROM {invoice_lines} WHERE invoice_id = @id ORDER BY position"), new { id }).ToList();
            Assert.Equal(["12.50", "0.0279", "10.5044"], stored);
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
    [InlineData("UPDATE {invoices} SET free_text = 'x' WHERE id = @id")]
    [InlineData("UPDATE {invoices} SET status = 'Draft' WHERE id = @id")]
    [InlineData("UPDATE {invoices} SET gross_total = '0' WHERE id = @id")]
    [InlineData("UPDATE {invoices} SET price_mode = 'Net' WHERE id = @id")]
    [InlineData("UPDATE {invoices} SET status = 'Sent', sent_at = '2026-11-22T10:00:00.0000000+01:00', number = 'X' WHERE id = @id")]
    [InlineData("DELETE FROM {invoices} WHERE id = @id")]
    [InlineData("UPDATE {invoice_lines} SET gross_unit_price = '1' WHERE invoice_id = @id")]
    [InlineData("DELETE FROM {invoice_lines} WHERE invoice_id = @id")]
    [InlineData("INSERT INTO {invoice_lines} (invoice_id, position, name, quantity, unit_key, gross_unit_price, tax_category, tax_rate) VALUES (@id, 3, 'x', '1', 'STK', '1', 'S', '19')")]
    public void Finalized_IsLockedAgainstRawSql(string sql)
    {
        var id = _invoices.CreateDraft(Draft() with { Lines = Draft().Lines.Take(2).ToList() });
        _invoices.MarkFinalized(id, Sender(), "x.pdf", "hash", DateTimeOffset.Now);

        var ex = RawSqlFails(sql, new { id });
        // SQL Server prüft Fremdschlüssel vor AFTER-Triggern: Die Summen (invoice_totals) verhindern das Löschen schon dort
        if (sql.StartsWith("DELETE FROM {invoices}", StringComparison.Ordinal) && ex is Microsoft.Data.SqlClient.SqlException { Number: 547 })
            return;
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

        RawSqlFails("UPDATE {invoices} SET status = 'Finalized' WHERE id = @id", new { id });
        RawSqlFails("UPDATE {invoices} SET sent_at = '2027-01-01T00:00:00.0000000+00:00' WHERE id = @id", new { id });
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

    [Fact]
    public void List_Search_TreatsLikeWildcardsLiterally()
    {
        _invoices.CreateDraft(Draft("RE-1"));
        _invoices.CreateDraft(Draft("REX1"));
        _invoices.CreateDraft(Draft("RE_1"));
        _invoices.CreateDraft(Draft("100%-Rabatt"));

        Assert.Equal("RE_1", Assert.Single(_invoices.List(search: "RE_1")).Number);
        Assert.Equal("100%-Rabatt", Assert.Single(_invoices.List(search: "0%-")).Number);
        Assert.Equal("100%-Rabatt", Assert.Single(_invoices.List(search: "%")).Number);
        Assert.Empty(_invoices.List(search: "\\"));
        Assert.Equal(4, _invoices.List(search: "  ").Count); // leer = keine Suche
    }

    [Fact]
    public void List_CorrectionState_MatchesCorrectionStateOf()
    {
        var cancelled = CreateFinalized("RE-1");
        var partial = CreateFinalized("RE-2");
        var untouched = CreateFinalized("RE-3");
        FinalizeCorrection(_invoices.CreateCorrection(cancelled, new DateOnly(2026, 11, 22), cancellation: true), "ST-1");
        var part = _invoices.CreateCorrection(partial, new DateOnly(2026, 11, 22));
        _invoices.UpdateDraft(_invoices.Get(part)! with { Lines = [_invoices.Get(part)!.Lines[0] with { Quantity = 1m }] });
        FinalizeCorrection(part, "KO-1");
        _invoices.CreateCorrection(untouched, new DateOnly(2026, 11, 22)); // Entwurf zählt nicht

        var list = _invoices.List().ToDictionary(s => s.Id);
        Assert.Equal(CorrectionState.Cancelled, list[cancelled].CorrectionState);
        Assert.Equal(CorrectionState.Partial, list[partial].CorrectionState);
        Assert.Equal(CorrectionState.None, list[untouched].CorrectionState);
        foreach (var id in new[] { cancelled, partial, untouched })
            Assert.Equal(_invoices.CorrectionStateOf(id), list[id].CorrectionState);
    }

    private void FinalizeCorrection(long id, string number)
    {
        _invoices.UpdateDraft(_invoices.Get(id)! with { Number = number });
        _invoices.MarkFinalized(id, Sender(), $"C:\\Ablage\\{number}.pdf", "hash", DateTimeOffset.Now);
    }

    [Fact]
    public void GetMany_LoadsSameInvoicesAsGet_WithLines()
    {
        var finalized = CreateFinalized("RE-1");
        var correction = _invoices.CreateCorrection(finalized, new DateOnly(2026, 11, 22));
        var withoutLines = _invoices.CreateDraft(Draft("RE-2") with { Lines = [] });

        var many = _invoices.GetMany([finalized, correction, withoutLines, 9999, finalized]);

        Assert.Equal(3, many.Count); // unbekannte Id fehlt, doppelte zählt einmal
        foreach (var id in new[] { finalized, correction, withoutLines })
            Assert.Equal(InvoiceRepository.Fingerprint(_invoices.Get(id)!), InvoiceRepository.Fingerprint(many[id]));
        Assert.Equal(["Etiketten", "Kleinteil", "Schulung"], many[finalized].Lines.Select(l => l.Name));
        Assert.Empty(many[withoutLines].Lines);
        Assert.Empty(_invoices.GetMany([]));
    }

    [Fact]
    public void PdfPathOwner_FindsFinalizedInvoice_IgnoringCase()
    {
        var id = CreateFinalized("A-1");
        Assert.Equal("A-1", _invoices.PdfPathOwner($"c:\\ablage\\{_senderId}\\a-1.PDF"));
        Assert.Null(_invoices.PdfPathOwner($"C:\\Ablage\\{_senderId}\\A-1.pdf", exceptId: id));
        Assert.Null(_invoices.PdfPathOwner("C:\\Ablage\\anders.pdf"));
    }

    // ------------------------------------------------------------------ Zeitstempel über die Zeitumstellung

    // Letzter Oktobersonntag 2026: 03:00 MESZ → 02:00 MEZ. 02:10+01:00 (= 01:10 UTC) liegt NACH 02:30+02:00
    // (= 00:30 UTC), als Text sortiert aber davor.
    private const string AfterSwitch = "2026-10-25T02:10:00.0000000+01:00";
    private const string BeforeSwitch = "2026-10-25T02:30:00.0000000+02:00";

    private void SetCreatedAt(long id, string createdAt)
    {
        _store.Execute("UPDATE {invoices} SET created_at = @createdAt WHERE id = @id;", new { id, createdAt });
    }

    [Theory]
    [InlineData(AfterSwitch, BeforeSwitch)]
    [InlineData("2026-11-24T10:00:00.1234567+01:00", "2026-11-24T10:00:00.1000000+01:00")]
    [InlineData("2026-11-24T10:00:00.0000000+00:00", "2026-11-24T10:59:59.0000000+01:00")]
    public void Chronological_ParsesStoredTimestampFormat_WithOffset(string later, string earlier)
    {
        // Format von DbText.Time ("O"): 7 Nachkommastellen und Offset
        Assert.Equal(AfterSwitch, DbText.Time(new DateTimeOffset(2026, 10, 25, 2, 10, 0, TimeSpan.FromHours(1))));
        var sql = $"SELECT CASE WHEN {_store.Sql.Chronological("@a")} > {_store.Sql.Chronological("@b")} THEN 1 ELSE 0 END;";
        Assert.Equal(1L, _store.Scalar<long>(sql, new { a = later, b = earlier }));
        Assert.Equal(0L, _store.Scalar<long>(sql, new { a = earlier, b = later }));
    }

    [Fact]
    public void RecentTexts_AreChronological_AcrossDaylightSavingSwitch()
    {
        // kleinere Id mit dem späteren Zeitpunkt: weder Text- noch Id-Reihenfolge ergäben das richtige Ergebnis
        var later = _invoices.CreateDraft(Draft() with { PaymentTerms = "Neuer Text" });
        var earlier = _invoices.CreateDraft(Draft() with { PaymentTerms = "Alter Text" });
        SetCreatedAt(later, AfterSwitch);
        SetCreatedAt(earlier, BeforeSwitch);

        Assert.Equal(["Neuer Text", "Alter Text"], _invoices.RecentPaymentTerms());
    }

    [Fact]
    public void RecentLines_AreChronological_AcrossDaylightSavingSwitch()
    {
        var later = _invoices.CreateDraft(Draft() with { Lines = [new() { Name = "Neu", Quantity = 1m, UnitKey = "TSD", UnitPrice = 1m }] });
        var earlier = _invoices.CreateDraft(Draft() with { Lines = [new() { Name = "Alt", Quantity = 1m, UnitKey = "TSD", UnitPrice = 1m }] });
        SetCreatedAt(later, AfterSwitch);
        SetCreatedAt(earlier, BeforeSwitch);

        Assert.Equal(["Neu", "Alt"], _invoices.RecentLines().Select(l => l.Name));
        Assert.Equal(["Neu"], _invoices.RecentLines(limit: 1).Select(l => l.Name));
    }

    [Fact]
    public void Recipients_Search_IsChronological_AcrossDaylightSavingSwitch()
    {
        var later = _recipients.Insert(new Recipient { Address = new Address { Name = "Neu GmbH" } });
        var earlier = _recipients.Insert(new Recipient { Address = new Address { Name = "Alt GmbH" } });
        _store.Execute("UPDATE {recipients} SET updated_at = @t WHERE id = @id;", new { id = later, t = AfterSwitch });
        _store.Execute("UPDATE {recipients} SET updated_at = @t WHERE id = @id;", new { id = earlier, t = BeforeSwitch });

        Assert.Equal(["Neu GmbH", "Alt GmbH"], _recipients.Search(null).Select(r => r.Address.Name));
    }

    // ------------------------------------------------------------------ Vorschläge aus früheren Positionen

    [Fact]
    public void RecentLines_NewestFirst_Distinct_LimitedPerPriceMode()
    {
        static InvoiceLine Line(string name, decimal price) => new() { Name = name, Quantity = 1m, UnitKey = "TSD", UnitPrice = price };
        _invoices.CreateDraft(Draft() with { Lines = [Line("A", 10.50m), Line("B", 2m)] });
        _invoices.CreateDraft(Draft() with { Lines = [Line("C", 3m), Line("A", 10.5m)] }); // „A“ zum selben Preis, andere Schreibweise
        _invoices.CreateDraft(Draft() with { PriceMode = PriceMode.Net, Lines = [Line("N", 1m)] });

        var all = _invoices.RecentLines();
        Assert.Equal(["C", "A", "B"], all.Where(l => l.PriceMode == PriceMode.Gross).Select(l => l.Name));
        Assert.Equal(["N"], all.Where(l => l.PriceMode == PriceMode.Net).Select(l => l.Name));
        Assert.Equal(10.5m, all.Single(l => l.Name == "A").UnitPrice);

        var limited = _invoices.RecentLines(limit: 2);
        Assert.Equal(["C", "A"], limited.Where(l => l.PriceMode == PriceMode.Gross).Select(l => l.Name));
        Assert.Equal(["N"], limited.Where(l => l.PriceMode == PriceMode.Net).Select(l => l.Name));
    }

    // ------------------------------------------------------------------ Datenbank allgemein

    [Fact]
    public void ForeignKeys_AreEnforced() =>
        Assert.ThrowsAny<DbException>(() => _invoices.CreateDraft(Draft(senderId: 999)));

    [Fact]
    public void LockTrigger_CoversEveryInvoiceColumn()
    {
        // Schutz für spätere Migrationen: jede neue Spalte muss in die Sperrliste (InvoiceMapping.LockedColumns), aus der
        // die Sperr-Trigger aller Datenbanken erzeugt werden. Ausgenommen: Status und Versanddatum (Finalized → Sent) und
        // die Entscheidung über ein Angebot – diese prüfen die Trigger gesondert.
        using var c = _db.Open();
        using var reader = c.ExecuteReader(_store.Raw("SELECT * FROM {invoices} WHERE 1 = 0;"));
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).Except(["status", "sent_at", "offer_decision"]);
        Assert.Equal(columns.Order(), InvoiceMapping.LockedColumns.Order());
    }

    [Theory]
    [InlineData("10.50", "10.5")]
    [InlineData("1.10", "1.1")]
    [InlineData("3.0", "3")]
    [InlineData("0.000", "0")]
    [InlineData("100", "100")]
    [InlineData("100.00", "100")]
    [InlineData("0.0279", "0.0279")]
    public void TrimDecimal_RemovesOnlyTrailingFractionZeros(string value, string expected) =>
        Assert.Equal(expected, _store.Scalar<string>($"SELECT {_store.Sql.TrimDecimal("@value")};", new { value }));

    [Fact]
    public void Search_IgnoresCase_ForNumberRecipientAndCustomerNumber()
    {
        var id = _invoices.CreateDraft(Draft("RE-2026-0042") with
        {
            Recipient = new Recipient { CustomerNumber = "Kd-77", Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        });
        Assert.Equal([id], _invoices.List(search: "re-2026-0042").Select(s => s.Id));
        Assert.Equal([id], _invoices.List(search: "KUNDE").Select(s => s.Id));
        Assert.Equal([id], _invoices.List(search: "kd-77").Select(s => s.Id));
        Assert.Empty(_invoices.List(search: "[K]unde")); // Platzhalter gelten wörtlich
    }

    [Theory]
    [InlineData("best-4711")]                 // Bestellnummer
    [InlineData("projekt x")]                 // Ihre Referenz (zwei Wörter, beide in derselben Angabe)
    [InlineData("Beispiel")]                  // Ansprechpartner
    [InlineData("Auftrag")]                   // Freitext
    [InlineData("14 Tagen")]                  // Zahlungsbedingungen
    [InlineData("kundenweg")]                 // Straße
    [InlineData("54321")]                     // PLZ
    [InlineData("Kundenstadt")]               // Ort
    [InlineData("Lager Süd")]                 // Lieferadresse
    [InlineData("Kleinteil")]                 // Position: Bezeichnung
    [InlineData("50x30")]                     // Position: Beschreibung
    [InlineData("21.11.2026")]                // Rechnungsdatum
    [InlineData("20.11.26")]                  // Leistungsdatum, Jahr zweistellig
    [InlineData("5.12.2026")]                 // Fälligkeitsdatum, ohne führende Null
    [InlineData("21.11.")]                    // Tag und Monat, jedes Jahr
    [InlineData("11.2026")]                   // Monat
    [InlineData("677,01")]                    // Gesamtbetrag
    [InlineData("677,01 €")]
    [InlineData("Kunde 2026 Etiketten")]      // alle Wörter, verschiedene Felder
    public void Search_FindsAllHeaderFieldsLinesDatesAndAmounts(string search)
    {
        var id = _invoices.CreateDraft(Draft() with
        {
            DueDate = new DateOnly(2026, 12, 5),
            DeliveryAddress = new Address { Name = "Lager Süd", Street = "Hof 1", Postcode = "11111", City = "Woanders" },
        });
        _invoices.CreateDraft(new Invoice { SenderId = _senderId, Number = "AN-1", InvoiceDate = new DateOnly(2025, 3, 1),
            Recipient = new Recipient { Address = new Address { Name = "Andere GmbH" } },
            Lines = [new InvoiceLine { Name = "Sonstiges", Quantity = 1m, UnitKey = "STK", UnitPrice = 1m }] });

        Assert.Equal([id], _invoices.List(search: search).Select(s => s.Id));
    }

    [Theory]
    [InlineData("Kunde Andere")]              // nicht alle Wörter in einer Rechnung
    [InlineData("22.11.2026")]                // anderes Datum
    [InlineData("31.02.2026")]                // kein gültiges Datum: nur Textsuche
    [InlineData("12.2027")]
    [InlineData("677,02")]                    // anderer Betrag
    [InlineData("Lager Nord")]
    public void Search_RequiresEveryWord_AndExactDatesAndAmounts(string search)
    {
        _invoices.CreateDraft(Draft() with { DeliveryAddress = new Address { Name = "Lager Süd" } });
        _invoices.CreateDraft(Draft("AN-1") with { Recipient = new Recipient { Address = new Address { Name = "Andere GmbH" } } });
        Assert.Empty(_invoices.List(search: search));
    }

    [Fact]
    public void Search_YearAndAmount_MatchDateColumnsAndTotals()
    {
        var thisYear = _invoices.CreateDraft(Draft());
        var lastYear = _invoices.CreateDraft(Draft("RE-X") with { InvoiceDate = new DateOnly(2025, 1, 2), ServiceDate = null });
        Assert.Equal([thisYear], _invoices.List(search: "2026").Select(s => s.Id));    // auch in der Nummer RE-2026-0001
        Assert.Equal([lastYear], _invoices.List(search: "2025").Select(s => s.Id));
        Assert.Equal(2, _invoices.List(search: "677,01").Count);
        Assert.Empty(_invoices.List(search: "1.000,00 Etiketten"));                     // Betrag passt nicht
    }

    [Fact]
    public void List_FiltersByRecipient()
    {
        var kunde = _recipients.Insert(new Recipient { CustomerNumber = "10001", Address = new Address { Name = "Kunde AG", Street = "W", Postcode = "1", City = "O" } });
        var andere = _recipients.Insert(new Recipient { CustomerNumber = "10002", Address = new Address { Name = "Andere GmbH", Street = "W", Postcode = "1", City = "O" } });
        var a = _invoices.CreateDraft(Draft("RE-A") with { RecipientId = kunde });
        var b = _invoices.CreateDraft(Draft("RE-B") with { RecipientId = kunde });
        _invoices.CreateDraft(Draft("RE-C") with { RecipientId = andere });
        _invoices.CreateDraft(Draft("RE-D"));                                           // ohne Stammsatz

        Assert.Equal([b, a], _invoices.List(recipientId: kunde).Select(s => s.Id));
        Assert.Equal([b], _invoices.List(search: "RE-B", recipientId: kunde).Select(s => s.Id));
        Assert.Empty(_invoices.List(recipientId: 999));
        Assert.Equal(4, _invoices.List().Count);
    }

    [Theory]
    [InlineData("26.11.2026", "2026-11-26")]
    [InlineData("1.2.26", "2026-02-01")]
    [InlineData("29.02.", "____-02-29")]
    [InlineData("11.2026", "2026-11-%")]
    [InlineData("2026", "2026-%")]
    [InlineData("31.02.2026", null)]
    [InlineData("13.2026", null)]
    [InlineData("12345", null)]
    [InlineData("RE-2026", null)]
    public void Search_DatePattern(string term, string? expected) => Assert.Equal(expected, InvoiceSearch.DatePattern(term));

    [Theory]
    [InlineData("348,75", "348.75")]
    [InlineData("1.234,50", "1234.5")]
    [InlineData("99", "99")]
    [InlineData("99,00€", "99")]
    [InlineData("1.5", null)]
    [InlineData("12,345", null)]
    [InlineData("abc", null)]
    public void Search_Amount(string term, string? expected) => Assert.Equal(expected, InvoiceSearch.Amount(term));

    // ------------------------------------------------------------------ Summen je Steuergruppe (Auswertung)

    private IReadOnlyList<(string Category, decimal Rate, decimal Net, decimal Tax, decimal Gross)> Totals(long id) =>
        _store.Query<(string, string, string, string, string)>(
                "SELECT tax_category, tax_rate, net, tax, gross FROM {invoice_totals} WHERE invoice_id = @id;", new { id })
            .Select(t => (t.Item1, DbText.Dec(t.Item2), DbText.Dec(t.Item3), DbText.Dec(t.Item4), DbText.Dec(t.Item5)))
            .OrderBy(t => t.Item2).ToList();

    private static IReadOnlyList<(string, decimal, decimal, decimal, decimal)> Expected(Invoice invoice) =>
        InvoiceCalculator.Calculate(invoice).TaxBreakdowns
            .Select(t => (t.Category.ToString(), t.Rate, t.Net, t.Tax, t.Gross)).OrderBy(t => t.Rate).ToList();

    /// <summary>Summen entfernen wie bei einer vor Schema 7 finalisierten Rechnung (Sperr-Trigger kurz aus).</summary>
    private void RemoveTotals(long id)
    {
        if (_db is SqliteDatabase)
            _store.Execute("""
                DROP TRIGGER trg_invoice_totals_no_delete;
                DELETE FROM invoice_totals WHERE invoice_id = @id;
                CREATE TRIGGER trg_invoice_totals_no_delete BEFORE DELETE ON invoice_totals
                BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;
                """, new { id });
        else
            _store.Execute("""
                DISABLE TRIGGER ferdinand.trg_invoice_totals_locked ON ferdinand.invoice_totals;
                DELETE FROM ferdinand.invoice_totals WHERE invoice_id = @id;
                ENABLE TRIGGER ferdinand.trg_invoice_totals_locked ON ferdinand.invoice_totals;
                """, new { id });
    }

    [Fact]
    public void Finalize_WritesTotalsPerTaxGroup_LikeTheCalculator_Locked()
    {
        var id = CreateFinalized("RE-1");
        Assert.Equal(2, Totals(id).Count);                         // 19 % und steuerfrei, wie die Positionen
        Assert.Equal(Expected(_invoices.Get(id)!), Totals(id));
        Assert.Empty(Totals(_invoices.CreateDraft(Draft("RE-2"))));

        Assert.ThrowsAny<System.Data.Common.DbException>(() => _store.Execute("UPDATE {invoice_totals} SET net = '0';"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => _store.Execute("DELETE FROM {invoice_totals};"));
        Assert.Equal(Expected(_invoices.Get(id)!), Totals(id));
    }

    [Fact]
    public void CompleteTotals_AddsMissingTotals_OnlyOnce()
    {
        var a = CreateFinalized("RE-1");
        var b = CreateFinalized("RE-2");
        _invoices.CreateDraft(Draft("RE-3"));
        RemoveTotals(a);
        Assert.Empty(Totals(a));

        Assert.Equal(1, _invoices.CompleteTotals());
        Assert.Equal(Expected(_invoices.Get(a)!), Totals(a));
        Assert.Equal(Expected(_invoices.Get(b)!), Totals(b));
        Assert.Equal(0, _invoices.CompleteTotals());
    }

    [Fact]
    public void FinalizedWithoutArchivePath_IsAllowedSeveralTimes()
    {
        // PDF nur in der Datenbank: kein Ablagepfad – der eindeutige Index darf NULL nicht als Wert zählen
        var a = _invoices.CreateDraft(Draft("RE-1"));
        var b = _invoices.CreateDraft(Draft("RE-2"));
        _invoices.MarkFinalized(a, Sender(), null, "hash", DateTimeOffset.Now);
        _invoices.MarkFinalized(b, Sender(), null, "hash", DateTimeOffset.Now);
        Assert.Null(_invoices.Get(b)!.PdfPath);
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
        Assert.Throws<RecordDeletedException>(() => _senders.SetLayout(9999, "{}"));
}
