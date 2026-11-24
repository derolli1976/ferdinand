using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Datenbank mit einer Absendefirma und Helfern für finalisierte Rechnungen und ihre Korrekturen.</summary>
public abstract class CorrectionTestBase : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
    protected readonly SqliteDatabase _db;
    protected readonly InvoiceRepository _invoices;
    protected readonly long _senderId;
    protected static readonly DateOnly Today = new(2026, 11, 23);

    protected CorrectionTestBase()
    {
        _db = new SqliteDatabase(Path.Combine(_dir, "test.db"));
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

    protected static InvoiceLine Line(decimal qty, decimal price, decimal rate = 19m) =>
        new() { Name = "Artikel", Quantity = qty, UnitKey = "STK", UnitPrice = price, TaxRate = rate };

    protected long Finalized(string number, Invoice? template = null)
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

    protected void Finalize(long draftId, string number)
    {
        _invoices.UpdateDraft(_invoices.Get(draftId)! with { Number = number });
        _invoices.MarkFinalized(draftId, new SenderCompany(), $"{number}.pdf", "hash", DateTimeOffset.Now);
    }
}
