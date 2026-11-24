using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>Kurzinfo für die Rechnungsliste.</summary>
public sealed record InvoiceSummary(
    long Id, InvoiceStatus Status, InvoiceKind Kind, long SenderId, string? Number,
    string RecipientName, DateOnly InvoiceDate, decimal GrossTotal, DateTimeOffset? SentAt,
    bool IsCancellation = false, string? CorrectedInvoiceNumber = null, CorrectionState CorrectionState = CorrectionState.None,
    string? CustomerNumber = null);

/// <summary>Zuletzt verwendete Position (Vorschlagsliste, kein Artikelstamm).</summary>
/// <param name="PriceMode">Preisart der Rechnung, aus der die Position stammt (Vorschläge nur aus derselben Preisart).</param>
public sealed record LineSuggestion(string Name, string? Description, string UnitKey, decimal UnitPrice,
    TaxCategory TaxCategory, decimal TaxRate, string? ExemptionReason, PriceMode PriceMode = PriceMode.Gross);
