using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>
/// Abbildung zwischen <see cref="Invoice"/>/<see cref="InvoiceLine"/> und den Tabellen <c>invoices</c> und
/// <c>invoice_lines</c>: Spaltenlisten, Zeilenklassen für Dapper und die Umwandlung in beide Richtungen.
/// </summary>
internal static class InvoiceMapping
{
    /// <summary>Kopfspalten, die beim Anlegen/Ändern eines Entwurfs geschrieben werden.</summary>
    public static readonly string[] HeaderColumns =
    [
        "kind", "sender_id", "recipient_id", "recipient", "delivery_address", "number", "invoice_date",
        "service_date", "service_period_start", "service_period_end", "order_number", "buyer_reference",
        "contact_person", "corrected_invoice_number", "corrected_invoice_date", "payment_terms", "due_date",
        "free_text", "gross_total", "corrected_invoice_id", "is_cancellation", "price_mode",
        "document_type", "seller_order_reference", "valid_until", "intro_text", "offer_id",
    ];

    /// <summary>
    /// Spalten, die sich nach dem Finalisieren nicht mehr ändern dürfen (alle außer status und sent_at). Grundlage der
    /// Sperr-Trigger aller Datenbanken.
    /// </summary>
    public static readonly string[] LockedColumns =
    [
        "id", "kind", "sender_id", "sender_snapshot", "recipient_id", "recipient", "delivery_address",
        "number", "invoice_date", "service_date", "service_period_start", "service_period_end",
        "order_number", "buyer_reference", "contact_person", "corrected_invoice_number", "corrected_invoice_date",
        "payment_terms", "due_date", "free_text", "gross_total", "created_at", "finalized_at", "pdf_path", "pdf_sha256",
        "corrected_invoice_id", "is_cancellation", "price_mode",
        "document_type", "seller_order_reference", "valid_until", "intro_text", "offer_id", "review_status", "approved_fingerprint",
        "review_note",
    ];

    /// <summary>
    /// Beim Ändern eines Entwurfs: ohne Belegart, Art und Bezüge (BT-25/26 bleiben für Korrekturen zu Altrechnungen
    /// änderbar). Prüfstatus und Angebotsentscheidung ändern eigene Abläufe.
    /// </summary>
    public static readonly string[] UpdateColumns =
        HeaderColumns.Except(["kind", "corrected_invoice_id", "is_cancellation", "document_type", "offer_id"]).ToArray();

    /// <summary>
    /// Spalten einer Position. Die Spalte <c>gross_unit_price</c> enthält den Einzelpreis in der Preisart der Rechnung
    /// (brutto oder netto); der Name bleibt aus Kompatibilität mit vorhandenen Datenbanken.
    /// </summary>
    public const string LineColumns =
        "invoice_id, position, name, description, quantity, unit_key, gross_unit_price AS unit_price, tax_category, tax_rate, exemption_reason";

    /// <summary>
    /// Lesen einer Rechnung samt Bezug auf ihr Angebot: alle Spalten und – nur wenn das Angebot erstellt ist – dessen
    /// Nummer und Datum (<see cref="Invoice.Offer"/>). Dahinter folgt die Bedingung auf <c>i</c>.
    /// </summary>
    public static string SelectWithOffer(SqlDialect sql) => $"""
        SELECT i.*, o.number AS offer_number, o.invoice_date AS offer_date
        FROM {sql.Invoices} i LEFT JOIN {sql.Invoices} o ON o.id = i.offer_id AND o.status <> 'Draft'
        """;

