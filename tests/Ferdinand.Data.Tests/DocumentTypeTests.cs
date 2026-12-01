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

    [Fact]
    public void MixedList_ShowsBothTypes_WithOfferState_AndFiltersLikeTheDisplay()
    {
        var invoice = Finalized("RE-1");
        var open = Finalized("AN-1", DocumentType.Offer);
        var accepted = Finalized("AN-2", DocumentType.Offer);
        var rejected = Finalized("AN-3", DocumentType.Offer);
        var billed = Finalized("AN-4", DocumentType.Offer);
        var draft = _invoices.CreateDraft(Doc("AN-5", DocumentType.Offer) with
        {
            ValidUntil = new DateOnly(2026, 12, 24), IntroText = "Gern bieten wir Ihnen Haftetiketten an",
        }, out _);
        _invoices.SetOfferDecision(accepted, OfferDecision.Accepted);
        _invoices.SetOfferDecision(rejected, OfferDecision.Rejected);
        _invoices.SetOfferDecision(billed, OfferDecision.Accepted); // „abgerechnet“ geht vor
        var fromOffer = _invoices.CreateInvoiceFromOffer(billed, new DateOnly(2026, 11, 30));
        _invoices.UpdateDraft(_invoices.Get(fromOffer)! with { Number = "RE-2" });
        _invoices.MarkFinalized(fromOffer, Sender, "Invoice/RE-2.pdf", new string('c', 64), DateTimeOffset.Now);
        // ein Rechnungsentwurf aus einem Angebot macht es noch nicht „abgerechnet“
        _invoices.CreateInvoiceFromOffer(accepted, new DateOnly(2026, 11, 30));

        var all = _invoices.List(documentType: null).ToDictionary(s => s.Id);
        Assert.Equal(8, all.Count);
        Assert.Equal(DocumentType.Invoice, all[invoice].DocumentType);
        Assert.False(all[invoice].IsOffer);
        Assert.Null(all[invoice].OfferState);
        Assert.Null(all[open].OfferState);
        Assert.Equal(OfferListState.Accepted, all[accepted].OfferState);
        Assert.Equal(OfferListState.Rejected, all[rejected].OfferState);
        Assert.True(all[billed].OfferBilled);
        Assert.Equal(OfferListState.Billed, all[billed].OfferState);
        Assert.Equal(OfferDecision.Accepted, all[billed].OfferDecision);
        Assert.Null(all[draft].OfferState);
        Assert.Equal(new DateOnly(2026, 12, 24), all[draft].Details!.ValidUntil);
        Assert.False(all[fromOffer].OfferBilled); // nur Angebote sind „abgerechnet“

        Assert.Equal([accepted], _invoices.List(documentType: null, offerState: OfferListState.Accepted).Select(s => s.Id));
        Assert.Equal([rejected], _invoices.List(documentType: null, offerState: OfferListState.Rejected).Select(s => s.Id));
        Assert.Equal([billed], _invoices.List(documentType: null, offerState: OfferListState.Billed).Select(s => s.Id));
        // „Finalisiert (nicht versendet)“ umfasst erstellte Angebote
        Assert.Equal([invoice, open, accepted, rejected, billed, fromOffer],
            _invoices.List(InvoiceStatus.Finalized, documentType: null).Select(s => s.Id).Order());
        // Vorgabe bleibt: nur Rechnungen
        Assert.DoesNotContain(_invoices.List(), s => s.IsOffer);

        // Suche in Einleitung und „Gültig bis“
        Assert.Equal([draft], _invoices.List(search: "Haftetiketten", documentType: null).Select(s => s.Id));
        Assert.Equal([draft], _invoices.List(search: "24.12.2026", documentType: null).Select(s => s.Id));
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

    // ------------------------------------------------------------------ Abläufe rund um das Angebot (F4)

    [Fact]
    public void InvoiceFromOffer_OnlyFromCreatedOffer_CopiesContent_AndKnowsTheOfferNumber()
    {
        var draftOffer = _invoices.CreateDraft(Doc("AN-1", DocumentType.Offer) with
        {
            ValidUntil = new DateOnly(2026, 12, 31), IntroText = "Gern bieten wir an:", FreeText = "Wir freuen uns auf Ihren Auftrag.",
            BuyerReference = "Projekt X", PaymentTerms = "30 Tage netto",
        }, out _);
        Assert.Contains("Entwurf", Assert.Throws<InvalidOperationException>(() =>
            _invoices.CreateInvoiceFromOffer(draftOffer, new DateOnly(2026, 12, 1))).Message);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateInvoiceFromOffer(Finalized("RE-9"), new DateOnly(2026, 12, 1)));

        _invoices.MarkFinalized(draftOffer, Sender, "Angebote/AN-1.pdf", new string('a', 64), DateTimeOffset.Now);
        var invoiceId = _invoices.CreateInvoiceFromOffer(draftOffer, new DateOnly(2026, 12, 1));
        var invoice = _invoices.Get(invoiceId)!;

        Assert.Equal((DocumentType.Invoice, InvoiceStatus.Draft, InvoiceKind.Invoice, (string?)null), (invoice.DocumentType, invoice.Status, invoice.Kind, invoice.Number));
        Assert.Equal((new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 1)), (invoice.InvoiceDate, invoice.ServiceDate));
        Assert.Equal(("Projekt X", "30 Tage netto", "Kunde AG"), (invoice.BuyerReference, invoice.PaymentTerms, invoice.Recipient.Address.Name));
        Assert.Equal(57.556m, Assert.Single(invoice.Lines).Quantity);
        // Einleitung, Schlusstext und Gültigkeit gehören nur zum Angebot
        Assert.Equal(((string?)null, (string?)null, (DateOnly?)null), (invoice.IntroText, invoice.FreeText, invoice.ValidUntil));
        // Bezug: Nummer und Datum des Angebots, auch beim Lesen mehrerer Belege
        Assert.Equal((draftOffer, new OfferReference("AN-1", new DateOnly(2026, 11, 29))), (invoice.OfferId!.Value, invoice.Offer));
        Assert.Equal(invoice.Offer, _invoices.GetMany([invoiceId, draftOffer])[invoiceId].Offer);
        Assert.Null(_invoices.Get(draftOffer)!.Offer);

        var entry = Assert.Single(new AuditRepository(_store.Db).ForEntity(AuditEntity.Invoice, invoiceId));
        Assert.Equal(AuditActions.InvoiceFromOfferCreated, entry.Action);
        Assert.Equal("AN-1", Assert.Single(entry.Changes, c => c.Field == "OfferNumber").New);
        Assert.DoesNotContain(entry.Changes, c => c.Field == "OfferId");
    }

    [Fact]
    public void OfferIsBilled_OnceAnInvoiceFromItIsFinalized()
    {
        var offer = Finalized("AN-1", DocumentType.Offer);
        Assert.False(_invoices.IsOfferBilled(offer));

        var invoice = _invoices.CreateInvoiceFromOffer(offer, new DateOnly(2026, 12, 1));
        Assert.Equal([new OfferInvoice(invoice, null, InvoiceStatus.Draft)], _invoices.InvoicesFromOffer(offer));
        Assert.False(_invoices.IsOfferBilled(offer)); // ein Entwurf zählt nicht

        _invoices.UpdateDraft(_invoices.Get(invoice)! with { Number = "RE-1" });
        _invoices.MarkFinalized(invoice, Sender, "RE-1.pdf", new string('b', 64), DateTimeOffset.Now);
        Assert.True(_invoices.IsOfferBilled(offer));
        // eine zweite Rechnung aus demselben Angebot ist möglich
        _invoices.CreateInvoiceFromOffer(offer, new DateOnly(2026, 12, 2));
        Assert.Equal(2, _invoices.InvoicesFromOffer(offer).Count);
    }

    [Fact]
    public void OfferDecision_OnlyOnCreatedOffers_ChangeableAndLogged()
    {
        var draft = _invoices.CreateDraft(Doc("AN-2", DocumentType.Offer), out _);
        Assert.Throws<InvalidOperationException>(() => _invoices.SetOfferDecision(draft, OfferDecision.Accepted));
        Assert.Throws<InvalidOperationException>(() => _invoices.SetOfferDecision(Finalized("RE-1"), OfferDecision.Accepted));

        var offer = Finalized("AN-1", DocumentType.Offer);
        _invoices.SetOfferDecision(offer, OfferDecision.Accepted);
        _invoices.SetOfferDecision(offer, OfferDecision.Accepted); // unverändert: kein Eintrag
        _invoices.SetOfferDecision(offer, OfferDecision.Rejected);
        _invoices.SetOfferDecision(offer, OfferDecision.None);
        Assert.Equal(OfferDecision.None, _invoices.Get(offer)!.OfferDecision);

        var changes = new AuditRepository(_store.Db).ForEntity(AuditEntity.Invoice, offer)
            .Where(e => e.Action == AuditActions.OfferDecisionChanged).OrderBy(e => e.Id)
            .Select(e => (Assert.Single(e.Changes).Old, Assert.Single(e.Changes).New));
        Assert.Equal([(null, "Accepted"), ("Accepted", "Rejected"), ("Rejected", null)], changes);
    }

    [Fact]
    public void SuggestNumber_LastCreatedPlusOne_PerDocumentType_SkipsUsedAndDraftNumbers()
    {
        Assert.Null(_invoices.SuggestNumber(_senderId, DocumentType.Offer)); // noch kein Angebot
        Finalized("AN-2026-0009", DocumentType.Offer);
        Finalized("RE-500");
        Assert.Equal("AN-2026-0010", _invoices.SuggestNumber(_senderId, DocumentType.Offer));
        Assert.Equal("RE-501", _invoices.SuggestNumber(_senderId, DocumentType.Invoice));

        _invoices.CreateDraft(Doc("AN-2026-0010", DocumentType.Offer), out _);           // der Vorschlag übergeht Entwurfsnummern
        Assert.Equal("AN-2026-0011", _invoices.SuggestNumber(_senderId, DocumentType.Offer));
        _invoices.CreateDraft(Doc("AN-2026-0011"), out _);                                // Rechnungsentwurf: anderer Nummernkreis
        Assert.Equal("AN-2026-0011", _invoices.SuggestNumber(_senderId, DocumentType.Offer));
        Finalized("AN-2026-0011", DocumentType.Offer);
        Finalized("AN-2026-0010", DocumentType.Offer);                                    // zuletzt erstellt, die nächste ist vergeben
        Assert.Equal("AN-2026-0012", _invoices.SuggestNumber(_senderId, DocumentType.Offer));
    }

    [Fact]
    public void DuplicatedOffer_StaysAnOffer_ValidityMovesWithTheDate()
    {
        var offer = _invoices.CreateDraft(Doc("AN-1", DocumentType.Offer) with { ValidUntil = new DateOnly(2026, 12, 13) }, out _); // 14 Tage
        var copy = _invoices.Get(_invoices.Duplicate(offer, new DateOnly(2027, 1, 10)))!;
        Assert.Equal((DocumentType.Offer, (string?)null, (DateOnly?)new DateOnly(2027, 1, 24)), (copy.DocumentType, copy.Number, copy.ValidUntil));
    }
}
