using Dapper;
using Ferdinand.Core.Model;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Bearbeitungsprotokoll: jede ändernde Aktion an Rechnungen, Absendefirmen, Empfängern und Einstellungen schreibt in
/// derselben Transaktion einen Eintrag mit Benutzer, Zeitpunkt und feldgenauen Änderungen; scheitert die Änderung, gibt
/// es keinen Eintrag. Bei SQLite kommt der Benutzer aus <see cref="Database.Actor"/>, bei SQL Server vom Server.
/// </summary>
public abstract class AuditTests : IDisposable
{
    public sealed class Sqlite() : AuditTests(TestStore.Sqlite());

    public sealed class SqlServer() : AuditTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly RecipientRepository _recipients;
    private readonly AuditRepository _audit;
    private readonly long _senderId;

    private AuditTests(TestStore store)
    {
        _store = store;
        _db = store.Db;
        _db.Actor = new AuditActor(@"DOMAENE\mmuster", "TS-CLIENT-7");
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _recipients = new RecipientRepository(_db);
        _audit = new AuditRepository(_db);
        _senderId = _senders.Insert(Sender());
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    private static SenderCompany Sender() => new()
    {
        ShortName = "Etiketten", Address = new Address { Name = "Etiketten GmbH", Street = "Weg 1", Postcode = "12345", City = "Ort" },
        VatId = "DE999999999", Iban = "DE02120300000000202051",
    };

    private Invoice Draft(string? number = "RE-1") => new()
    {
        SenderId = _senderId, Number = number, InvoiceDate = new DateOnly(2026, 11, 26), ServiceDate = new DateOnly(2026, 11, 25),
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new InvoiceLine { Name = "Etiketten", Quantity = 25m, UnitKey = "TSD", UnitPrice = 12.50m }],
    };

    private IReadOnlyList<AuditEntry> Invoice(long id) => _audit.ForEntity(AuditEntity.Invoice, id);

    /// <summary>Erwarteter Benutzer: bei SQL Server der echte Login (der Server setzt ihn), sonst der gesetzte Akteur.</summary>
    private string ExpectedUser()
    {
        if (!_db.Sql.ServerSetsAuditActor) return @"DOMAENE\mmuster";
        using var c = _db.Open();
        return c.ExecuteScalar<string>("SELECT ORIGINAL_LOGIN();")!;
    }

    private static AuditChange Change(AuditEntry entry, string field) => Assert.Single(entry.Changes, c => c.Field == field);

    // ------------------------------------------------------------------ Rechnungen

    [Fact]
    public void CreateDraft_LogsWhoWhenAndInitialValues()
    {
        var before = DateTimeOffset.Now.AddMinutes(-5);
        var id = _invoices.CreateDraft(Draft());

        var entry = Assert.Single(Invoice(id));
        Assert.Equal((AuditActions.Created, "RE-1", ExpectedUser()), (entry.Action, entry.Label, entry.UserName));
        Assert.InRange(entry.At, before, DateTimeOffset.Now.AddMinutes(5));
        if (!_db.Sql.ServerSetsAuditActor) Assert.Equal("TS-CLIENT-7", entry.Machine);
        Assert.Equal("RE-1", Change(entry, "Number").New);
        Assert.Equal("25", Change(entry, "Lines[0].Quantity").New);
        Assert.Equal("Kunde AG", Change(entry, "Recipient.Address.Name").New);
        Assert.DoesNotContain(entry.Changes, c => c.Field is "Id" or "Status" or "CreatedAt");
        Assert.All(entry.Changes, c => Assert.Null(c.Old));
    }

