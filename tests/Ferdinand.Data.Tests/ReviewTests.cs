using Ferdinand.Core.Model;

namespace Ferdinand.Data.Tests;

/// <summary>Prüfung vor dem Finalisieren: einreichen, freigeben, zurückweisen, Rückfall bei Änderung, Sperre beim Finalisieren.</summary>
public abstract class ReviewTests : IDisposable
{
    public sealed class Sqlite() : ReviewTests(TestStore.Sqlite());

    public sealed class SqlServer() : ReviewTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly InvoiceRepository _invoices;
    private readonly AuditRepository _audit;
    private readonly SenderCompany _sender;
    private readonly long _senderId;

    private ReviewTests(TestStore store)
    {
        _store = store;
        _invoices = new InvoiceRepository(store.Db);
        _audit = new AuditRepository(store.Db);
        var senders = new SenderRepository(store.Db);
        _senderId = senders.Insert(new SenderCompany
        {
            ShortName = "Etiketten", RequireReview = true,
            Address = new Address { Name = "Muster Etiketten GmbH", Street = "Weg 1", Postcode = "12345", City = "Stadt" },
            VatId = "DE999999999", Iban = "DE02120300000000202051",
        });
        _sender = senders.Get(_senderId)!;
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    private long Draft(DocumentType type = DocumentType.Invoice) => _invoices.CreateDraft(new Invoice
    {
        DocumentType = type, SenderId = _senderId, Number = "RE-1", InvoiceDate = new DateOnly(2026, 11, 29),
        ServiceDate = new DateOnly(2026, 11, 29),
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new() { Name = "Etiketten", Quantity = 1, UnitKey = "STK", UnitPrice = 10m }],
    }, out _);

    private string Fp(long id) => InvoiceRepository.Fingerprint(_invoices.Get(id)!);

    private void Finalize(long id, bool requireApproval = true) =>
        _invoices.MarkFinalized(id, _sender, "RE-1.pdf", new string('a', 64), DateTimeOffset.Now, Fp(id), requireApproval: requireApproval);

    [Fact]
    public void Submit_Approve_Finalize_WithAudit()
    {
        var id = Draft();
        Assert.Throws<FinalizeConflictException>(() => Finalize(id)); // ohne Freigabe nicht

        _invoices.SubmitForReview(id, Fp(id));
        Assert.Equal(ReviewStatus.InReview, _invoices.Get(id)!.ReviewStatus);
        Assert.Throws<FinalizeConflictException>(() => Finalize(id));
        Assert.Throws<InvalidOperationException>(() => _invoices.SubmitForReview(id));

        var fingerprint = _invoices.Approve(id, Fp(id));
        var approved = _invoices.Get(id)!;
        Assert.Equal(fingerprint, InvoiceRepository.Fingerprint(approved));
        Assert.True(InvoiceRepository.IsApproved(approved));
        Assert.Throws<InvalidOperationException>(() => _invoices.Approve(id));

        Finalize(id);
        Assert.Equal(InvoiceStatus.Finalized, _invoices.Get(id)!.Status);

        var actions = _audit.ForEntity(AuditEntity.Invoice, id).Select(e => e.Action).ToList();
        Assert.Equal([AuditActions.Created, AuditActions.ReviewSubmitted, AuditActions.ReviewApproved, AuditActions.Finalized], actions);
        var approval = _audit.ForEntity(AuditEntity.Invoice, id)[2];
        Assert.Contains(approval.Changes, c => c is { Field: "ReviewStatus", Old: "InReview", New: "Approved" });
        Assert.DoesNotContain(approval.Changes, c => c.Field == "ApprovedFingerprint");
    }

    [Fact]
    public void ChangeAfterApproval_FallsBackToInReview_UnchangedSaveKeepsApproval()
    {
        var id = Draft();
        _invoices.SubmitForReview(id);
        _invoices.Approve(id);

        _invoices.UpdateDraft(_invoices.Get(id)!); // gleicher Inhalt
        Assert.True(InvoiceRepository.IsApproved(_invoices.Get(id)!));

        _invoices.UpdateDraft(_invoices.Get(id)! with { FreeText = "geändert" });
        var changed = _invoices.Get(id)!;
        Assert.Equal((ReviewStatus.InReview, (string?)null), (changed.ReviewStatus, changed.ApprovedFingerprint));
        Assert.Contains(_audit.ForEntity(AuditEntity.Invoice, id)[^1].Changes, c => c is { Field: "ReviewStatus", Old: "Approved", New: "InReview" });
        Assert.Throws<FinalizeConflictException>(() => Finalize(id));
    }

