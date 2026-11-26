using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>Zeile der Rechnungsliste.</summary>
public sealed record InvoiceRow(InvoiceSummary Summary, string SenderName)
{
    public string Number => Summary.Number ?? "–";
    public string Date => De.Date(Summary.InvoiceDate);
    public string Recipient => Summary.RecipientName;
    public string Amount => De.Euro(Summary.GrossTotal);
    public string Kind => CorrectionTexts.Short(Summary.Kind, Summary.IsCancellation)
                          + (Summary.CorrectedInvoiceNumber is { Length: > 0 } n ? $" zu {n}" : "");
    /// <summary>Status für das farbige Etikett (Entwurf grau, Finalisiert blau, Versendet grün).</summary>
    public InvoiceStatus StatusKind => Summary.Status;
    public string StatusText => Summary.Status switch
    {
        InvoiceStatus.Draft => "Entwurf",
        InvoiceStatus.Finalized => "Finalisiert",
        _ => "Versendet",
    };
    /// <summary>Korrekturstand als zweites (orangefarbenes) Etikett, z. B. „storniert“; leer ohne Korrektur.</summary>
    public string CorrectionText => HasCorrection ? CorrectionTexts.State(Summary.CorrectionState) : "";
    public bool HasCorrection => Summary.CorrectionState != CorrectionState.None;
    /// <summary>Status als Text (Sortierung, Tests), z. B. „Finalisiert · storniert“.</summary>
    public string Status => StatusText + (HasCorrection ? " · " + CorrectionText : "");
    public bool IsCorrection => Summary.Kind == InvoiceKind.Correction;
    /// <summary>Finalisierte Rechnung (keine Korrektur), die noch storniert werden kann.</summary>
    public bool CanCancel => !IsDraft && !IsCorrection && Summary.CorrectionState == CorrectionState.None;
    /// <summary>Finalisierte Rechnung (keine Korrektur) mit noch nicht korrigiertem Restbetrag.</summary>
    public bool CanCorrect => !IsDraft && !IsCorrection
                              && Summary.CorrectionState is CorrectionState.None or CorrectionState.Partial;
    public string SentAt => Summary.SentAt is { } s ? s.ToLocalTime().ToString("dd.MM.yyyy", De.Culture) : "";
    public bool IsDraft => Summary.Status == InvoiceStatus.Draft;
    /// <summary>Finalisiert, aber noch nicht versendet.</summary>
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
    /// <summary>Rechnungen lassen sich duplizieren, Korrekturen und Stornos nicht.</summary>
    public bool CanDuplicate => !IsCorrection;
    /// <summary>Nur finalisierte, noch nicht versendete Rechnungen lassen sich als versendet markieren.</summary>
    public bool CanMarkSent => IsFinalized;
}
