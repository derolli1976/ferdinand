using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rechnungsmaske – Prüfung vor dem Finalisieren (Vier-Augen-Prinzip, Einstellung der Absendefirma): zur Prüfung
/// einreichen, freigeben, zurückweisen. Vorerst darf jeder alles; gibt jemand eine selbst eingereichte Rechnung frei,
/// erscheint ein Hinweis. Wer eingereicht und freigegeben hat, steht im Protokoll.
/// </summary>
public sealed partial class InvoiceEditorViewModel
{
    /// <summary>Gespeicherter Prüfstatus des Entwurfs.</summary>
    [ObservableProperty] public partial ReviewStatus ReviewStatus { get; private set; }
    /// <summary>Text im Prüfbereich, z. B. „Zur Prüfung eingereicht von mmuster am 29.11.2026, 14:32.“</summary>
    [ObservableProperty] public partial string ReviewInfo { get; private set; } = "";
    /// <summary>Hinweis, wenn der angemeldete Benutzer die Rechnung selbst eingereicht hat; sonst leer.</summary>
    [ObservableProperty] public partial string ReviewSelfHint { get; private set; } = "";

    /// <summary>Die Absendefirma verlangt die Prüfung (Rechnungen, Korrekturen, Stornos – nie Angebote).</summary>
    public bool RequiresReview => !IsOffer && SelectedSender?.RequireReview == true;
    /// <summary>Prüfbereich zeigen: Prüfung verlangt oder schon begonnen bzw. zurückgewiesen.</summary>
    public bool ShowReview => RequiresReview || ReviewStatus != ReviewStatus.None || ReviewInfo.Length > 0;
    public bool CanSubmitForReview => RequiresReview && ReviewStatus == ReviewStatus.None;
    public bool CanApprove => ReviewStatus == ReviewStatus.InReview;
    public bool CanReject => ReviewStatus != ReviewStatus.None;
    public bool HasReviewSelfHint => ReviewSelfHint.Length > 0;
    /// <summary>Prüfung verlangt, aber noch nicht freigegeben – der Status erscheint dann nicht grün.</summary>
    public bool IsAwaitingReview => RequiresReview && ReviewStatus != ReviewStatus.Approved;

    /// <summary>Anzeigewerte des Prüfbereichs – ihre Änderung ist keine Änderung der Rechnung.</summary>
    private static readonly string[] ReviewProperties =
    [
        nameof(ReviewStatus), nameof(ReviewInfo), nameof(ReviewSelfHint), nameof(RequiresReview), nameof(ShowReview),
        nameof(CanSubmitForReview), nameof(CanApprove), nameof(CanReject), nameof(HasReviewSelfHint), nameof(IsAwaitingReview),
    ];

    partial void OnReviewStatusChanged(ReviewStatus value) => RaiseReviewState();
    partial void OnReviewInfoChanged(string value) => RaiseReviewState();
    partial void OnReviewSelfHintChanged(string value) => OnPropertyChanged(nameof(HasReviewSelfHint));