    [Fact]
    public void UpdateDraft_LogsOnlyChangedFields_AndNothingWithoutChange()
    {
        var id = _invoices.CreateDraft(Draft());
        var invoice = _invoices.Get(id)!;
        _invoices.UpdateDraft(invoice);                                   // unverändert gespeichert
        Assert.Single(Invoice(id));

        _invoices.UpdateDraft(invoice with
        {
            Number = "RE-2", FreeText = "Danke",
            Lines = [invoice.Lines[0] with { Quantity = 30m }, new InvoiceLine { Name = "Montage", Quantity = 1m, UnitKey = "STD", UnitPrice = 80m }],
        });

        var entry = Invoice(id)[^1];
        Assert.Equal((AuditActions.Updated, "RE-2"), (entry.Action, entry.Label));
        Assert.Equal(new AuditChange("Number", "RE-1", "RE-2"), Change(entry, "Number"));
        Assert.Equal(new AuditChange("FreeText", null, "Danke"), Change(entry, "FreeText"));
        Assert.Equal(new AuditChange("Lines[0].Quantity", "25", "30"), Change(entry, "Lines[0].Quantity"));
        Assert.Equal("Montage", Change(entry, "Lines[1].Name").New);
        Assert.DoesNotContain(entry.Changes, c => c.Field.StartsWith("Recipient", StringComparison.Ordinal));
    }

    [Fact]
    public void ContactPerson_IsLoggedOnce_NotAgainAsRecipientDefault()
    {
        // Die Maske spiegelt den Ansprechpartner in Recipient.DefaultContact – das darf keinen zweiten Eintrag ergeben.
        var draft = Draft();
        var id = _invoices.CreateDraft(draft with
        {
            ContactPerson = "Frau Beispiel", Recipient = draft.Recipient with { DefaultContact = "Frau Beispiel" },
        });
        var invoice = _invoices.Get(id)!;
        _invoices.UpdateDraft(invoice with
        {
            ContactPerson = "Herr Muster", Recipient = invoice.Recipient with { DefaultContact = "Herr Muster" },
        });

        var entries = Invoice(id);
        Assert.Equal("Frau Beispiel", Change(entries[0], "ContactPerson").New);
        Assert.Equal(new AuditChange("ContactPerson", "Frau Beispiel", "Herr Muster"), Assert.Single(entries[1].Changes));
        Assert.DoesNotContain(entries.SelectMany(e => e.Changes), c => c.Field == "Recipient.DefaultContact");
    }

    [Fact]
    public void ConflictOrLockedInvoice_WritesNoEntry()
    {
        var id = _invoices.CreateDraft(Draft());
        Assert.Throws<ConcurrencyConflictException>(() => _invoices.UpdateDraft(_invoices.Get(id)! with { Number = "X" }, "veraltet"));
        Assert.Single(Invoice(id));
    }

    [Fact]
    public void DeleteDraft_KeepsHistory_WithContentOfTheDeletedDraft()
    {
        var id = _invoices.CreateDraft(Draft());
        _invoices.DeleteDraft(id);

        Assert.Null(_invoices.Get(id));
        var entries = Invoice(id);
        Assert.Equal([AuditActions.Created, AuditActions.Deleted], entries.Select(e => e.Action));
        Assert.Equal(new AuditChange("Number", "RE-1", null), Change(entries[1], "Number"));
    }

    [Fact]
    public void Finalize_And_Sent_AreLogged()
    {
        var id = _invoices.CreateDraft(Draft());
        var pdf = _db.Sql.SupportsPdfStorage ? new byte[] { 1, 2, 3 } : null;
        _invoices.MarkFinalized(id, Sender(), "Etiketten/2026/RE-1.pdf", new string('a', 64), DateTimeOffset.Now, pdf: pdf);
        _invoices.MarkSent(id, new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.FromHours(1)));

