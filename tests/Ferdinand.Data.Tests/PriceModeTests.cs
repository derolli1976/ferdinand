using Dapper;
using Ferdinand.Core.Model;
using System.Data.Common;
using System.Text.Json.Nodes;

namespace Ferdinand.Data.Tests;

/// <summary>Preisart (brutto/netto) je Absendefirma und Rechnung.</summary>
public abstract class PriceModeTests : IDisposable
{
    public sealed class Sqlite() : PriceModeTests(TestStore.Sqlite());

    public sealed class SqlServer() : PriceModeTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly long _senderId;

    private PriceModeTests(TestStore store)
    {
        _store = store;
        _db = store.Db;
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _senderId = _senders.Insert(Sender() with { PriceMode = PriceMode.Net });
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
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
        Assert.Contains("\"PriceMode\":\"Net\"", _store.Scalar<string>("SELECT data FROM {senders} WHERE id = @_senderId;", new { _senderId }));
    }

    [Fact]
    public void Sender_WithoutPriceModeInJson_IsGross()
    {
        // Stand vor Einführung der Preisart: Eigenschaft fehlt im JSON
        var json = JsonNode.Parse(_store.Scalar<string>("SELECT data FROM {senders} WHERE id = @_senderId;", new { _senderId })!)!.AsObject();
        Assert.True(json.Remove("PriceMode"));
        _store.Execute("UPDATE {senders} SET data = @data WHERE id = @_senderId;", new { data = json.ToJsonString(), _senderId });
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
    public void PriceMode_IsLockedAfterFinalize_SendingStillAllowed()
    {
        var id = Finalized(PriceMode.Net, "RE-1");
        Assert.Contains("invoice_locked", _store.Fails("UPDATE {invoices} SET price_mode = 'Gross' WHERE id = @id;", new { id }).Message);
        _store.Fails(
            "UPDATE {invoices} SET status = 'Sent', sent_at = '2026-11-25T10:00:00.0000000+01:00', price_mode = 'Gross' WHERE id = @id;", new { id });
        _invoices.MarkSent(id, DateTimeOffset.Now);
        Assert.Equal(PriceMode.Net, _invoices.Get(id)!.PriceMode);
    }

    [Fact]
    public void PriceMode_CheckConstraint_RejectsUnknownValues()
    {
        var id = _invoices.CreateDraft(Draft(PriceMode.Net));
        _store.Fails("UPDATE {invoices} SET price_mode = 'Brutto' WHERE id = @id;", new { id });
    }
}