    [Fact]
    public void ApprovalIsBoundToContent_EvenIfChangedBehindTheRepository()
    {
        var id = Draft();
        _invoices.SubmitForReview(id);
        _invoices.Approve(id);
        _store.Execute("UPDATE {invoices} SET free_text = 'heimlich' WHERE id = @id;", new { id });
        Assert.False(InvoiceRepository.IsApproved(_invoices.Get(id)!));
        Assert.Contains("nicht freigegeben", Assert.Throws<FinalizeConflictException>(() => Finalize(id)).Message);
    }

    [Fact]
    public void Reject_NeedsReason_ReturnsToDraft_WithNote()
    {
        var id = Draft();
        Assert.Throws<InvalidOperationException>(() => _invoices.Reject(id, "zu früh"));
        _invoices.SubmitForReview(id);
        Assert.Throws<ArgumentException>(() => _invoices.Reject(id, " "));
        _invoices.Reject(id, "  Menge falsch  ");
        var rejected = _invoices.Get(id)!;
        Assert.Equal((ReviewStatus.None, "Menge falsch"), (rejected.ReviewStatus, rejected.ReviewNote));

        // erneut einreichen entfernt den Vermerk; auch eine Freigabe lässt sich zurückweisen
        _invoices.SubmitForReview(id);
        Assert.Null(_invoices.Get(id)!.ReviewNote);
        _invoices.Approve(id);
        _invoices.Reject(id, "doch nicht");
        Assert.Equal(ReviewStatus.None, _invoices.Get(id)!.ReviewStatus);
    }

    [Fact]
    public void Conflicts_And_Offers()
    {
        var id = Draft();
        var stale = Fp(id);
        _invoices.UpdateDraft(_invoices.Get(id)! with { FreeText = "andere Sitzung" });
        Assert.Throws<ConcurrencyConflictException>(() => _invoices.SubmitForReview(id, stale));

        Assert.Throws<InvalidOperationException>(() => _invoices.SubmitForReview(Draft(DocumentType.Offer)));

        // ohne Prüfpflicht finalisiert ein normaler Entwurf wie bisher
        Finalize(id, requireApproval: false);
        Assert.Throws<InvoiceLockedException>(() => _invoices.SubmitForReview(id));
    }

    [Fact]
    public void List_FiltersByReviewStatus()
    {
        var inReview = Draft();
        _invoices.SubmitForReview(inReview);
        var plain = Draft();
        Assert.Equal([inReview], _invoices.List(reviewStatus: ReviewStatus.InReview).Select(s => s.Id));
        Assert.Equal(ReviewStatus.InReview, _invoices.List().Single(s => s.Id == inReview).ReviewStatus);
        Assert.Equal(ReviewStatus.None, _invoices.List().Single(s => s.Id == plain).ReviewStatus);
        Assert.Empty(_invoices.List(reviewStatus: ReviewStatus.Approved));
    }

    /// <summary>
    /// Bankverbindung und Steuerdaten gehören zur Freigabe: Ändern sie sich, fallen freigegebene Rechnungen der Firma
    /// beim Speichern auf „zur Prüfung“ zurück (mit Protokolleintrag); Name, Layout und Briefbogen nicht.
    /// </summary>
    [Fact]
    public void ChangedBankOrTaxData_WithdrawsApprovals_OtherChangesDoNot()
    {
        var senders = new SenderRepository(_store.Db);
        var approved = Draft();
        _invoices.SubmitForReview(approved, Fp(approved));
        _invoices.Approve(approved, Fp(approved));
        var inReview = Draft();
        _invoices.SubmitForReview(inReview, Fp(inReview));

        Assert.Equal(["RE-1"], senders.ApprovedInvoices(_senderId));
        senders.Update(senders.Get(_senderId)! with { Address = _sender.Address with { Name = "Muster Etiketten GmbH & Co. KG" } });
        Assert.Equal(ReviewStatus.Approved, _invoices.Get(approved)!.ReviewStatus);

        var current = senders.Get(_senderId)!;
        Assert.True(SenderRepository.ChangesApprovalData(current, current with { Iban = "DE89370400440532013000" }));
        Assert.False(SenderRepository.ChangesApprovalData(current, current with { VatId = " DE999999999 " }));
        Assert.False(SenderRepository.ChangesApprovalData(current, current with { Iban = "de02 1203 0000 0000 2020 51" }));
        senders.Update(current with { Iban = "DE89370400440532013000" });

        var after = _invoices.Get(approved)!;
        Assert.Equal(ReviewStatus.InReview, after.ReviewStatus);
        Assert.Null(after.ApprovedFingerprint);
        Assert.Equal(ReviewStatus.InReview, _invoices.Get(inReview)!.ReviewStatus);
        Assert.Empty(senders.ApprovedInvoices(_senderId));
        var entry = _audit.ForEntity(AuditEntity.Invoice, approved).Last();
        Assert.Equal(AuditActions.ReviewWithdrawn, entry.Action);
        Assert.DoesNotContain(_audit.ForEntity(AuditEntity.Invoice, inReview), e => e.Action == AuditActions.ReviewWithdrawn);
    }
}
