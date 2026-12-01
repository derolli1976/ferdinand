using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>Zeile der Rechnungsliste (Rechnungen, Korrekturen, Stornos und Angebote).</summary>
public sealed record InvoiceRow(InvoiceSummary Summary, string SenderName)
{
    public string Number => Summary.Number ?? "–";
    /// <summary>Angebot (Belegart <see cref="Core.Model.DocumentType.Offer"/>) statt Rechnung.</summary>
    public bool IsOffer => Summary.IsOffer;
    /// <summary>„Rechnung“ oder „Angebot“ (für Meldungen; Korrekturen zählen als Rechnung).</summary>
    public string DocumentType => IsOffer ? CorrectionTexts.Offer : "Rechnung";
    /// <summary>Belegart in Meldungen, z. B. „Angebot AN-1“ bzw. „Rechnung RE-1“ (Korrekturen eingeschlossen).</summary>
    public string Label => $"{DocumentType} {Number}";
    public string Date => De.Date(Summary.InvoiceDate);
    public string Recipient => Summary.RecipientName;
    public string Amount => De.Euro(Summary.GrossTotal);
    /// <summary>Spalte „Belegart“: Rechnung, „Korrektur zu …“, „Storno zu …“ oder Angebot.</summary>
    public string Kind => IsOffer ? CorrectionTexts.Offer
        : CorrectionTexts.Short(Summary.Kind, Summary.IsCancellation) + (Summary.CorrectedInvoiceNumber is { Length: > 0 } n ? $" zu {n}" : "");
    /// <summary>Status für das farbige Etikett (Entwurf grau, Finalisiert/Erstellt blau, Versendet grün).</summary>
    public InvoiceStatus StatusKind => Summary.Status;
    public string StatusText => Summary.Status switch
    {
        InvoiceStatus.Draft when Summary.ReviewStatus == ReviewStatus.InReview => "Zur Prüfung",
        InvoiceStatus.Draft when Summary.ReviewStatus == ReviewStatus.Approved => "Freigegeben",
        InvoiceStatus.Draft => "Entwurf",
        InvoiceStatus.Finalized => IsOffer ? "Erstellt" : "Finalisiert",
        _ => "Versendet",
    };
    /// <summary>Korrekturstand als zweites (orangefarbenes) Etikett, z. B. „storniert“; leer ohne Korrektur.</summary>
    public string CorrectionText => HasCorrection ? CorrectionTexts.State(Summary.CorrectionState) : "";
    public bool HasCorrection => Summary.CorrectionState != CorrectionState.None;
    /// <summary>Stand eines erstellten Angebots: angenommen, abgelehnt oder abgerechnet (geht vor); sonst <c>null</c>.</summary>
    public OfferListState? OfferState => Summary.OfferState;
    /// <summary>Stand des Angebots als zweites Etikett, z. B. „abgerechnet“; leer ohne Entscheidung.</summary>
    public string OfferStateText => OfferStateLabel(OfferState);
    public bool HasOfferState => OfferState is not null;
    /// <summary>Zweites Etikett: Korrekturstand einer Rechnung bzw. Stand eines Angebots; leer ohne beides.</summary>
    public string NoteText => HasCorrection ? CorrectionText : OfferStateText;
    public bool HasNote => NoteText.Length > 0;
    /// <summary>Status als Text (Sortierung, Export der Angebote, Tests), z. B. „Finalisiert · storniert“, „Erstellt · angenommen“.</summary>
    public string Status => StatusText + (HasNote ? " · " + NoteText : "");
    public bool IsCorrection => Summary.Kind == InvoiceKind.Correction;
    /// <summary>Finalisierte Rechnung (keine Korrektur, kein Angebot), die noch storniert werden kann.</summary>
    public bool CanCancel => !IsDraft && !IsOffer && !IsCorrection && Summary.CorrectionState == CorrectionState.None;
    /// <summary>Finalisierte Rechnung (keine Korrektur, kein Angebot) mit noch nicht korrigiertem Restbetrag.</summary>
    public bool CanCorrect => !IsDraft && !IsOffer && !IsCorrection
                              && Summary.CorrectionState is CorrectionState.None or CorrectionState.Partial;
    /// <summary>Aus erstellten oder versendeten Angeboten lässt sich eine Rechnung anlegen (auch mehrere).</summary>
    public bool CanCreateInvoice => IsOffer && !IsDraft;
    /// <summary>Die Entscheidung des Kunden lässt sich an erstellten oder versendeten Angeboten festhalten.</summary>
    public bool CanDecide => IsOffer && !IsDraft;