    private void RaiseReviewState()
    {
        foreach (var name in new[] { nameof(ShowReview), nameof(CanSubmitForReview), nameof(CanApprove), nameof(CanReject), nameof(RequiresReview), nameof(IsAwaitingReview) })
            OnPropertyChanged(name);
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>Prüfstatus und Text aus Datenbank und Protokoll neu lesen (nach Laden, Speichern und jeder Prüfaktion).</summary>
    private void RefreshReview()
    {
        var stored = InvoiceId is long id ? _services.Invoices.Get(id) : null;
        ReviewStatus = stored?.ReviewStatus ?? ReviewStatus.None;
        var entries = InvoiceId is long invoiceId ? _services.Audit.ForEntity(AuditEntity.Invoice, invoiceId) : [];
        var last = entries.LastOrDefault(e => e.Action is AuditActions.ReviewSubmitted or AuditActions.ReviewApproved or AuditActions.ReviewRejected
            or AuditActions.ReviewWithdrawn);
        var submitted = entries.LastOrDefault(e => e.Action == AuditActions.ReviewSubmitted);
        string By(AuditEntry e) => $"von {AuditTexts.ShortUser(e.UserName)} am {AuditTexts.Time(e.At)}";
        ReviewInfo = (ReviewStatus, last?.Action) switch
        {
            (ReviewStatus.InReview, AuditActions.ReviewApproved) =>
                "Nach der Freigabe geändert – die Rechnung muss erneut geprüft und freigegeben werden.",
            (ReviewStatus.InReview, AuditActions.ReviewWithdrawn) =>
                $"Freigabe zurückgenommen {By(last!)}: Bankverbindung oder Steuerdaten der Absendefirma wurden geändert – " +
                "die Rechnung muss erneut geprüft und freigegeben werden.",
            (ReviewStatus.InReview, _) when submitted is not null => $"Zur Prüfung eingereicht {By(submitted)}.",
            (ReviewStatus.InReview, _) => "Zur Prüfung eingereicht.",
            (ReviewStatus.Approved, AuditActions.ReviewApproved) => $"Freigegeben {By(last!)}.",
            (ReviewStatus.Approved, _) => "Freigegeben.",
            (_, AuditActions.ReviewRejected) => $"Zurückgewiesen {By(last!)}: {stored?.ReviewNote}",
            _ => "",
        };
        ReviewSelfHint = ReviewStatus == ReviewStatus.InReview && submitted is not null
                         && string.Equals(submitted.UserName, _services.Audit.CurrentUser(), StringComparison.OrdinalIgnoreCase)
            ? "Sie haben diese Rechnung selbst eingereicht – die Freigabe sollte eine andere Person erteilen."
            : "";
    }

    private string ReviewLabel => $"{KindTitle} {Number.Trim()}".TrimEnd();

    /// <summary>Speichert und reicht zur Prüfung ein.</summary>
    [RelayCommand]
    private void SubmitForReview()
    {
        if (!TrySave()) return;
        if (ReviewAction(() => _services.Invoices.SubmitForReview(InvoiceId!.Value, _fingerprint)))
            _ui.Info($"{ReviewLabel} ist zur Prüfung eingereicht. Finalisieren lässt sie sich nach der Freigabe.");
    }

    /// <summary>Gibt den gespeicherten Stand frei (vorher speichern; eine Änderung macht die Prüfung neu nötig).</summary>
    [RelayCommand]
    private void Approve()
    {
        if (IsDirty && !TrySave()) return;
        if (ReviewStatus != ReviewStatus.InReview) return; // das Speichern kann den Stand geändert haben
        var self = HasReviewSelfHint ? $"\n\nAchtung: {ReviewSelfHint}" : "";
        if (!_ui.Confirm($"{ReviewLabel} freigeben?\n\nDamit bestätigen Sie, dass die Rechnung geprüft und richtig ist. " +
                         $"Danach kann sie finalisiert werden; jede Änderung erfordert eine neue Prüfung.{self}"))
            return;
        ReviewAction(() => _services.Invoices.Approve(InvoiceId!.Value, _fingerprint));
    }

    /// <summary>Weist mit Begründung zurück; die Rechnung wird wieder ein normaler Entwurf.</summary>
    [RelayCommand]
    private void Reject()
    {
        if (IsDirty && !TrySave()) return;
        var reason = _ui.AskText("Rechnung zurückweisen",
            $"Warum wird {ReviewLabel} zurückgewiesen? Der Grund erscheint in der Maske und im Protokoll.", "",
            text => string.IsNullOrWhiteSpace(text) ? "Bitte einen Grund angeben." : null);
        if (reason is null) return;
        ReviewAction(() => _services.Invoices.Reject(InvoiceId!.Value, reason, _fingerprint));
    }

    /// <summary>Führt eine Prüfaktion aus; Konflikte wie beim Speichern. <c>true</c> bei Erfolg.</summary>
    private bool ReviewAction(Func<string> action)
    {
        if (InvoiceId is null) return false;
        try
        {
            _fingerprint = action();
            return true;
        }
        catch (ConcurrencyConflictException) { ResolveConflict(); return false; }
        catch (InvoiceLockedException) { CloseFinalizedElsewhere(); return false; }
        catch (RecordDeletedException) { _ui.Error("Der Entwurf wurde inzwischen in einer anderen Sitzung gelöscht."); return false; }
        catch (InvalidOperationException ex) { _ui.Error(ex.Message); return false; }
        finally
        {
            RefreshReview();
            RefreshHistory();
        }
    }

    /// <summary>
    /// Vor dem Finalisieren: Ist die Prüfung verlangt, muss der gespeicherte Stand freigegeben sein. Liefert die Meldung,
    /// wenn nicht; sonst <c>null</c>.
    /// </summary>
    private string? NotApprovedProblem()
    {
        if (!RequiresReview || InvoiceId is not long id) return null;
        var stored = _services.Invoices.Get(id);
        if (stored is not null && InvoiceRepository.IsApproved(stored)) return null;
        return ReviewStatus switch
        {
            ReviewStatus.None => "Bei dieser Absendefirma wird jede Rechnung vor dem Finalisieren geprüft. Bitte zuerst „Zur Prüfung einreichen“.",
            _ => "Die Rechnung ist noch nicht freigegeben (bzw. wurde nach der Freigabe geändert). Eine andere Person muss sie prüfen und freigeben.",
        };
    }
}
