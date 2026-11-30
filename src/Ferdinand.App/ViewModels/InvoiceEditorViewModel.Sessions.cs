using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rechnungsmaske – Mehrbenutzerbetrieb: Der Entwurf wird nur gespeichert, wenn er seit dem Laden bzw. letzten
/// Speichern nicht in einer anderen Sitzung geändert, gelöscht oder finalisiert wurde (<see cref="InvoiceRepository.Fingerprint"/>).
/// Wer geändert hat, ist nicht bekannt. Außerdem: neue Rechnungsnummer, wenn die eingetragene inzwischen vergeben ist.
/// </summary>
public sealed partial class InvoiceEditorViewModel
{
    /// <summary>Stand des Entwurfs in der Datenbank, den die Maske zuletzt geladen bzw. gespeichert hat.</summary>
    private string? _fingerprint;

    /// <summary>
    /// Der Entwurf wurde in einer anderen Sitzung finalisiert: Die Maske muss schließen, auch wenn das Speichern
    /// gescheitert ist (z. B. beim Schließen mit „Jetzt speichern?“).
    /// </summary>
    public bool MustClose { get; private set; }

    internal const string ConflictMessage =
        "Der Entwurf wurde inzwischen in einer anderen Sitzung geändert. Die Änderungen in dieser Maske wurden nicht gespeichert.\n\n" +
        "Ja – neu laden: den aktuellen Stand anzeigen (die Änderungen in dieser Maske werden verworfen)\n" +
        "Nein – weiter bearbeiten: nichts speichern, die Maske bleibt unverändert (z. B. um Werte abzuschreiben)";

    internal const string DeletedQuestion = "Der Entwurf wurde in einer anderen Sitzung gelöscht. Als neuen Entwurf speichern?";

    internal const string FinalizedElsewhere =
        "Der Entwurf wurde inzwischen in einer anderen Sitzung finalisiert und kann nicht mehr geändert werden. " +
        "Die Änderungen in dieser Maske wurden nicht gespeichert; die Maske wird geschlossen.";

    /// <summary>
    /// Vorprüfung vor dem Speichern (ohne Schreibsperre): Entwurf noch vorhanden, noch Entwurf und unverändert?
    /// Gelöscht und „als neuen Entwurf speichern“ gewählt → die Maske gilt als neue Rechnung.
    /// </summary>
    /// <returns><c>true</c>, wenn gespeichert werden darf.</returns>
    private bool CheckStoredDraft()
    {
        if (InvoiceId is not long id) return true;
        var stored = _services.Invoices.Get(id);
        if (stored is null)
        {
            if (!_ui.Confirm(DeletedQuestion)) return false;
            ForgetStoredDraft();
            return true;
        }
        if (stored.Status != InvoiceStatus.Draft) { CloseFinalizedElsewhere(); return false; }
        if (_fingerprint is not null && InvoiceRepository.Fingerprint(stored) != _fingerprint) { ResolveConflict(); return false; }
        return true;
    }

    /// <summary>Der gespeicherte Entwurf ist noch Entwurf und entspricht dem zuletzt geladenen bzw. gespeicherten Stand.</summary>
    private bool StoredDraftUnchanged() =>
        InvoiceId is long id && _services.Invoices.Get(id) is { Status: InvoiceStatus.Draft } stored
        && InvoiceRepository.Fingerprint(stored) == _fingerprint;

    /// <summary>
    /// Legt den Entwurf an bzw. überschreibt ihn – nur, wenn er unverändert ist (endgültige Prüfung in der
    /// Schreibsperre). Merkt sich den gespeicherten Stand für das nächste Speichern.
    /// </summary>
    private bool StoreDraft(Invoice invoice)
    {
        if (InvoiceId is long id)
        {
            try
            {
                _fingerprint = _services.Invoices.UpdateDraft(invoice with { Id = id }, _fingerprint);
                RefreshHistory();
                RefreshReview(); // eine Änderung nach der Freigabe macht die Rechnung wieder „zur Prüfung“
                return true;
            }
            catch (ConcurrencyConflictException) { ResolveConflict(); return false; }
            catch (InvoiceLockedException) { CloseFinalizedElsewhere(); return false; }
            catch (RecordDeletedException)
            {
                if (!_ui.Confirm(DeletedQuestion)) return false;
                ForgetStoredDraft();
            }
        }
        // Art, Bezug und Storno-Kennzeichen stehen in der Rechnung aus der Maske – sie bleiben auch beim Neuanlegen
        InvoiceId = _services.Invoices.CreateDraft(invoice with { Id = 0 }, out var fingerprint);
        _fingerprint = fingerprint;
        RefreshHistory();
        RefreshReview();
        return true;
    }