    /// <summary>Text zum Stand eines Angebots (Liste, Filter, Export).</summary>
    public static string OfferStateLabel(OfferListState? state) => state switch
    {
        OfferListState.Accepted => "angenommen",
        OfferListState.Rejected => "abgelehnt",
        OfferListState.Billed => "abgerechnet",
        _ => "",
    };
    public string SentAt => Summary.SentAt is { } s ? s.ToLocalTime().ToString("dd.MM.yyyy", De.Culture) : "";
    public bool IsDraft => Summary.Status == InvoiceStatus.Draft;
    /// <summary>Finalisiert (Angebot: erstellt), aber noch nicht versendet.</summary>
    public bool IsFinalized => Summary.Status == InvoiceStatus.Finalized;
    /// <summary>Finalisiert oder versendet: die PDF liegt schreibgeschützt in der Ablage.</summary>
    public bool HasArchivedPdf => !IsDraft;
    /// <summary>Letzter Eintrag im Bearbeitungsprotokoll (Spalte „Zuletzt bearbeitet“); <c>null</c> ohne Einträge.</summary>
    public AuditEntry? LastEdit { get; init; }
    /// <summary>z. B. „mmuster, 26.11. 14:32“; leer bei Rechnungen ohne Protokolleintrag.</summary>
    public string LastEdited => LastEdit is { } e
        ? $"{AuditTexts.ShortUser(e.UserName)}, {e.At.ToLocalTime().ToString("dd.MM. HH:mm", De.Culture)}"
        : "";
    /// <summary>Sortierwert der Spalte „Zuletzt bearbeitet“.</summary>
    public DateTimeOffset? LastEditedAt => LastEdit?.At;
    /// <summary>Rechnungen und Angebote lassen sich duplizieren, Korrekturen und Stornos nicht.</summary>
    public bool CanDuplicate => !IsCorrection;
    /// <summary>Nur finalisierte bzw. erstellte, noch nicht versendete Belege lassen sich als versendet markieren.</summary>
    public bool CanMarkSent => IsFinalized;

    // ------------------------------------------------------------------ wählbare Spalten (InvoiceListColumns)

    private InvoiceListDetails? D => Summary.Details;

    public string CustomerNumber => Summary.CustomerNumber ?? "";
    /// <summary>Leistungsdatum oder -zeitraum, z. B. „01.11.2026 – 30.11.2026“.</summary>
    public string ServiceDate => D switch
    {
        { ServiceDate: { } d } => De.Date(d),
        { ServicePeriodStart: { } s, ServicePeriodEnd: { } e } => $"{De.Date(s)} – {De.Date(e)}",
        _ => "",
    };
    /// <summary>Sortierwert der Spalte „Leistungsdatum“.</summary>
    public DateOnly? ServiceDateSort => D?.ServiceDate ?? D?.ServicePeriodStart;
    public string DueDate => De.Date(D?.DueDate);
    /// <summary>„Gültig bis“ eines Angebots.</summary>
    public string ValidUntil => De.Date(D?.ValidUntil);
    public string OrderNumber => D?.OrderNumber ?? "";
    public string BuyerReference => D?.BuyerReference ?? "";
    public string SellerOrderReference => D?.SellerOrderReference ?? "";
    public string ContactPerson => D?.ContactPerson ?? "";
    public string PaymentTerms => D?.PaymentTerms ?? "";
    /// <summary>Lieferadresse einzeilig, z. B. „Lager Süd, Hof 1, 11111 Woanders“.</summary>
    public string DeliveryAddress => D?.DeliveryAddress is { } a
        ? string.Join(", ", new[] { a.Name, a.Line2, a.Street, $"{a.Postcode} {a.City}".Trim() }.Where(p => !string.IsNullOrWhiteSpace(p)))
        : "";
    /// <summary>Ursprungsrechnung einer Korrektur, z. B. „RE-2026-0001 vom 20.11.2026“.</summary>
    public string CorrectedInvoice => Summary.CorrectedInvoiceNumber is { Length: > 0 } n
        ? n + (D?.CorrectedInvoiceDate is { } d ? $" vom {De.Date(d)}" : "")
        : "";
    public string PriceMode => D?.PriceMode == Core.Model.PriceMode.Net ? "netto" : "brutto";
    public string CreatedAt => D is { } d ? d.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", De.Culture) : "";
    public string FinalizedAt => D?.FinalizedAt is { } f ? f.ToLocalTime().ToString("dd.MM.yyyy HH:mm", De.Culture) : "";
}