        var entries = Invoice(id);
        Assert.Equal([AuditActions.Created, AuditActions.Finalized, AuditActions.Sent], entries.Select(e => e.Action));
        Assert.Equal(312.50m, decimal.Parse(Change(entries[1], "GrossTotal").New!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(new string('a', 64), Change(entries[1], "PdfSha256").New);
        Assert.Equal(pdf is null ? "false" : "true", Change(entries[1], "PdfInDatabase").New);
        Assert.StartsWith("2026-11-27T12:00:00", Change(entries[2], "SentAt").New);
    }

    [Fact]
    public void Duplicate_And_Corrections_NameTheirOrigin()
    {
        var original = _invoices.CreateDraft(Draft());
        _invoices.MarkFinalized(original, Sender(), "RE-1.pdf", new string('a', 64), DateTimeOffset.Now);

        var copy = _invoices.Duplicate(original, new DateOnly(2026, 12, 1));
        var copyEntry = Assert.Single(Invoice(copy));
        Assert.Equal((AuditActions.Duplicated, "Entwurf ohne Nummer"), (copyEntry.Action, copyEntry.Label));
        Assert.Equal("RE-1", Change(copyEntry, "Source").New);

        var storno = _invoices.CreateCorrection(original, new DateOnly(2026, 12, 1), cancellation: true);
        var stornoEntry = Assert.Single(Invoice(storno));
        Assert.Equal(AuditActions.CancellationCreated, stornoEntry.Action);
        Assert.Equal("RE-1", Change(stornoEntry, "CorrectedInvoiceNumber").New);

        var external = _invoices.CreateExternalCorrection(_senderId, new DateOnly(2026, 12, 1));
        Assert.Equal(AuditActions.ExternalCorrectionCreated, Assert.Single(Invoice(external)).Action);
    }

    [Fact]
    public void FileRestored_IsLogged()
    {
        var id = _invoices.CreateDraft(Draft());
        _invoices.MarkFinalized(id, Sender(), "RE-1.pdf", new string('a', 64), DateTimeOffset.Now);
        _invoices.RecordFileRestored(id, @"\\server\ablage\RE-1.pdf");
        var entry = Invoice(id)[^1];
        Assert.Equal(AuditActions.FileRestored, entry.Action);
        Assert.Equal(@"\\server\ablage\RE-1.pdf", Change(entry, "PdfPath").New);
    }

    // ------------------------------------------------------------------ Absendefirmen

    [Fact]
    public void Sender_Create_Update_Template_Layout()
    {
        var entries = _audit.ForEntity(AuditEntity.Sender, _senderId);
        Assert.Equal((AuditActions.Created, "Etiketten"), (Assert.Single(entries).Action, entries[0].Label));

        var sender = _senders.Get(_senderId)!;
        _senders.Update(sender);                                              // unverändert: kein Eintrag
        _senders.Update(_senders.Get(_senderId)! with { ShortName = "Etik", Iban = "DE89370400440532013000" });
        _senders.SetTemplate(_senderId, "bogen.pdf", [1, 2, 3]);
        _senders.RemoveTemplate(_senderId);
        _senders.SetLayout(_senderId, """{"FontSize":9}""");
        _senders.SetLayout(_senderId, """{"FontSize":10}""");

        entries = _audit.ForEntity(AuditEntity.Sender, _senderId);
        Assert.Equal([AuditActions.Created, AuditActions.Updated, AuditActions.TemplateSet, AuditActions.TemplateRemoved,
                      AuditActions.LayoutChanged, AuditActions.LayoutChanged], entries.Select(e => e.Action));
        Assert.Equal(new AuditChange("ShortName", "Etiketten", "Etik"), Change(entries[1], "ShortName"));
        Assert.Equal("Etik", entries[1].Label);
        Assert.Equal("3", Change(entries[2], "Template.Size").New);
        Assert.Equal(64, Change(entries[2], "Template.Sha256").New!.Length);
        Assert.Equal(new AuditChange("Template.FileName", "bogen.pdf", null), Change(entries[3], "Template.FileName"));
        Assert.Equal(new AuditChange("Layout.FontSize", "9", "10"), Change(entries[5], "Layout.FontSize"));
    }

    // ------------------------------------------------------------------ Empfänger

    [Fact]
    public void Recipient_Create_WithAssignedNumber_Update_Delete()
    {
        var id = _recipients.Insert(new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg", Postcode = "1", City = "Ort" } });
        var created = Assert.Single(_audit.ForEntity(AuditEntity.Recipient, id));
        Assert.Equal("Kunde AG (10001)", created.Label);
        Assert.Equal("10001", Change(created, "CustomerNumber").New);

        var r = _recipients.Get(id)!;
        _recipients.Update(r with { VatId = "DE123456789" });
        _recipients.Delete(id);

        var entries = _audit.ForEntity(AuditEntity.Recipient, id);
        Assert.Equal([AuditActions.Created, AuditActions.Updated, AuditActions.Deleted], entries.Select(e => e.Action));
        Assert.Equal(new AuditChange("VatId", null, "DE123456789"), Assert.Single(entries[1].Changes));
        Assert.Equal("Kunde AG", Change(entries[2], "Address.Name").Old);
    }

    // ------------------------------------------------------------------ Einstellungen

    [Fact]
    public void Settings_AreLogged_SecretsNeverWithValue()
    {
        var settings = new SettingsRepository(_db);
        settings.Set("admin_pin", "geheimer-pruefwert");
        settings.Set("admin_pin", "neuer-pruefwert");
        settings.Set("admin_pin", null);
        settings.Set("pdf_storage", "database_only");
        settings.Set("pdf_storage", "database_only");                          // unverändert: kein Eintrag

        var entries = _audit.ForEntity(AuditEntity.Setting);
        Assert.Equal(["admin_pin", "admin_pin", "admin_pin", "pdf_storage"], entries.Select(e => e.Label));
        Assert.Equal(new AuditChange("admin_pin", null, "•••"), Assert.Single(entries[0].Changes));
        Assert.Equal(new AuditChange("admin_pin", "•••", "•••"), Assert.Single(entries[1].Changes));
        Assert.Equal(new AuditChange("admin_pin", "•••", null), Assert.Single(entries[2].Changes));
        Assert.Equal(new AuditChange("pdf_storage", null, "database_only"), Assert.Single(entries[3].Changes));
        Assert.DoesNotContain(entries.SelectMany(e => e.Changes), c => (c.Old + c.New).Contains("pruefwert"));
    }

    [Fact]
    public void Time_IsStoredInUtc_LikeSqlServer()
    {
        var id = _invoices.CreateDraft(Draft());
        Assert.Equal(TimeSpan.Zero, Assert.Single(Invoice(id)).At.Offset);
    }

    [Fact]
    public void VeryLongRecipientName_IsSaved_LabelShortened()
    {
        // Spalte label hat bei SQL Server 400 Zeichen; der Name eines Empfängers ist unbegrenzt
        var name = new string('x', 500);
        var id = _recipients.Insert(new Recipient { Address = new Address { Name = name, Street = "Weg", Postcode = "1", City = "Ort" } });
        var entry = Assert.Single(_audit.ForEntity(AuditEntity.Recipient, id));
        Assert.Equal(400, entry.Label!.Length);
        Assert.EndsWith("…", entry.Label);
        Assert.Equal(name, Change(entry, "Address.Name").New);
    }

    [Fact]
    public void Machine_IsTheClient_AlsoOnSqlServer()
    {
        var id = _invoices.CreateDraft(Draft());
        var machine = Assert.Single(Invoice(id)).Machine;
        // SQL Server: HOST_NAME() = WorkstationID der Verbindung (RDP-Client bzw. Rechnername), sonst der gesetzte Akteur
        Assert.Equal(_db.Sql.ServerSetsAuditActor ? AuditActor.Current.Machine : "TS-CLIENT-7", machine);
    }

    // ------------------------------------------------------------------ Lesen: zuletzt bearbeitet, Suche, Benutzer

    [Fact]
    public void Latest_ReturnsLastEntryPerInvoice()
    {
        var a = _invoices.CreateDraft(Draft("RE-A"));
        var b = _invoices.CreateDraft(Draft("RE-B"));
        _invoices.UpdateDraft(_invoices.Get(a)! with { FreeText = "geändert" });

        var latest = _audit.Latest(AuditEntity.Invoice);
        Assert.Equal(AuditActions.Updated, latest[a].Action);
        Assert.Equal(AuditActions.Created, latest[b].Action);
        Assert.Equal(2, latest.Count);
    }

    [Fact]
    public void Search_FiltersByTimeUserEntityAndText_NewestFirst()
    {
        var id = _invoices.CreateDraft(Draft("RE-SUCHE"));
        _invoices.UpdateDraft(_invoices.Get(id)! with { FreeText = "Sonderwunsch Lieferung" });
        _recipients.Insert(new Recipient { Address = new Address { Name = "Müller GmbH", Street = "Weg", Postcode = "1", City = "Ort" } });

        var all = _audit.Search(new AuditFilter());
        Assert.True(all.Count >= 4);                                          // Firma, 2× Rechnung, Empfänger
        Assert.True(all.Zip(all.Skip(1)).All(p => p.First.Id > p.Second.Id)); // neueste zuerst

        Assert.All(_audit.Search(new AuditFilter(Entity: AuditEntity.Invoice)), e => Assert.Equal(AuditEntity.Invoice, e.Entity));
        Assert.Equal([AuditActions.Updated, AuditActions.Created], _audit.Search(new AuditFilter(Text: "re-suche")).Select(e => e.Action));
        Assert.Equal(AuditActions.Updated, Assert.Single(_audit.Search(new AuditFilter(Text: "sonderwunsch"))).Action);
        Assert.Equal(AuditEntity.Recipient, Assert.Single(_audit.Search(new AuditFilter(Text: "Müller"))).Entity);

        var now = DateTimeOffset.Now;
        Assert.Equal(all.Count, _audit.Search(new AuditFilter(From: now.AddHours(-1), To: now.AddHours(1))).Count);
        Assert.Empty(_audit.Search(new AuditFilter(From: now.AddDays(1))));
        Assert.Empty(_audit.Search(new AuditFilter(To: now.AddDays(-1))));

        Assert.Equal([ExpectedUser()], _audit.Users());
        Assert.Equal(all.Count, _audit.Search(new AuditFilter(UserName: ExpectedUser())).Count);
        Assert.Empty(_audit.Search(new AuditFilter(UserName: @"DOMAENE\niemand")));
        Assert.Equal(2, _audit.Search(new AuditFilter(), limit: 2).Count);
    }

    // ------------------------------------------------------------------ Mehrere Benutzer

    [Fact]
    public void TwoSessions_EachEntryShowsItsOwnUser()
    {
        // SQLite: zwei Programme auf derselben Datei nacheinander (z. B. nach Benutzerwechsel). Bei SQL Server setzt der
        // Server den Benutzer – dort zeigt jeder Test schon, dass der Akteur des Programms nicht übernommen wird.
        if (_db is not SqliteDatabase sqlite) return;
        var other = new SqliteDatabase(sqlite.FilePath) { Actor = new AuditActor(@"DOMAENE\kkollegin", "TS-CLIENT-9") };

        var id = _invoices.CreateDraft(Draft());
        var otherInvoices = new InvoiceRepository(other);
        otherInvoices.UpdateDraft(otherInvoices.Get(id)! with { FreeText = "von der Kollegin" });

        var entries = Invoice(id);
        Assert.Equal([(@"DOMAENE\mmuster", "TS-CLIENT-7"), (@"DOMAENE\kkollegin", "TS-CLIENT-9")],
                     entries.Select(e => (e.UserName, e.Machine)));
    }

    // ------------------------------------------------------------------ Transaktion

    [Fact]
    public void AuditFailure_RollsBackTheChange()
    {
        // Protokoll nicht beschreibbar (hier: Tabelle fehlt) – dann darf auch die Änderung nicht gespeichert sein. Nur
        // SQLite: Bei SQL Server ist die Testdatenbank aus dem Pool und darf ihr Schema nicht verlieren; der Schreibweg
        // (dieselbe Transaktion) ist für beide Datenbanken derselbe Code.
        if (_db.Sql.ServerSetsAuditActor) return;
        _store.Execute("DROP TRIGGER trg_audit_log_no_update; DROP TRIGGER trg_audit_log_no_delete; DROP TABLE audit_log;");
        Assert.ThrowsAny<System.Data.Common.DbException>(() => _invoices.CreateDraft(Draft("RE-9")));
        Assert.Equal(0, _store.Scalar<int>("SELECT COUNT(*) FROM {invoices};"));
    }
}