    /// <summary>Der gespeicherte Entwurf existiert nicht mehr: beim nächsten Speichern neu anlegen.</summary>
    private void ForgetStoredDraft()
    {
        InvoiceId = null;
        _fingerprint = null;
    }

    /// <summary>Konflikt: neu laden (eigene Änderungen verwerfen) oder weiter bearbeiten (nichts speichern). Kein Überschreiben.</summary>
    private void ResolveConflict()
    {
        if (_ui.Confirm(ConflictMessage)) ReloadStoredDraft();
    }

    /// <summary>Füllt die Maske mit dem aktuellen Stand des Entwurfs aus der Datenbank.</summary>
    private void ReloadStoredDraft()
    {
        var current = InvoiceId is long id ? _services.Invoices.Get(id) : null;
        if (current is null)
        {
            _ui.Info("Der Entwurf wurde inzwischen in einer anderen Sitzung gelöscht. Die Maske bleibt unverändert; " +
                     "beim Speichern kann er als neuer Entwurf angelegt werden.");
            return;
        }
        if (current.Status != InvoiceStatus.Draft) { CloseFinalizedElsewhere(); return; }

        _loading = true;
        try
        {
            // Felder, die Load nur setzt, wenn die Rechnung sie hat
            SelectedRecipient = null;
            ClearDeliveryAddress();
            Load(current);
        }
        finally { _loading = false; }
        _fingerprint = InvoiceRepository.Fingerprint(current);
        _numberIssue = null;
        FinishLoading();
        RefreshHistory();
        RefreshReview();
        OnPropertyChanged(nameof(Title));
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Entwurf wurde in einer anderen Sitzung finalisiert: Hinweis und Maske schließen.</summary>
    private void CloseFinalizedElsewhere()
    {
        MustClose = true;
        _ui.Info(FinalizedElsewhere);
        CloseRequested?.Invoke(this, false);
    }

    // ------------------------------------------------------------------ Vergebene Rechnungsnummer

    /// <summary>Die eingetragene Nummer ist für die Absendefirma schon an einen finalisierten Beleg derselben Art vergeben.</summary>
    private bool NumberTaken() =>
        SelectedSender is { } sender && !string.IsNullOrWhiteSpace(Number) && _services.Invoices.NumberExists(sender.Id, Number, DocumentType);

    /// <summary>
    /// Fragt eine neue Rechnungsnummer ab (Vorschlag: nächste freie mit hochgezählten Ziffern am Ende) und trägt sie
    /// ein. <c>false</c> bei Abbruch – der Entwurf bleibt dann unverändert.
    /// </summary>
    private bool AskNewNumber()
    {
        var sender = SelectedSender!;
        var old = Number.Trim();
        var suggestion = InvoiceNumbers.Suggest(old, n => _services.Invoices.NumberExists(sender.Id, n, DocumentType));
        var message = $"Die {NumberLabel} „{old}“ ist für diese Absendefirma bereits vergeben (z. B. inzwischen in einer " +
                      $"anderen Sitzung {FinalizedWord}). Bitte eine neue {NumberLabel} eingeben" +
                      (suggestion is null ? "." : " – vorgeschlagen ist die nächste freie Nummer.");
        var number = _ui.AskText($"{NumberLabel} vergeben", message, suggestion ?? old, NewNumberProblem);
        if (number is null) return false;
        Number = number;
        return true;
    }

    /// <summary>Prüfung im Dialog „Rechnungsnummer vergeben“: nicht leer, nicht vergeben, kein gleicher Dateiname.</summary>
    private string? NewNumberProblem(string number)
    {
        if (string.IsNullOrWhiteSpace(number)) return $"Bitte eine {NumberLabel} eingeben.";
        var sender = SelectedSender!;
        return _services.Workflow.NumberIssue(sender, new Invoice
        {
            Id = InvoiceId ?? 0, SenderId = sender.Id, Number = number.Trim(), DocumentType = DocumentType,
            InvoiceDate = De.ToDateOnly(InvoiceDate) ?? DateOnly.FromDateTime(DateTime.Today),
        })?.Message;
    }
}
