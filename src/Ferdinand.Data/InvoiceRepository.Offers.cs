using Dapper;
using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>Rechnung, die aus einem Angebot angelegt wurde (auch Entwürfe).</summary>
public sealed record OfferInvoice(long Id, string? Number, InvoiceStatus Status);

/// <summary>
/// Angebote: Rechnung aus einem erstellten Angebot anlegen, Entscheidung des Kunden festhalten, „abgerechnet“ ableiten
/// und die nächste Nummer vorschlagen. Angebote stehen in derselben Tabelle wie Rechnungen (<c>document_type</c>).
/// </summary>
public sealed partial class InvoiceRepository
{
    /// <summary>
    /// Neuer Rechnungsentwurf aus einem erstellten (oder versendeten) Angebot: Empfänger, Positionen, Preisart,
    /// Referenzen und Zahlungsbedingungen werden übernommen; Einleitung, Schlusstext und Gültigkeit gehören nur zum
    /// Angebot. Aus einem Angebot können mehrere Rechnungen entstehen (keine Teilabrechnung, kein Abgleich der Beträge).
    /// </summary>
    /// <exception cref="InvalidOperationException">Kein Angebot oder noch ein Entwurf.</exception>
    public long CreateInvoiceFromOffer(long offerId, DateOnly invoiceDate)
    {
        var offer = Get(offerId) ?? throw new KeyNotFoundException($"Angebot {offerId} nicht gefunden.");
        if (offer.DocumentType != DocumentType.Offer)
            throw new InvalidOperationException("Nur aus einem Angebot lässt sich eine Rechnung anlegen.");
        if (offer.Status == InvoiceStatus.Draft)
            throw new InvalidOperationException("Das Angebot ist noch ein Entwurf. Eine Rechnung lässt sich erst aus einem erstellten Angebot anlegen.");
        return CreateDraft(offer with
        {
            Id = 0, DocumentType = DocumentType.Invoice, Kind = InvoiceKind.Invoice, Number = null,
            InvoiceDate = invoiceDate, ServiceDate = invoiceDate, ServicePeriodStart = null, ServicePeriodEnd = null,
            OfferId = offerId, OfferDecision = OfferDecision.None, ValidUntil = null, IntroText = null,
            FreeText = null, // z. B. „Wir freuen uns auf Ihren Auftrag“ passt nicht auf die Rechnung
            DueDate = null,
            ReviewStatus = ReviewStatus.None, ApprovedFingerprint = null, ReviewNote = null,
            SenderSnapshot = null, FinalizedAt = null, SentAt = null, PdfPath = null, PdfSha256 = null,
        }, AuditActions.InvoiceFromOfferCreated, out _, AuditLabel(offer), sourceField: "OfferNumber");
    }

    /// <summary>
    /// Hält die Entscheidung des Kunden an einem erstellten Angebot fest (auch nachträglich änderbar und zurücknehmbar;
    /// das Protokoll führt jede Änderung). Die einzige Angabe, die sich nach dem Erstellen noch ändern darf.
    /// </summary>
    /// <exception cref="InvalidOperationException">Kein Angebot oder noch ein Entwurf.</exception>
    public void SetOfferDecision(long id, OfferDecision decision)
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var before = Get(c, tx, id) ?? throw new RecordDeletedException("Das Angebot existiert nicht mehr.");
        if (before.DocumentType != DocumentType.Offer || before.Status == InvoiceStatus.Draft)
            throw new InvalidOperationException("Die Entscheidung des Kunden lässt sich nur an einem erstellten Angebot festhalten.");
        if (before.OfferDecision == decision) return;
        c.Execute($"UPDATE {Sql.Invoices} SET offer_decision = @decision WHERE id = @id;", new { id, decision = Text(decision) }, tx);
        AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(before), AuditActions.OfferDecisionChanged,
            [new("OfferDecision", Text(before.OfferDecision), Text(decision))]);
        tx.Commit();

        static string? Text(OfferDecision value) => value == OfferDecision.None ? null : value.ToString();
    }

    /// <summary>Ids aller Angebote (z. B. damit das Protokoll deren Einträge als „Angebot“ zeigt).</summary>
    public IReadOnlySet<long> OfferIds()
    {
        using var c = db.Open();
        return c.Query<long>($"SELECT id FROM {Sql.Invoices} WHERE document_type = 'Offer';").ToHashSet();
    }

    /// <summary>Rechnungen, die aus dem Angebot angelegt wurden, älteste zuerst.</summary>
    public IReadOnlyList<OfferInvoice> InvoicesFromOffer(long offerId)
    {
        using var c = db.Open();
        return c.Query<(long Id, string? Number, string Status)>(
                $"SELECT id, number, status FROM {Sql.Invoices} WHERE offer_id = @offerId ORDER BY id;", new { offerId })
            .Select(r => new OfferInvoice(r.Id, r.Number, Enum.Parse<InvoiceStatus>(r.Status)))
            .ToList();
    }

    /// <summary>
    /// „Abgerechnet“: Aus dem Angebot ist mindestens eine finalisierte Rechnung entstanden. Wird abgeleitet, nicht
    /// gespeichert, und bleibt auch nach einem Storno dieser Rechnung bestehen.
    /// </summary>
    public bool IsOfferBilled(long offerId) => InvoicesFromOffer(offerId).Any(i => i.Status != InvoiceStatus.Draft);

    /// <summary>
    /// Vorschlag für die nächste Nummer eines manuell geführten Nummernkreises: die zuletzt erstellte Nummer der
    /// Absendefirma in dieser Belegart, letzte Zifferngruppe + 1 (<see cref="NumberSuggestion"/>); Nummern, die
    /// schon vergeben sind oder in einem Entwurf derselben Belegart stehen, werden übersprungen (eindeutig muss die
    /// Nummer erst beim Erstellen sein). <c>null</c>, wenn es noch keinen Beleg gibt oder die Nummer keine Ziffern hat.
    /// </summary>
    public string? SuggestNumber(long senderId, DocumentType documentType)
    {
        string? last;
        HashSet<string> used;
        using (var c = db.Open())
        {
            var args = new { senderId, documentType = documentType.ToString() };
            last = c.QueryFirstOrDefault<string?>($"""
                SELECT number FROM {Sql.Invoices}
                WHERE sender_id = @senderId AND document_type = @documentType AND status <> 'Draft'
                ORDER BY {Sql.Chronological("finalized_at")} DESC, id DESC {Sql.Limit("1")};
                """, args);
            used = c.Query<string>($"""
                SELECT number FROM {Sql.Invoices} WHERE sender_id = @senderId AND document_type = @documentType AND number IS NOT NULL;
                """, args).Select(n => n.Trim()).ToHashSet(StringComparer.Ordinal);
        }
        var next = NumberSuggestion.Next(last);
        for (var i = 0; next is not null && i < 50 && used.Contains(next); i++)
            next = NumberSuggestion.Next(next);
        return next is not null && !used.Contains(next) ? next : null;
    }
}
