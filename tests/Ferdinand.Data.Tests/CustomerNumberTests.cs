using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Kundennummer im Empfänger-Stamm (eindeutig, automatisch vergeben) und zentrale Einstellungen.</summary>
public sealed class CustomerNumberTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
    private readonly SqliteDatabase _db;
    private readonly RecipientRepository _recipients;

    public CustomerNumberTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new SqliteDatabase(Path.Combine(_dir, "test.db"));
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
    public void Number_OfDeletedOrRenumberedCustomer_IsNeverAssignedAgain()
    {
        _recipients.Insert(Make("A"));                       // 10001
        var b = _recipients.Insert(Make("B"));               // 10002
        _recipients.Delete(b);
        var c = _recipients.Insert(Make("C"));
        Assert.Equal("10003", _recipients.Get(c)!.CustomerNumber);

        _recipients.Update(_recipients.Get(c)! with { CustomerNumber = "K-1" });
        var d = _recipients.Insert(Make("D"));
        Assert.Equal("10004", _recipients.Get(d)!.CustomerNumber);

        // ein alter Entwurf mit der Nummer des gelöschten Kunden findet keinen fremden Kunden
        Assert.Null(_recipients.GetByCustomerNumber("10002"));
    }

    [Fact]
    public void Number_HighestManualNumber_StaysTaken_AfterDelete()
    {
        var manual = _recipients.Insert(Make("Hand", "20000"));
        _recipients.Delete(manual);
        Assert.Equal("20001", _recipients.Get(_recipients.Insert(Make("Neu")))!.CustomerNumber);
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
