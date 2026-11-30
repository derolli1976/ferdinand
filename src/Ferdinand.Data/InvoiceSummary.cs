using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>Kurzinfo für die Rechnungsliste.</summary>
public sealed record InvoiceSummary(
    long Id, InvoiceStatus Status, InvoiceKind Kind, long SenderId, string? Number,
    string RecipientName, DateOnly InvoiceDate, decimal GrossTotal, DateTimeOffset? SentAt,
    bool IsCancellation = false, string? CorrectedInvoiceNumber = null, CorrectionState CorrectionState = CorrectionState.None,
    string? CustomerNumber = null, InvoiceListDetails? Details = null, ReviewStatus ReviewStatus = ReviewStatus.None,
    DocumentType DocumentType = DocumentType.Invoice, OfferDecision OfferDecision = OfferDecision.None, bool OfferBilled = false)
{
    public bool IsOffer => DocumentType == DocumentType.Offer;

    /// <summary>
    /// Stand eines erstellten Angebots nach der Entscheidung des Kunden; „abgerechnet“ geht vor (siehe
    /// <see cref="OfferListState"/>). <c>null</c> bei Rechnungen, Angebotsentwürfen und offenen Angeboten.
    /// </summary>
    public OfferListState? OfferState => !IsOffer || Status == InvoiceStatus.Draft ? null
        : OfferBilled ? OfferListState.Billed
        : OfferDecision switch
        {
            OfferDecision.Accepted => OfferListState.Accepted,
            OfferDecision.Rejected => OfferListState.Rejected,
            _ => null,
        };
}

/// <summary>
/// Stand eines erstellten Angebots in Liste und Filter: „abgerechnet“ (eine daraus erzeugte Rechnung ist finalisiert)
/// geht der Entscheidung des Kunden vor – ein abgerechnetes Angebot erscheint nicht zugleich als „angenommen“.
/// </summary>
public enum OfferListState
{
    Accepted,
    Rejected,
    Billed,
}

/// <summary>
/// Weitere Kopfdaten für wählbare Spalten der Rechnungsliste (Liste je Benutzer, siehe <c>InvoiceListColumns</c>).
/// </summary>
public sealed record InvoiceListDetails(
    DateOnly? ServiceDate, DateOnly? ServicePeriodStart, DateOnly? ServicePeriodEnd, DateOnly? DueDate,
    string? OrderNumber, string? BuyerReference, string? ContactPerson, string? PaymentTerms, Address? DeliveryAddress,
    DateOnly? CorrectedInvoiceDate, PriceMode PriceMode, DateTimeOffset CreatedAt, DateTimeOffset? FinalizedAt,
    string? SellerOrderReference = null, DateOnly? ValidUntil = null);

/// <summary>Zuletzt verwendete Position (Vorschlagsliste, kein Artikelstamm).</summary>
/// <param name="PriceMode">Preisart der Rechnung, aus der die Position stammt (Vorschläge nur aus derselben Preisart).</param>
public sealed record LineSuggestion(string Name, string? Description, string UnitKey, decimal UnitPrice,
    TaxCategory TaxCategory, decimal TaxRate, string? ExemptionReason, PriceMode PriceMode = PriceMode.Gross);