    /// <summary>Dapper-Parameter zu einer Spalte, z. B. <c>sender_id</c> → <c>@SenderId</c>.</summary>
    public static string Param(string column) => "@" + string.Concat(column.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    public static InvoiceRow ToRow(Invoice i) => new()
    {
        Id = i.Id,
        Kind = i.Kind.ToString(),
        SenderId = i.SenderId,
        RecipientId = i.RecipientId,
        Recipient = DbText.ToJson(i.Recipient)!,
        DeliveryAddress = DbText.ToJson(i.DeliveryAddress),
        Number = DbText.NullIfBlank(i.Number),
        InvoiceDate = DbText.Date(i.InvoiceDate)!,
        ServiceDate = DbText.Date(i.ServiceDate),
        ServicePeriodStart = DbText.Date(i.ServicePeriodStart),
        ServicePeriodEnd = DbText.Date(i.ServicePeriodEnd),
        OrderNumber = DbText.NullIfBlank(i.OrderNumber),
        BuyerReference = DbText.NullIfBlank(i.BuyerReference),
        ContactPerson = DbText.NullIfBlank(i.ContactPerson),
        CorrectedInvoiceNumber = DbText.NullIfBlank(i.CorrectedInvoiceNumber),
        CorrectedInvoiceDate = DbText.Date(i.CorrectedInvoiceDate),
        CorrectedInvoiceId = i.Kind == InvoiceKind.Correction ? i.CorrectedInvoiceId : null,
        IsCancellation = i.Kind == InvoiceKind.Correction && i.IsCancellation ? 1 : 0,
        PaymentTerms = DbText.NullIfBlank(i.PaymentTerms),
        DueDate = DbText.Date(i.DueDate),
        FreeText = DbText.NullIfBlank(i.FreeText),
        GrossTotal = DbText.Dec(InvoiceCalculator.Calculate(i).GrossTotal),
        PriceMode = i.PriceMode.ToString(),
        CreatedAt = DbText.Time(i.CreatedAt)!,
        DocumentType = i.DocumentType.ToString(),
        SellerOrderReference = DbText.NullIfBlank(i.SellerOrderReference),
        ValidUntil = DbText.Date(i.ValidUntil),
        IntroText = DbText.NullIfBlank(i.IntroText),
        OfferId = i.DocumentType == DocumentType.Invoice ? i.OfferId : null,
        OfferDecision = i.OfferDecision == Core.Model.OfferDecision.None ? null : i.OfferDecision.ToString(),
        ReviewStatus = i.ReviewStatus == Core.Model.ReviewStatus.None ? null : i.ReviewStatus.ToString(),
        ApprovedFingerprint = i.ApprovedFingerprint,
        ReviewNote = DbText.NullIfBlank(i.ReviewNote),
    };

    /// <summary>Parameter zum Einfügen einer Position (Spalten siehe <see cref="LineColumns"/>).</summary>
    public static object LineParameters(long invoiceId, int position, InvoiceLine l) => new
    {
        invoiceId, position, l.Name, Description = DbText.NullIfBlank(l.Description),
        Quantity = DbText.Dec(l.Quantity), l.UnitKey, UnitPrice = DbText.Dec(l.UnitPrice),
        TaxCategory = l.TaxCategory.ToString(), TaxRate = DbText.Dec(l.TaxRate), ExemptionReason = DbText.NullIfBlank(l.ExemptionReason),
    };

    public static Invoice FromRow(InvoiceRow r, IReadOnlyList<InvoiceLine> lines) => new()
    {
        Id = r.Id,
        Status = Enum.Parse<InvoiceStatus>(r.Status),
        Kind = Enum.Parse<InvoiceKind>(r.Kind),
        PriceMode = Enum.Parse<PriceMode>(r.PriceMode),
        SenderId = r.SenderId,
        SenderSnapshot = DbText.FromJson<SenderCompany>(r.SenderSnapshot),
        RecipientId = r.RecipientId,
        Recipient = DbText.FromJson<Recipient>(r.Recipient)!,
        DeliveryAddress = DbText.FromJson<Address>(r.DeliveryAddress),
        Number = r.Number,
        InvoiceDate = DbText.Date(r.InvoiceDate)!.Value,
        ServiceDate = DbText.Date(r.ServiceDate),
        ServicePeriodStart = DbText.Date(r.ServicePeriodStart),
        ServicePeriodEnd = DbText.Date(r.ServicePeriodEnd),
        OrderNumber = r.OrderNumber,
        BuyerReference = r.BuyerReference,
        ContactPerson = r.ContactPerson,
        CorrectedInvoiceNumber = r.CorrectedInvoiceNumber,
        CorrectedInvoiceDate = DbText.Date(r.CorrectedInvoiceDate),
        CorrectedInvoiceId = r.CorrectedInvoiceId,
        IsCancellation = r.IsCancellation != 0,
        PaymentTerms = r.PaymentTerms,
        DueDate = DbText.Date(r.DueDate),
        FreeText = r.FreeText,
        Lines = lines,
        CreatedAt = DbText.Time(r.CreatedAt)!.Value,
        FinalizedAt = DbText.Time(r.FinalizedAt),
        SentAt = DbText.Time(r.SentAt),
        PdfPath = r.PdfPath,
        PdfSha256 = r.PdfSha256,
        DocumentType = Enum.Parse<DocumentType>(r.DocumentType),
        SellerOrderReference = r.SellerOrderReference,
        ValidUntil = DbText.Date(r.ValidUntil),
        IntroText = r.IntroText,
        OfferId = r.OfferId,
        Offer = r.OfferId is not null && r.OfferNumber is not null && DbText.Date(r.OfferDate) is { } offerDate
            ? new OfferReference(r.OfferNumber, offerDate) : null,
        OfferDecision = r.OfferDecision is null ? Core.Model.OfferDecision.None : Enum.Parse<OfferDecision>(r.OfferDecision),
        ReviewStatus = r.ReviewStatus is null ? Core.Model.ReviewStatus.None : Enum.Parse<ReviewStatus>(r.ReviewStatus),
        ApprovedFingerprint = r.ApprovedFingerprint,
        ReviewNote = r.ReviewNote,
    };

    public static InvoiceLine FromRow(LineRow r) => new()
    {
        Name = r.Name,
        Description = r.Description,
        Quantity = DbText.Dec(r.Quantity),
        UnitKey = r.UnitKey,
        UnitPrice = DbText.Dec(r.UnitPrice),
        TaxCategory = Enum.Parse<TaxCategory>(r.TaxCategory),
        TaxRate = DbText.Dec(r.TaxRate),
        ExemptionReason = r.ExemptionReason,
    };

    /// <summary>Eintrag der Rechnungsliste; Korrekturstand nach <see cref="Core.Validation.CorrectionRules.StateOf"/>.</summary>
    public static InvoiceSummary ToSummary(SummaryRow r)
    {
        var recipient = DbText.FromJson<Recipient>(r.Recipient)!;
        var corrected = (r.CorrectedTotals ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Sum(t => DbText.Dec(t));
        var state = Core.Validation.CorrectionRules.StateOf(r.CorrectionCount, r.Cancelled != 0, DbText.Dec(r.GrossTotal), corrected);
        return new InvoiceSummary(r.Id, Enum.Parse<InvoiceStatus>(r.Status), Enum.Parse<InvoiceKind>(r.Kind), r.SenderId,
            r.Number, recipient.Address.Name, DbText.Date(r.InvoiceDate)!.Value,
            DbText.Dec(r.GrossTotal), DbText.Time(r.SentAt), r.IsCancellation != 0, r.CorrectedInvoiceNumber, state,
            recipient.CustomerNumber,
            new InvoiceListDetails(DbText.Date(r.ServiceDate), DbText.Date(r.ServicePeriodStart), DbText.Date(r.ServicePeriodEnd),
                DbText.Date(r.DueDate), r.OrderNumber, r.BuyerReference, r.ContactPerson, r.PaymentTerms,
                DbText.FromJson<Address>(r.DeliveryAddress), DbText.Date(r.CorrectedInvoiceDate), Enum.Parse<PriceMode>(r.PriceMode),
                DbText.Time(r.CreatedAt)!.Value, DbText.Time(r.FinalizedAt), r.SellerOrderReference, DbText.Date(r.ValidUntil)),
            r.ReviewStatus is null ? Core.Model.ReviewStatus.None : Enum.Parse<ReviewStatus>(r.ReviewStatus),
            Enum.Parse<DocumentType>(r.DocumentType),
            r.OfferDecision is null ? Core.Model.OfferDecision.None : Enum.Parse<OfferDecision>(r.OfferDecision),
            r.OfferBilled != 0);
    }

    public static LineSuggestion ToSuggestion(SuggestionRow r)
    {
        var line = FromRow(r);
        return new LineSuggestion(line.Name, line.Description, line.UnitKey, line.UnitPrice, line.TaxCategory,
            line.TaxRate, line.ExemptionReason, Enum.Parse<PriceMode>(r.PriceMode));
    }
}

/// <summary>Zeile der Tabelle <c>invoices</c> (Texte wie gespeichert, siehe <see cref="DbText"/>).</summary>
internal class InvoiceRow
{
    public long Id { get; set; }
    public string Status { get; set; } = "";
    public string Kind { get; set; } = "";
    public long SenderId { get; set; }
    public string? SenderSnapshot { get; set; }
    public long? RecipientId { get; set; }
    public string Recipient { get; set; } = "";
    public string? DeliveryAddress { get; set; }
    public string? Number { get; set; }
    public string InvoiceDate { get; set; } = "";
    public string? ServiceDate { get; set; }
    public string? ServicePeriodStart { get; set; }
    public string? ServicePeriodEnd { get; set; }
    public string? OrderNumber { get; set; }
    public string? BuyerReference { get; set; }
    public string? ContactPerson { get; set; }
    public string? CorrectedInvoiceNumber { get; set; }
    public string? CorrectedInvoiceDate { get; set; }
    public long? CorrectedInvoiceId { get; set; }
    public long IsCancellation { get; set; }
    public string? PaymentTerms { get; set; }
    public string? DueDate { get; set; }
    public string? FreeText { get; set; }
    public string GrossTotal { get; set; } = "0";
    public string PriceMode { get; set; } = nameof(Core.Model.PriceMode.Gross);
    public string CreatedAt { get; set; } = "";
    public string? FinalizedAt { get; set; }
    public string? SentAt { get; set; }
    public string? PdfPath { get; set; }
    public string? PdfSha256 { get; set; }
    public string DocumentType { get; set; } = nameof(Core.Model.DocumentType.Invoice);
    public string? SellerOrderReference { get; set; }
    public string? ValidUntil { get; set; }
    public string? IntroText { get; set; }
    public long? OfferId { get; set; }
    public string? OfferDecision { get; set; }
    public string? ReviewStatus { get; set; }
    public string? ApprovedFingerprint { get; set; }
    public string? ReviewNote { get; set; }

    // Keine Spalten der Tabelle: Nummer und Datum des erstellten Angebots zu offer_id (siehe InvoiceMapping.SelectWithOffer)
    public string? OfferNumber { get; set; }
    public string? OfferDate { get; set; }
}

/// <summary>Rechnung mit dem Korrekturstand aus den finalisierten Korrekturen (Rechnungsliste).</summary>
internal sealed class SummaryRow : InvoiceRow
{
    /// <summary>Anzahl der finalisierten Korrekturen und Stornos.</summary>
    public long CorrectionCount { get; set; }
    /// <summary>1, wenn ein Storno darunter ist.</summary>
    public long Cancelled { get; set; }
    /// <summary>Gespeicherte Bruttobeträge der Korrekturen, durch <c>;</c> getrennt.</summary>
    public string? CorrectedTotals { get; set; }
    /// <summary>1, wenn aus dem Angebot eine Rechnung finalisiert wurde („abgerechnet“).</summary>
    public long OfferBilled { get; set; }
}

/// <summary>Zeile der Tabelle <c>invoice_lines</c> (Spalten siehe <see cref="InvoiceMapping.LineColumns"/>).</summary>
internal class LineRow
{
    public long InvoiceId { get; set; }
    public long Position { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Quantity { get; set; } = "0";
    public string UnitKey { get; set; } = "";
    /// <summary>Einzelpreis in der Preisart der Rechnung (Spalte <c>gross_unit_price</c>, siehe <see cref="InvoiceMapping.LineColumns"/>).</summary>
    public string UnitPrice { get; set; } = "0";
    public string TaxCategory { get; set; } = "";
    public string TaxRate { get; set; } = "0";
    public string? ExemptionReason { get; set; }
}

/// <summary>Position mit der Preisart ihrer Rechnung (Vorschlagsliste).</summary>
internal sealed class SuggestionRow : LineRow
{
    public string PriceMode { get; set; } = nameof(Core.Model.PriceMode.Gross);
}
