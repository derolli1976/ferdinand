using Dapper;
using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>
/// Prüfung vor dem Finalisieren (Vier-Augen-Prinzip): einreichen, freigeben, zurückweisen. Die Rechnung bleibt dabei
/// Entwurf (Spalte <c>review_status</c>); die Freigabe gilt nur für den Inhalt mit <see cref="Invoice.ApprovedFingerprint"/>.
/// </summary>
public sealed partial class InvoiceRepository
{
    /// <summary>
    /// Fingerabdruck des Inhalts ohne Prüf- und Entscheidungsfelder – sonst änderte das Setzen der Freigabe den Wert,
    /// mit dem verglichen wird.
    /// </summary>
    public static string ContentFingerprint(Invoice invoice) => Fingerprint(invoice with
    {
        ReviewStatus = ReviewStatus.None, ApprovedFingerprint = null, ReviewNote = null, OfferDecision = OfferDecision.None,
    });

    /// <summary>Freigegeben und seitdem inhaltlich unverändert.</summary>
    public static bool IsApproved(Invoice invoice) =>
        invoice.ReviewStatus == ReviewStatus.Approved && invoice.ApprovedFingerprint == ContentFingerprint(invoice);

    /// <summary>Zur Prüfung einreichen (Entwurf ohne laufende Prüfung; ein früherer Vermerk wird entfernt).</summary>
    /// <param name="expectedFingerprint"><see cref="Fingerprint"/> des Stands, den die Maske kennt; <c>null</c> = ohne Vergleich.</param>
    /// <returns><see cref="Fingerprint"/> des neuen Stands.</returns>
    public string SubmitForReview(long id, string? expectedFingerprint = null) =>
        ChangeReview(id, expectedFingerprint, AuditActions.ReviewSubmitted, current =>
        {
            if (current.ReviewStatus != ReviewStatus.None)
                throw new InvalidOperationException("Die Rechnung ist bereits zur Prüfung eingereicht bzw. freigegeben.");
            return (ReviewStatus.InReview, null, null);
        });

    /// <summary>Freigeben – gilt für den aktuell gespeicherten Inhalt.</summary>
    public string Approve(long id, string? expectedFingerprint = null) =>
        ChangeReview(id, expectedFingerprint, AuditActions.ReviewApproved, current =>
        {
            if (current.ReviewStatus != ReviewStatus.InReview)
                throw new InvalidOperationException("Freigeben lässt sich nur eine Rechnung, die zur Prüfung eingereicht ist.");
            return (ReviewStatus.Approved, ContentFingerprint(current), null);
        });

    /// <summary>Zurückweisen mit Begründung (auch eine schon erteilte Freigabe); die Rechnung wird wieder normaler Entwurf.</summary>
    public string Reject(long id, string reason, string? expectedFingerprint = null)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Bitte einen Grund angeben.", nameof(reason));
        return ChangeReview(id, expectedFingerprint, AuditActions.ReviewRejected, current =>
        {
            if (current.ReviewStatus == ReviewStatus.None)
                throw new InvalidOperationException("Die Rechnung ist nicht zur Prüfung eingereicht.");
            return (ReviewStatus.None, null, reason.Trim());
        });
    }

    private string ChangeReview(long id, string? expectedFingerprint, string action,
        Func<Invoice, (ReviewStatus Status, string? ApprovedFingerprint, string? Note)> change)
    {
        var fingerprint = "";
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c);
            EnsureDraft(c, tx, id);
            var before = Get(c, tx, id)!;
            if (expectedFingerprint is not null && Fingerprint(before) != expectedFingerprint)
                throw new ConcurrencyConflictException("Der Entwurf wurde inzwischen in einer anderen Sitzung geändert.");
            if (before.DocumentType != DocumentType.Invoice)
                throw new InvalidOperationException("Nur Rechnungen werden vor dem Finalisieren geprüft.");
            var (status, approved, note) = change(before);
            c.Execute($"""
                UPDATE {Sql.Invoices} SET review_status = @status, approved_fingerprint = @approved, review_note = @note WHERE id = @id;
                """, new { id, status = status == ReviewStatus.None ? null : status.ToString(), approved, note }, tx);
            var after = Get(c, tx, id)!;
            fingerprint = Fingerprint(after);
            AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(after), action, Changes(before, after));
            tx.Commit();
        });
        return fingerprint;
    }

    /// <summary>
    /// Nach dem Speichern: Hat sich der Inhalt einer freigegebenen Rechnung geändert, gilt die Freigabe nicht mehr –
    /// zurück auf „zur Prüfung“ (in derselben Transaktion). Liefert den Stand danach.
    /// </summary>
    private Invoice WithdrawStaleApproval(System.Data.Common.DbConnection c, System.Data.IDbTransaction tx, Invoice after)
    {
        if (after.ReviewStatus != ReviewStatus.Approved || IsApproved(after)) return after;
        c.Execute($"UPDATE {Sql.Invoices} SET review_status = 'InReview', approved_fingerprint = NULL WHERE id = @Id;", new { after.Id }, tx);
        return Get(c, tx, after.Id)!;
    }
}
