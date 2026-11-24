using Dapper;
using Ferdinand.Core.Model;

namespace Ferdinand.Data.Tests;

/// <summary>Storno und Rechnungskorrektur mit festem Bezug, Korrekturstand, Sperre nach dem Finalisieren.</summary>
public abstract class CorrectionTests(TestStore store) : CorrectionTestBase(store)
{
    public sealed class Sqlite() : CorrectionTests(TestStore.Sqlite());

    public sealed class SqlServer() : CorrectionTests(TestStore.SqlServer());

    [Fact]
    public void CreateCorrection_SetsLinkFlagAndRefundNote_RoundTrips()
    {
        var original = Finalized("RE-1");
        var storno = _invoices.Get(_invoices.CreateCorrection(original, Today, cancellation: true))!;

        Assert.Equal(InvoiceKind.Correction, storno.Kind);
        Assert.Equal(original, storno.CorrectedInvoiceId);
        Assert.True(storno.IsCancellation);
        Assert.Equal("RE-1", storno.CorrectedInvoiceNumber);
        Assert.Equal(CorrectionTexts.RefundNote, storno.PaymentTerms);
        Assert.Null(storno.DueDate);
        Assert.Null(storno.FreeText);
        Assert.Equal(2, storno.Lines.Count);

        _invoices.UpdateDraft(storno with { FreeText = "geändert" });   // Speichern behält Bezug und Kennzeichen
        var reloaded = _invoices.Get(storno.Id)!;
        Assert.Equal(original, reloaded.CorrectedInvoiceId);
        Assert.True(reloaded.IsCancellation);
    }

    [Fact]
    public void CorrectionState_And_Summary()
    {
        var original = Finalized("RE-1");
        var draft = _invoices.CreateCorrection(original, Today);
        Assert.Equal(CorrectionState.None, _invoices.CorrectionStateOf(original)); // Entwürfe zählen nicht
        Assert.Empty(_invoices.FinalCorrectionsOf(original));

        _invoices.UpdateDraft(_invoices.Get(draft)! with { Lines = [Line(1, 11.90m)] });
        Finalize(draft, "KO-1");
        Assert.Equal(CorrectionState.Partial, _invoices.CorrectionStateOf(original));
        var summary = _invoices.List().Single(s => s.Id == original);
        Assert.Equal(CorrectionState.Partial, summary.CorrectionState);
        var corr = _invoices.List().Single(s => s.Id == draft);
        Assert.Equal("RE-1", corr.CorrectedInvoiceNumber);
        Assert.False(corr.IsCancellation);

        // Rest vollständig korrigieren → „vollständig korrigiert“
        var rest = _invoices.CreateCorrection(original, Today);
        _invoices.UpdateDraft(_invoices.Get(rest)! with { Lines = [Line(9, 11.90m), Line(2, 10.70m, 7m)] });
        Finalize(rest, "KO-2");
        Assert.Equal(CorrectionState.FullyCorrected, _invoices.List().Single(s => s.Id == original).CorrectionState);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today));
    }

    [Fact]
    public void Storno_MarksOriginalCancelled_BlocksFurtherCorrections()
    {
        var original = Finalized("RE-1");
        Finalize(_invoices.CreateCorrection(original, Today, cancellation: true), "ST-1");

        Assert.Equal(CorrectionState.Cancelled, _invoices.List().Single(s => s.Id == original).CorrectionState);
        Assert.True(_invoices.List().Single(s => s.Number == "ST-1").IsCancellation);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today));
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today, cancellation: true));
    }

    [Fact]
    public void Storno_AfterPartial_And_CorrectionOfCorrection_AreRejected()
    {
        var original = Finalized("RE-1");
        var partial = _invoices.CreateCorrection(original, Today);
        _invoices.UpdateDraft(_invoices.Get(partial)! with { Lines = [Line(1, 11.90m)] });
        Finalize(partial, "KO-1");

        Assert.Contains("teilweise korrigiert",
            Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(original, Today, cancellation: true)).Message);
        Assert.Throws<InvalidOperationException>(() => _invoices.CreateCorrection(partial, Today));
        Assert.Throws<InvalidOperationException>(() => _invoices.Duplicate(partial, Today));
    }

    [Fact]
    public void ExternalCorrection_HasNoLink()
    {
        var id = _invoices.CreateExternalCorrection(_senderId, Today);
        var inv = _invoices.Get(id)!;
        Assert.Equal(InvoiceKind.Correction, inv.Kind);
        Assert.Null(inv.CorrectedInvoiceId);
        Assert.False(inv.IsCancellation);
        Assert.Equal(CorrectionTexts.RefundNote, inv.PaymentTerms);
    }

    [Fact]
    public void FinalizedCorrection_LinkAndFlag_AreLocked()
    {
        var original = Finalized("RE-1");
        var other = Finalized("RE-2");
        var storno = _invoices.CreateCorrection(original, Today, cancellation: true);
        Finalize(storno, "ST-1");

        Assert.Contains("invoice_locked", _store.Fails("UPDATE {invoices} SET corrected_invoice_id = @other WHERE id = @storno;", new { other, storno }).Message);
        Assert.Contains("invoice_locked", _store.Fails("UPDATE {invoices} SET is_cancellation = 0 WHERE id = @storno;", new { storno }).Message);
        // Finalized → Sent bleibt erlaubt
        _invoices.MarkSent(storno, DateTimeOffset.Now);
    }

    // ------------------------------------------------------------------ Bezug und Kennzeichen beim Speichern

    [Fact]
    public void UpdateDraft_DoesNotChangeKindLinkOrCancellationFlag_ButLegacyReference()
    {
        var original = Finalized("RE-1");
        var storno = _invoices.Get(_invoices.CreateCorrection(original, Today, cancellation: true))!;

        _invoices.UpdateDraft(storno with { Kind = InvoiceKind.Invoice, CorrectedInvoiceId = null, IsCancellation = false });
        var reloaded = _invoices.Get(storno.Id)!;
        Assert.Equal(InvoiceKind.Correction, reloaded.Kind);
        Assert.Equal(original, reloaded.CorrectedInvoiceId);
        Assert.True(reloaded.IsCancellation);

        // Korrektur zu einer Altrechnung: Nummer/Datum der Ursprungsrechnung bleiben änderbar
        var external = _invoices.Get(_invoices.CreateExternalCorrection(_senderId, Today))!;
        _invoices.UpdateDraft(external with { CorrectedInvoiceNumber = "ALT-1", CorrectedInvoiceDate = Today.AddDays(-30) });
        Assert.Equal("ALT-1", _invoices.Get(external.Id)!.CorrectedInvoiceNumber);
        Assert.Equal(Today.AddDays(-30), _invoices.Get(external.Id)!.CorrectedInvoiceDate);
    }
}
