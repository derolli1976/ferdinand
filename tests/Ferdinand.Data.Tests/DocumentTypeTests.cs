using Ferdinand.Core.Model;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Schema 8: Angebote als Belegart in derselben Tabelle, Prüfstatus und eigene Auftragsnummer – Speichern, Trennung von
/// den Rechnungen und die Regeln der Datenbank (Sperr-Trigger, CHECK), gegen SQLite und SQL Server.
/// </summary>
public abstract class DocumentTypeTests : IDisposable
{
    public sealed class Sqlite() : DocumentTypeTests(TestStore.Sqlite());

    public sealed class SqlServer() : DocumentTypeTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly long _senderId;

    private DocumentTypeTests(TestStore store)
    {
        _store = store;
        _invoices = new InvoiceRepository(store.Db);
        _senders = new SenderRepository(store.Db);
        _senderId = _senders.Insert(Sender);
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly SenderCompany Sender = new()
    {
        ShortName = "Etiketten",
        Address = new Address { Name = "Muster Etiketten GmbH", Street = "Industriestraße 12", Postcode = "12345", City = "Musterstadt" },
        VatId = "DE999999999",
        Iban = "DE02120300000000202051",
    };

    private Invoice Doc(string? number, DocumentType type = DocumentType.Invoice) => new()
    {
        DocumentType = type,
        SenderId = _senderId,
        Number = number,
        InvoiceDate = new DateOnly(2026, 11, 29),
        ServiceDate = new DateOnly(2026, 11, 29),
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new() { Name = "Etiketten", Quantity = 57.556m, UnitKey = "TSD", UnitPrice = 239.20m }],
    };

    private long Finalized(string number, DocumentType type = DocumentType.Invoice, long? offerId = null)
    {
        var id = _invoices.CreateDraft(Doc(number, type) with { OfferId = offerId }, out _);
        _invoices.MarkFinalized(id, Sender, $"{type}/{number}.pdf", new string('a', 64), DateTimeOffset.Now);
        return id;
    }

    // ------------------------------------------------------------------ Speichern

    [Fact]
    public void NewFields_AreStored_TypeAndOfferOnlyAtCreation()
    {
        var offerId = _invoices.CreateDraft(Doc("AN-1", DocumentType.Offer) with
        {
            ValidUntil = new DateOnly(2026, 12, 31), IntroText = "Gern bieten wir an:", SellerOrderReference = "11330-25-001",
        }, out _);
        var offer = _invoices.Get(offerId)!;
        Assert.Equal((DocumentType.Offer, new DateOnly(2026, 12, 31), "Gern bieten wir an:", "11330-25-001"),
            (offer.DocumentType, offer.ValidUntil, offer.IntroText, offer.SellerOrderReference));
        Assert.Equal((ReviewStatus.None, OfferDecision.None, (long?)null), (offer.ReviewStatus, offer.OfferDecision, offer.OfferId));

        // Belegart und Angebotsbezug ändert das Speichern nicht
        _invoices.UpdateDraft(offer with { DocumentType = DocumentType.Invoice, OfferId = 1, SellerOrderReference = "neu" });
        Assert.Equal((DocumentType.Offer, (long?)null, "neu"), (_invoices.Get(offerId)!.DocumentType, _invoices.Get(offerId)!.OfferId,
            _invoices.Get(offerId)!.SellerOrderReference));

        var invoiceId = _invoices.CreateDraft(Doc("RE-1") with { OfferId = offerId }, out _);
        Assert.Equal(offerId, _invoices.Get(invoiceId)!.OfferId);
        // eine Kopie stammt nicht mehr aus dem Angebot
        Assert.Null(_invoices.Get(_invoices.Duplicate(invoiceId, new DateOnly(2026, 11, 30)))!.OfferId);
    }

    // ------------------------------------------------------------------ Trennung von den Rechnungen

    [Fact]
    public void Offers_HaveOwnNumbers_AndStayOutOfInvoiceListsAndTotals()
    {
        Finalized("2026-1", DocumentType.Invoice);
        var offerId = Finalized("2026-1", DocumentType.Offer); // gleiche Nummer im anderen Nummernkreis erlaubt

        Assert.True(_invoices.NumberExists(_senderId, "2026-1"));
        Assert.True(_invoices.NumberExists(_senderId, "2026-1", DocumentType.Offer));
        Assert.False(_invoices.NumberExists(_senderId, "2026-2", DocumentType.Offer));
        var second = _invoices.CreateDraft(Doc("2026-1", DocumentType.Offer), out _);
        Assert.Throws<DuplicateInvoiceNumberException>(() =>
            _invoices.MarkFinalized(second, Sender, "Offer/2026-1b.pdf", new string('b', 64), DateTimeOffset.Now));

        Assert.Equal([DocumentType.Invoice], _invoices.List().Select(s => _invoices.Get(s.Id)!.DocumentType).Distinct());
        Assert.Equal([offerId, second], _invoices.List(documentType: DocumentType.Offer).Select(s => s.Id).Order());

        // Summen für Auswertungen nur bei Rechnungen
        Assert.Equal(0, _store.Scalar<long>("SELECT COUNT(*) FROM {invoice_totals} WHERE invoice_id = @offerId;", new { offerId }));
        Assert.Equal(0, _invoices.CompleteTotals());

        Assert.Contains("Angebot", Assert.Throws<InvalidOperationException>(() =>
            _invoices.CreateCorrection(offerId, new DateOnly(2026, 11, 30))).Message);
    }

