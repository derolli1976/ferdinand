namespace Ferdinand.Core.Model;

/// <summary>Rechnungsposition. Der Einzelpreis ist brutto oder netto – je nach <see cref="Invoice.PriceMode"/>.</summary>
public sealed record InvoiceLine
{
    /// <summary>Bezeichnung (BT-153).</summary>
    public string Name { get; init; } = "";
    /// <summary>Mehrzeilige Beschreibung (BT-154).</summary>
    public string? Description { get; init; }
    /// <summary>Menge in der erfassten Einheit (bei „1000 Stück“: Anzahl Tausender).</summary>
    public decimal Quantity { get; init; }
    public string UnitKey { get; init; } = Units.Piece.Key;
    /// <summary>
    /// Einzelpreis je erfasster Einheit (bei „1000 Stück“: je 1000 Stück), brutto oder netto nach
    /// <see cref="Invoice.PriceMode"/>.
    /// </summary>
    public decimal UnitPrice { get; init; }
    public TaxCategory TaxCategory { get; init; } = TaxCategory.S;
    /// <summary>Steuersatz in Prozent (bei S z. B. 19 oder 7, sonst 0).</summary>
    public decimal TaxRate { get; init; } = 19m;
    /// <summary>Befreiungsgrund (BT-120), Pflicht bei allen Kategorien außer S.</summary>
    public string? ExemptionReason { get; init; }
}

/// <summary>Bezug einer Rechnung auf das erstellte Angebot, aus dem sie entstanden ist.</summary>
public sealed record OfferReference(string Number, DateOnly Date);

public sealed record Invoice
{
    public const int MaxLines = 3;

    public long Id { get; init; }
    /// <summary>Rechnung oder Angebot; nur beim Anlegen gesetzt.</summary>
    public DocumentType DocumentType { get; init; } = DocumentType.Invoice;
    public InvoiceStatus Status { get; init; } = InvoiceStatus.Draft;
    public InvoiceKind Kind { get; init; } = InvoiceKind.Invoice;
    /// <summary>
    /// Preisart der Einzelpreise. Beim Anlegen von der Absendefirma übernommen; danach gespeichert, damit ein späterer
    /// Wechsel der Einstellung bestehende Rechnungen nicht verändert. Korrekturen übernehmen die Preisart der Ursprungsrechnung.
    /// </summary>
    public PriceMode PriceMode { get; init; } = PriceMode.Gross;

    public long SenderId { get; init; }
    /// <summary>Stand der Absendefirma beim Finalisieren (danach unveränderlich).</summary>
    public SenderCompany? SenderSnapshot { get; init; }

    /// <summary>Verweis auf den Stammdatensatz (nur zur Wiederverwendung).</summary>
    public long? RecipientId { get; init; }
    /// <summary>Empfängerdaten dieser Rechnung (in der Maske editierbar, unabhängig vom Stammsatz).</summary>
    public Recipient Recipient { get; init; } = new();
    /// <summary>Abweichende Lieferanschrift; bei innergemeinschaftlicher Lieferung ist das Lieferland Pflicht.</summary>
    public Address? DeliveryAddress { get; init; }

    /// <summary>Rechnungsnummer, manuell vergeben; im Entwurf optional, beim Finalisieren Pflicht.</summary>
    public string? Number { get; init; }
    public DateOnly InvoiceDate { get; init; }
    public DateOnly? ServiceDate { get; init; }
    public DateOnly? ServicePeriodStart { get; init; }
    public DateOnly? ServicePeriodEnd { get; init; }

    /// <summary>Bestellnummer des Kunden (BT-13).</summary>
    public string? OrderNumber { get; init; }
    /// <summary>Referenz des Käufers (BT-10).</summary>
    public string? BuyerReference { get; init; }
    /// <summary>Ansprechpartner beim Kunden (BT-56).</summary>
    public string? ContactPerson { get; init; }
    /// <summary>Eigene Auftragsnummer (BT-14, Auftragsbestätigung des Verkäufers), z. B. Job- oder Vorgangsnummer.</summary>
    public string? SellerOrderReference { get; init; }

    /// <summary>
    /// Bei Korrektur: Verweis auf die Ursprungsrechnung in diesem Programm. <c>null</c> bei einer Korrektur zu einer
    /// Rechnung aus dem Altsystem (dann nur Nummer/Datum, ohne Betragsprüfung).
    /// </summary>
    public long? CorrectedInvoiceId { get; init; }
    /// <summary>Bei Korrektur: vollständiger Storno (alle Positionen unverändert) statt Teilkorrektur.</summary>
    public bool IsCancellation { get; init; }

    /// <summary>Bei Korrektur: Nummer der Ursprungsrechnung (BT-25).</summary>
    public string? CorrectedInvoiceNumber { get; init; }
    /// <summary>Bei Korrektur: Datum der Ursprungsrechnung (BT-26).</summary>
    public DateOnly? CorrectedInvoiceDate { get; init; }

    /// <summary>Zahlungsbedingungen als Freitext (BT-20).</summary>
    public string? PaymentTerms { get; init; }
    /// <summary>Fälligkeitsdatum (BT-9), optional.</summary>
    public DateOnly? DueDate { get; init; }
    /// <summary>Allgemeiner Freitext (BT-22).</summary>
    public string? FreeText { get; init; }

    public IReadOnlyList<InvoiceLine> Lines { get; init; } = [];

    // ------------------------------------------------------------------ Angebot

    /// <summary>Angebot: gültig bis (statt Fälligkeit).</summary>
    public DateOnly? ValidUntil { get; init; }
    /// <summary>Angebot: Einleitungstext über den Positionen.</summary>
    public string? IntroText { get; init; }
    /// <summary>Angebot: Entscheidung des Kunden (nach dem Erstellen von Hand gesetzt, änderbar).</summary>
    public OfferDecision OfferDecision { get; init; } = OfferDecision.None;
    /// <summary>Rechnung: Angebot, aus dem sie erzeugt wurde (nur beim Anlegen gesetzt).</summary>
    public long? OfferId { get; init; }
    /// <summary>
    /// Rechnung: Nummer und Datum des erstellten Angebots zu <see cref="OfferId"/> – für die Zeile „Unser Angebot“ auf
    /// dem PDF und den Verweis im XML. Wird beim Lesen ergänzt und nicht gespeichert; gehört deshalb weder zum
    /// Fingerabdruck noch zum Protokoll (dort steht die Nummer des Angebots beim Anlegen der Rechnung).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public OfferReference? Offer { get; init; }

    // ------------------------------------------------------------------ Prüfung vor dem Finalisieren

    public ReviewStatus ReviewStatus { get; init; } = ReviewStatus.None;
    /// <summary>Inhalts-Fingerabdruck des freigegebenen Stands (nur bei <see cref="ReviewStatus.Approved"/>).</summary>
    public string? ApprovedFingerprint { get; init; }
    /// <summary>Vermerk der Prüfung, z. B. der Grund einer Zurückweisung.</summary>
    public string? ReviewNote { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? FinalizedAt { get; init; }
    public DateTimeOffset? SentAt { get; init; }
    public string? PdfPath { get; init; }
    public string? PdfSha256 { get; init; }
}
