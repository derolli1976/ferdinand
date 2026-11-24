using Ferdinand.Core.Model;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Mehrbenutzerbetrieb: Konfliktprüfung beim Speichern (Entwürfe über den Fingerprint, Stammdaten über
/// <c>updated_at</c>) und Datenstand. „Andere Sitzung“ = zweites Repository auf derselben Datenbank.
/// </summary>
public abstract class ConcurrencyTests : IDisposable
{
    public sealed class Sqlite() : ConcurrencyTests(TestStore.Sqlite());

    public sealed class SqlServer() : ConcurrencyTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly Database _db;

    private ConcurrencyTests(TestStore store)
    {
        _store = store;
        _db = store.Db;
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    private static SenderCompany Sender(string name = "Firma") => new()
    {
        ShortName = name, Address = new Address { Name = name + " GmbH", Street = "Weg 1", Postcode = "12345", City = "Ort" },
        VatId = "DE999999999", Iban = "DE02120300000000202051",
    };

    private static Invoice Draft(long senderId, string number) => new()
    {
        SenderId = senderId, Number = number, InvoiceDate = new DateOnly(2026, 11, 24), ServiceDate = new DateOnly(2026, 11, 24),
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new() { Name = "Etiketten", Quantity = 1m, UnitKey = "TSD", UnitPrice = 11.90m }],
    };

    private static Recipient Customer(string name) =>
        new() { Address = new Address { Name = name, Street = "Weg 1", Postcode = "11111", City = "Ort" } };

    // ------------------------------------------------------------------ Entwürfe

    [Fact]
    public void UpdateDraft_WithCurrentFingerprint_Saves_AndReturnsNewFingerprint()
    {
        var invoices = new InvoiceRepository(_db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(_db).Insert(Sender()), "RE-1"));
        var loaded = invoices.Get(id)!;

        var next = invoices.UpdateDraft(loaded with { FreeText = "eins" }, InvoiceRepository.Fingerprint(loaded));
        Assert.Equal(InvoiceRepository.Fingerprint(invoices.Get(id)!), next);

        // mit dem zurückgegebenen Stand lässt sich erneut speichern
        invoices.UpdateDraft(invoices.Get(id)! with { FreeText = "zwei" }, next);
        Assert.Equal("zwei", invoices.Get(id)!.FreeText);
    }

    [Fact]
    public void UpdateDraft_ChangedInOtherSession_IsRejected_AndKeepsOtherChange()
    {
        var mine = new InvoiceRepository(_db);
        var other = new InvoiceRepository(_db);
        var id = mine.CreateDraft(Draft(new SenderRepository(_db).Insert(Sender()), "RE-1"));
        var loaded = mine.Get(id)!;
        var fingerprint = InvoiceRepository.Fingerprint(loaded);

        other.UpdateDraft(other.Get(id)! with { FreeText = "von der anderen Sitzung" });

        Assert.Throws<ConcurrencyConflictException>(() => mine.UpdateDraft(loaded with { FreeText = "meins" }, fingerprint));
        Assert.Equal("von der anderen Sitzung", mine.Get(id)!.FreeText);
    }

    [Fact]
    public void UpdateDraft_DeletedOrFinalizedInOtherSession_IsReported()
    {
        var invoices = new InvoiceRepository(_db);
        var sender = new SenderRepository(_db).Insert(Sender());

        var deleted = invoices.CreateDraft(Draft(sender, "RE-1"));
        var loaded = invoices.Get(deleted)!;
        invoices.DeleteDraft(deleted);
        Assert.Throws<RecordDeletedException>(() => invoices.UpdateDraft(loaded, InvoiceRepository.Fingerprint(loaded)));

        var finalized = invoices.CreateDraft(Draft(sender, "RE-2"));
        loaded = invoices.Get(finalized)!;
        invoices.MarkFinalized(finalized, Sender(), "RE-2.pdf", "hash", DateTimeOffset.Now);
        Assert.Throws<InvoiceLockedException>(() => invoices.UpdateDraft(loaded, InvoiceRepository.Fingerprint(loaded)));
    }

    [Fact]
    public void UpdateDraft_WithoutFingerprint_OverwritesAsBefore()
    {
        var invoices = new InvoiceRepository(_db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(_db).Insert(Sender()), "RE-1"));
        var loaded = invoices.Get(id)!;
        invoices.UpdateDraft(loaded with { FreeText = "zwischendurch" });

        invoices.UpdateDraft(loaded with { FreeText = "zuletzt" });
        Assert.Equal("zuletzt", invoices.Get(id)!.FreeText);
    }

    // ------------------------------------------------------------------ Empfänger

    [Fact]
    public void Recipient_RowVersion_IsSetOnRead_AndNotStoredInJson()
    {
        var recipients = new RecipientRepository(_db);
        var id = recipients.Insert(Customer("Kunde"));
        var loaded = recipients.Get(id)!;
        Assert.NotNull(loaded.RowVersion);
        Assert.Equal(loaded.RowVersion, recipients.Search("kunde").Single().RowVersion);
        Assert.DoesNotContain("RowVersion", _store.Scalar<string>("SELECT data FROM {recipients} WHERE id = @id", new { id }));
    }

    [Fact]
    public void Recipient_Update_ChecksRowVersion()
    {
        var recipients = new RecipientRepository(_db);
        var id = recipients.Insert(Customer("Kunde"));
        var mine = recipients.Get(id)!;
        var theirs = recipients.Get(id)!;

        var next = recipients.Update(theirs with { Address = theirs.Address with { City = "Anderswo" } });
        Assert.Equal(next, recipients.Get(id)!.RowVersion);

        var ex = Assert.Throws<ConcurrencyConflictException>(() => recipients.Update(mine with { Address = mine.Address with { City = "Hier" } }));
        Assert.Contains("Kunde", ex.Message);
        Assert.Equal("Anderswo", recipients.Get(id)!.Address.City);

        // mit dem aktuellen Stand geht es, ohne Stand wie bisher immer
        recipients.Update(recipients.Get(id)! with { Address = mine.Address with { City = "Hier" } });
        recipients.Update(mine with { RowVersion = null, Address = mine.Address with { City = "Dort" } });
        Assert.Equal("Dort", recipients.Get(id)!.Address.City);
    }

    [Fact]
    public void Recipient_Update_AfterDelete_IsReported()
    {
        var recipients = new RecipientRepository(_db);
        var id = recipients.Insert(Customer("Kunde"));
        var loaded = recipients.Get(id)!;
        recipients.Delete(id);

        Assert.Throws<RecordDeletedException>(() => recipients.Update(loaded));
        Assert.Throws<RecordDeletedException>(() => recipients.Update(loaded with { RowVersion = null }));
        Assert.ThrowsAny<KeyNotFoundException>(() => recipients.Update(loaded)); // wie bisher für fehlende Datensätze
    }

    // ------------------------------------------------------------------ Absendefirmen

    [Fact]
    public void Sender_RowVersion_IsSetOnRead_AndNotStoredInJson()
    {
        var senders = new SenderRepository(_db);
        var id = senders.Insert(Sender());
        var loaded = senders.Get(id)!;
        Assert.NotNull(loaded.RowVersion);
        Assert.Equal(loaded.RowVersion, senders.List().Single().RowVersion);
        Assert.Equal(loaded.RowVersion, senders.RowVersionOf(id));
        Assert.Null(senders.RowVersionOf(id + 1));
        Assert.DoesNotContain("RowVersion", _store.Scalar<string>("SELECT data FROM {senders} WHERE id = @id", new { id }));
    }

    [Fact]
    public void Sender_DataTemplateAndLayout_ShareOneRowVersion()
    {
        var senders = new SenderRepository(_db);
        var id = senders.Insert(Sender());
        var version = senders.Get(id)!.RowVersion;

        version = senders.SetTemplate(id, "bogen.pdf", [1, 2, 3], version);
        version = senders.SetLayout(id, "{}", version);
        version = senders.Update(senders.Get(id)! with { ContactName = "Frau Muster" });
        Assert.Equal(version, senders.RowVersionOf(id));

        // ein veralteter Stand wird überall abgelehnt, nichts ändert sich
        var stale = senders.Get(id)!.RowVersion;
        senders.SetLayout(id, "{\"x\":1}", stale);
        Assert.Throws<ConcurrencyConflictException>(() => senders.Update(senders.Get(id)! with { RowVersion = stale, ContactName = "Herr X" }));
        Assert.Throws<ConcurrencyConflictException>(() => senders.SetTemplate(id, "neu.pdf", [9], stale));
        Assert.Throws<ConcurrencyConflictException>(() => senders.RemoveTemplate(id, stale));
        Assert.Throws<ConcurrencyConflictException>(() => senders.SetLayout(id, null, stale));
        Assert.Equal("Frau Muster", senders.Get(id)!.ContactName);
        Assert.Equal("bogen.pdf", senders.GetTemplate(id)!.Value.FileName);
        Assert.Equal("{\"x\":1}", senders.GetLayout(id));
    }

    [Fact]
    public void Sender_MissingFirm_IsReported()
    {
        var senders = new SenderRepository(_db);
        Assert.Throws<RecordDeletedException>(() => senders.Update(Sender() with { Id = 4711 }));
        Assert.Throws<RecordDeletedException>(() => senders.SetLayout(4711, "{}"));
        Assert.Throws<RecordDeletedException>(() => senders.SetTemplate(4711, "bogen.pdf", [1]));
        Assert.Throws<RecordDeletedException>(() => senders.RemoveTemplate(4711));
    }

    // ------------------------------------------------------------------ Datenstand

    [Fact]
    public void DataLevel_IsStored_RaisedButNeverLowered()
    {
        DataLevel.Ensure(_db);
        Assert.Equal(DataLevel.Current.ToString(), new SettingsRepository(_db).Get(DataLevel.Key));

        DataLevel.Ensure(_db, DataLevel.Current + 1); // neuere Version startet
        Assert.Equal((DataLevel.Current + 1).ToString(), new SettingsRepository(_db).Get(DataLevel.Key));

        var ex = Assert.Throws<IncompatibleDatabaseException>(() => DataLevel.Ensure(_db)); // ältere wird abgelehnt
        Assert.Contains("Bitte Ferdinand aktualisieren", ex.Message);
        Assert.Equal(_db.Location, ex.Location);
        Assert.Equal((DataLevel.Current + 1).ToString(), new SettingsRepository(_db).Get(DataLevel.Key));
    }

    [Fact]
    public void DataLevel_SimultaneousStarts_KeepTheHighestLevel()
    {
        Parallel.For(0, 8, i =>
        {
            try { DataLevel.Ensure(_db, 1 + i % 3); }
            catch (IncompatibleDatabaseException) { } // wer nach einem höheren Stand kommt, wird abgelehnt
        });
        Assert.Equal("3", new SettingsRepository(_db).Get(DataLevel.Key));
    }
}
