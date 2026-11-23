using Dapper;
using ERechnung.Core.Model;
using Microsoft.Data.Sqlite;

namespace ERechnung.Data.Tests;

/// <summary>Phase 7: Kundennummer (Schema v4) und zentrale Einstellungen.</summary>
public sealed class CustomerNumberTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-tests", Guid.NewGuid().ToString("N"));
    private readonly Database _db;
    private readonly RecipientRepository _recipients;

    public CustomerNumberTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "test.db"));
        _db.EnsureCreated();
        _recipients = new RecipientRepository(_db);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static Recipient Make(string name, string? number = null) =>
        new() { CustomerNumber = number, Address = new Address { Name = name, Street = "Weg 1", Postcode = "11111", City = "Ort" } };

    [Fact]
    public void MigrationV3ToV4_NumbersExistingRecipientsInOrder_AndCreatesBackup()
    {
        var path = Path.Combine(_dir, "v3.db");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            c.Execute(Schema.CreateV1());
            c.Execute(Schema.MigrateV2());
            c.Execute(Schema.MigrateV3);
            c.Execute("PRAGMA user_version = 3;");
            // absichtlich nicht in Namensreihenfolge, mit Lücke in den Ids
            c.Execute("INSERT INTO recipients (id, name, data, updated_at) VALUES (5, 'Zeta', '{\"Address\":{\"Name\":\"Zeta\"}}', '2026-01-01');");
            c.Execute("INSERT INTO recipients (id, name, data, updated_at) VALUES (2, 'Alpha', '{\"Address\":{\"Name\":\"Alpha\"}}', '2026-01-02');");
            c.Execute("INSERT INTO recipients (id, name, data, updated_at) VALUES (9, 'Mitte', '{\"Address\":{\"Name\":\"Mitte\"}}', '2026-01-03');");
        }

        var db = new Database(path);
        db.EnsureCreated();
        var repo = new RecipientRepository(db);

        Assert.Equal(path + ".v3.bak", db.MigrationBackupPath);
        Assert.Equal("10001", repo.Get(2)!.CustomerNumber);
        Assert.Equal("10002", repo.Get(5)!.CustomerNumber);
        Assert.Equal("10003", repo.Get(9)!.CustomerNumber);
        Assert.Equal("10004", repo.NextCustomerNumber());
        Assert.Null(new SettingsRepository(db).Get("x")); // Tabelle settings vorhanden
    }

    [Fact]
    public void Insert_AssignsNumbers_From10001_IgnoringNonNumericAndOverlongOnes()
    {
        var a = _recipients.Insert(Make("A"));
        Assert.Equal("10001", _recipients.Get(a)!.CustomerNumber);
        _recipients.Insert(Make("Eigene", "K-0815"));
        _recipients.Insert(Make("Riesig", "1234567890123"));   // mehr als 9 Stellen: zählt nicht
        var b = _recipients.Insert(Make("B"));
        Assert.Equal("10002", _recipients.Get(b)!.CustomerNumber);

        _recipients.Insert(Make("Sprung", "20000"));
        var c = _recipients.Insert(Make("C", "  "));
        Assert.Equal("20001", _recipients.Get(c)!.CustomerNumber);
    }

    [Fact]
    public void CustomerNumber_IsUnique_IgnoringCase()
    {
        _recipients.Insert(Make("Eigene", "K-0815"));
        var ex = Assert.Throws<CustomerNumberInUseException>(() => _recipients.Insert(Make("Andere", "k-0815")));
        Assert.Equal("k-0815", ex.CustomerNumber);

        var other = _recipients.Insert(Make("Andere"));
        Assert.Throws<CustomerNumberInUseException>(() => _recipients.Update(_recipients.Get(other)! with { CustomerNumber = "K-0815" }));
        Assert.True(_recipients.CustomerNumberInUse("k-0815", other));
        Assert.False(_recipients.CustomerNumberInUse("k-0815", _recipients.GetByCustomerNumber("K-0815")!.Id));
    }

    [Fact]
    public void Update_WithoutNumber_KeepsIt_WithNumber_ChangesIt()
    {
        var id = _recipients.Insert(Make("A"));
        _recipients.Update(Make("A neu") with { Id = id });
        Assert.Equal("10001", _recipients.Get(id)!.CustomerNumber);
        Assert.Equal("A neu", _recipients.Get(id)!.Address.Name);

        _recipients.Update(Make("A neu", "KD-7") with { Id = id });
        Assert.Equal("KD-7", _recipients.Get(id)!.CustomerNumber);
        Assert.Equal(id, _recipients.GetByCustomerNumber("kd-7")!.Id);
        Assert.Null(_recipients.GetByCustomerNumber("10001"));
    }

    [Fact]
    public void Number_IsNotStoredInJson_ColumnIsAuthoritative()
    {
        var id = _recipients.Insert(Make("A", "K-1"));
        using var c = _db.Open();
        var json = c.ExecuteScalar<string>("SELECT data FROM recipients WHERE id = @id;", new { id });
        Assert.DoesNotContain("K-1", json);
    }

    [Fact]
    public void Search_FindsByNameOrNumber()
    {
        _recipients.Insert(Make("Müller GmbH"));
        _recipients.Insert(Make("Schulze AG", "K-0815"));
        Assert.Equal("Schulze AG", Assert.Single(_recipients.Search("0815")).Address.Name);
        Assert.Equal("Müller GmbH", Assert.Single(_recipients.Search("10001")).Address.Name);
        Assert.Single(_recipients.Search("Müller"));
    }

    [Fact]
    public void InvoiceList_SearchFindsCustomerNumber()
    {
        var senders = new SenderRepository(_db);
        var invoices = new InvoiceRepository(_db);
        var senderId = senders.Insert(new SenderCompany { ShortName = "F", Address = new Address { Name = "Firma" }, Iban = "DE02120300000000202051" });
        invoices.CreateDraft(new Invoice
        {
            SenderId = senderId, InvoiceDate = new DateOnly(2026, 11, 23),
            Recipient = Make("Kunde AG", "KD-4711"),
        });
        Assert.Single(invoices.List(null, null, "4711"));
        Assert.Empty(invoices.List(null, null, "4712"));
    }

    [Fact]
    public void Settings_SetGetRemove()
    {
        var settings = new SettingsRepository(_db);
        Assert.Null(settings.Get("k"));
        settings.Set("k", "1");
        settings.Set("k", "2");
        Assert.Equal("2", settings.Get("k"));
        settings.Set("k", null);
        Assert.Null(settings.Get("k"));
    }
}