    // ------------------------------------------------------------------ Regeln der Datenbank

    [Fact]
    public void FinalizedOffer_OnlyDecisionAndSendingMayChange()
    {
        var id = Finalized("AN-1", DocumentType.Offer);
        _store.Execute("UPDATE {invoices} SET offer_decision = 'Accepted' WHERE id = @id;", new { id });
        _store.Execute("UPDATE {invoices} SET offer_decision = 'Rejected' WHERE id = @id;", new { id }); // änderbar
        Assert.Equal(OfferDecision.Rejected, _invoices.Get(id)!.OfferDecision);

        _invoices.MarkSent(id, DateTimeOffset.Now);
        _store.Execute("UPDATE {invoices} SET offer_decision = NULL WHERE id = @id;", new { id });
        Assert.Equal((InvoiceStatus.Sent, OfferDecision.None), (_invoices.Get(id)!.Status, _invoices.Get(id)!.OfferDecision));

        _store.Fails("UPDATE {invoices} SET offer_decision = 'Accepted', free_text = 'x' WHERE id = @id;", new { id });
        _store.Fails("UPDATE {invoices} SET intro_text = 'x' WHERE id = @id;", new { id });
        _store.Fails("UPDATE {invoices} SET sent_at = @now WHERE id = @id;", new { id, now = DateTimeOffset.Now.ToString("O") });
        _store.Fails("UPDATE {invoices} SET offer_decision = 'Vielleicht' WHERE id = @id;", new { id });
    }

    [Fact]
    public void Invoices_DecisionNeverAllowed_LockCoversNewColumns()
    {
        var id = Finalized("RE-1");
        _store.Fails("UPDATE {invoices} SET offer_decision = 'Accepted' WHERE id = @id;", new { id });
        _store.Fails("UPDATE {invoices} SET seller_order_reference = 'x' WHERE id = @id;", new { id });
        _store.Fails("UPDATE {invoices} SET review_status = 'Approved' WHERE id = @id;", new { id });
        _store.Fails("UPDATE {invoices} SET document_type = 'Offer' WHERE id = @id;", new { id });

        // Entscheidung nur bei erstellten Angeboten, nicht im Entwurf
        var draftOffer = _invoices.CreateDraft(Doc("AN-2", DocumentType.Offer), out _);
        _store.Fails("UPDATE {invoices} SET offer_decision = 'Accepted' WHERE id = @draftOffer;", new { draftOffer });
    }

    [Fact]
    public void ReviewStatus_OnlyForInvoiceDrafts_OffersNeverCorrectionsOrFromOffers()
    {
        var draft = _invoices.CreateDraft(Doc("RE-1"), out _);
        _store.Execute("UPDATE {invoices} SET review_status = 'InReview', review_note = 'bitte prüfen' WHERE id = @draft;", new { draft });
        _store.Execute("UPDATE {invoices} SET review_status = 'Approved', approved_fingerprint = 'abc' WHERE id = @draft;", new { draft });
        var stored = _invoices.Get(draft)!;
        Assert.Equal((ReviewStatus.Approved, "abc", "bitte prüfen"), (stored.ReviewStatus, stored.ApprovedFingerprint, stored.ReviewNote));
        _store.Fails("UPDATE {invoices} SET review_status = 'Unbekannt' WHERE id = @draft;", new { draft });

        var offer = _invoices.CreateDraft(Doc("AN-1", DocumentType.Offer), out _);
        _store.Fails("UPDATE {invoices} SET review_status = 'InReview' WHERE id = @offer;", new { offer });
        _store.Fails("UPDATE {invoices} SET kind = 'Correction' WHERE id = @offer;", new { offer });
        _store.Fails("UPDATE {invoices} SET offer_id = @draft WHERE id = @offer;", new { offer, draft });
        _store.Fails("UPDATE {invoices} SET document_type = 'Brief' WHERE id = @offer;", new { offer });
    }
}
