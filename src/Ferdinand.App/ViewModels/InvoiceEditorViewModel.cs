using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Data;
using Ferdinand.Output.Layout;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rechnungsmaske (auch für Angebote, <see cref="IsOffer"/>): Erfassen, live rechnen und prüfen, speichern,
/// finalisieren bzw. Angebot erstellen. Aufgeteilt in Teildateien:
/// Empfänger und Kundennummer (<c>.Recipient</c>), Rechnen und Prüfen (<c>.Validation</c>), Vorschau (<c>.Preview</c>),
/// Mehrbenutzerbetrieb – Konflikte beim Speichern und vergebene Rechnungsnummer (<c>.Sessions</c>).
/// </summary>
public sealed partial class InvoiceEditorViewModel : ObservableObject
{
    // Abgeleitete Anzeigewerte: ihre Änderung ist keine Änderung der Rechnung
    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(IsDirty), nameof(Title), nameof(HasIssues), nameof(HasWarnings), nameof(KindTitle), nameof(StatusText),
        nameof(CanAddLine), nameof(RecentLines), nameof(PriceModeHint), nameof(History), nameof(OrderNumberLabel),
        nameof(BuyerReferenceLabel), nameof(ServiceDateLabel), nameof(SellerOrderReferenceLabel), nameof(OfferReferenceText),
        // Prüfbereich (InvoiceEditorViewModel.Review.cs)
        nameof(ReviewStatus), nameof(ReviewInfo), nameof(ReviewSelfHint), nameof(RequiresReview), nameof(ShowReview),
        nameof(CanSubmitForReview), nameof(CanApprove), nameof(CanReject), nameof(HasReviewSelfHint), nameof(IsAwaitingReview),
    ];

    private readonly AppServices _services;
    private readonly IUiService _ui;

    // Schalter, die Reaktionen auf Eigenschaftsänderungen unterdrücken:
    // _loading          – Felder werden aus der gespeicherten Rechnung gefüllt (keine Änderung, kein Nachschlagen)
    // _syncingSelection – nur die Auswahl „Aus Stamm“ wird nachgeführt, die Empfängerfelder bleiben (.Recipient)
    // _settingNumber    – die Kundennummer setzt das Programm, nicht der Benutzer (.Recipient)
    // _shiftingLines    – Positionen rücken nach; ein kopierter Preis gilt nicht als neu eingegeben
    private bool _loading;
    private bool _syncingSelection;
    private bool _settingNumber;
    private bool _shiftingLines;

    // Zwischenspeicher, damit nicht jeder Tastendruck die (ggf. entfernte) Datenbank abfragt
    private byte[]? _template;
    private LayoutConfig _layout = LayoutConfig.Default;
    // Das gespeicherte Layout der Firma ist nicht verwendbar (dann gilt das Standardlayout) – verhindert das Finalisieren
    private string? _layoutProblem;
    private ValidationIssue? _numberIssue;

    /// <param name="existing">Gespeicherter Entwurf; <c>null</c> = neuer Beleg der <paramref name="documentType"/>.</param>
    /// <param name="documentType">Belegart eines neuen Belegs (bei <paramref name="existing"/> gilt dessen Belegart).</param>
    public InvoiceEditorViewModel(AppServices services, IUiService ui, Invoice? existing = null,
        DocumentType documentType = DocumentType.Invoice)
    {
        _services = services;
        _ui = ui;
        DocumentType = existing?.DocumentType ?? documentType;
        Senders = services.Senders.List();
        Recipients = new ObservableCollection<Recipient>(services.Recipients.Search(null, 1000));
        RecentPaymentTerms = services.Invoices.RecentPaymentTerms();
        RecentFreeTexts = services.Invoices.RecentFreeTexts();
        _allRecentLines = services.Invoices.RecentLines();
        RecentLines = RecentLinesFor(PriceMode);
        Lines = [new LineViewModel(1), new LineViewModel(2), new LineViewModel(3)];
        foreach (var line in Lines)
            line.PropertyChanged += (_, e) =>
            {
                // vor Changed(): die Preisart-Warnung hängt davon ab, in welcher Preisart der Preis eingegeben wurde
                if (e.PropertyName is nameof(LineViewModel.Price) && !_loading && !_shiftingLines) _priceEntries.Note(line, PriceMode);
                // Ein- und Ausblenden allein ist keine Änderung der Rechnung
                if (e.PropertyName is not (nameof(LineViewModel.LineTotal) or nameof(LineViewModel.Suggestion) or nameof(LineViewModel.IsShown))) Changed();
            };

        _loading = true;
        if (existing is null)
        {
            var today = DateTime.Today;
            InvoiceDate = today;
            // Angebote nennen kein Leistungsdatum
            ServiceDate = IsOffer ? null : today;
            SelectedSender = Senders.FirstOrDefault();
            PriceMode = SelectedSender?.PriceMode ?? PriceMode.Gross;
            SuggestOfferNumber();
        }
        else
        {
            Load(existing);
            // Stand, den die Maske zeigt – nicht neu lesen, sonst ginge eine Änderung seit dem Laden der Liste unter
            if (existing.Id != 0) _fingerprint = InvoiceRepository.Fingerprint(existing);
        }
        _loading = false;
        FinishLoading();
        RefreshHistory();
        RefreshReview();
    }

    /// <summary>Nach dem Füllen der Felder: Preisarten merken, Änderungsstand zurücksetzen, prüfen und rechnen.</summary>
    private void FinishLoading()
    {
        foreach (var line in Lines) _priceEntries.Note(line, PriceMode); // gespeicherte Preise gelten in der gespeicherten Preisart
        IsDirty = false;
        CheckNumber(recalculate: false);
        Recalculate();
    }

    // ------------------------------------------------------------------ Auswahllisten

    public IReadOnlyList<SenderCompany> Senders { get; }
    public ObservableCollection<Recipient> Recipients { get; }
    public IReadOnlyList<string> RecentPaymentTerms { get; }
    public IReadOnlyList<string> RecentFreeTexts { get; }
    private readonly IReadOnlyList<LineSuggestion> _allRecentLines;
    /// <summary>Frühere Positionen in der Preisart dieser Rechnung (Preise anderer Preisart würden falsch übernommen).</summary>
    public IReadOnlyList<LineSuggestion> RecentLines { get; private set; }
    private List<LineSuggestion> RecentLinesFor(PriceMode mode) => _allRecentLines.Where(l => l.PriceMode == mode).ToList();
    public IReadOnlyList<UnitOfMeasure> UnitOptions => Units.All;
    public IReadOnlyList<Option<TaxCategory>> TaxCategoryOptions { get; } =
        Enum.GetValues<TaxCategory>().Select(c => new Option<TaxCategory>(c, TaxTexts.Label(c))).ToList();
    public IReadOnlyList<string> TaxRateOptions { get; } = ["19", "7"];

    public ObservableCollection<LineViewModel> Lines { get; }
    public ObservableCollection<TotalRow> Totals { get; } = [];
    /// <summary>Fehler – verhindern das Finalisieren.</summary>
    public ObservableCollection<string> Issues { get; } = [];
    /// <summary>Hinweise (<see cref="IssueSeverity.Warning"/>) – blockieren nicht, werden vor dem Finalisieren bestätigt.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Zusätzliche Prüfungen (nur für Tests, z. B. um einen Hinweis zu erzeugen).</summary>
    internal Func<Invoice, IEnumerable<ValidationIssue>>? ExtraChecks { get; set; }

    // ------------------------------------------------------------------ Bearbeitungshistorie

    /// <summary>„Zuletzt bearbeitet von …“ und Bearbeitungshistorie des Entwurfs (nach Laden und Speichern aktualisiert).</summary>
    [ObservableProperty] public partial HistoryViewModel History { get; private set; } = HistoryViewModel.Unsaved;

    private void RefreshHistory() =>
        History = HistoryViewModel.Load(_services.Audit, AuditEntity.Invoice, InvoiceId,
            id => Senders.FirstOrDefault(s => s.Id == id)?.ShortName);

    // ------------------------------------------------------------------ Belegart

    /// <summary>Belegart: Rechnung (mit Korrekturen und Stornos) oder Angebot; steht beim Anlegen fest.</summary>
    public DocumentType DocumentType { get; }
    public bool IsOffer => DocumentType == DocumentType.Offer;
    public bool IsInvoice => !IsOffer;
    /// <summary>Überschrift des Kopfbereichs: „Rechnung“ bzw. „Angebot“.</summary>
    public string DocumentHeader => IsOffer ? CorrectionTexts.Offer : "Rechnung";
    /// <summary>„Rechnungsnummer“ bzw. „Angebotsnummer“.</summary>
    public string NumberLabel => CorrectionTexts.NumberName(DocumentType);
    /// <summary>„Rechnungsdatum“ bzw. „Angebotsdatum“.</summary>
    public string DateLabel => CorrectionTexts.DateLabel(DocumentType);
    /// <summary>Angebote haben kein Leistungsdatum: der Bereich heißt dann nur „Referenzen“.</summary>
    public string ReferencesHeader => IsOffer ? "Referenzen" : "Leistung und Referenzen";
    /// <summary>Beim Angebot ist der Freitext der Schlusstext unter den Positionen.</summary>
    public string FreeTextLabel => IsOffer ? "Schlusstext" : "Freitext";
    public string TextsHeader => IsOffer ? "Zahlungsbedingungen und Schlusstext" : "Zahlungsbedingungen und Freitext";
    /// <summary>Hauptschaltfläche: „Finalisieren…“ bzw. „Angebot erstellen…“.</summary>
    public string FinalizeButtonText => IsOffer ? "Angebot erstellen…" : "Finalisieren…";
    public string FinalizeButtonToolTip => IsOffer
        ? "Angebot als PDF erzeugen, ablegen und sperren"
        : "E-Rechnung erzeugen, ablegen und sperren";
    /// <summary>„finalisiert“ bzw. „erstellt“ – für Meldungen.</summary>
    private string FinalizedWord => IsOffer ? "erstellt" : "finalisiert";

    /// <summary>Angebot: „Gültig bis“ (optional, nicht vor dem Angebotsdatum).</summary>
    [ObservableProperty] public partial DateTime? ValidUntil { get; set; }
    /// <summary>Angebot: Einleitung über den Positionen.</summary>
    [ObservableProperty] public partial string IntroText { get; set; } = "";

    // Rechnung aus einem Angebot: Bezug, beim Laden übernommen und beim Speichern mitgeführt (sonst fehlt „Unser
    // Angebot“ in der Vorschau bzw. ginge der Bezug beim Neuanlegen eines gelöschten Entwurfs verloren)
    private long? _offerId;
    private OfferReference? _offer;

    /// <summary>z. B. „Aus Angebot AN-2026-001 vom 20.11.2026“; leer ohne Bezug.</summary>
    public string OfferReferenceText => _offer is { } o ? $"Aus Angebot {o.Number} vom {De.Date(o.Date)}"
        : _offerId is not null ? "Aus einem Angebot (noch nicht erstellt)" : "";
    public bool HasOfferReference => OfferReferenceText.Length > 0;

    /// <summary>Zuletzt vorgeschlagene Angebotsnummer: bei Wechsel der Firma neu vorschlagen, solange sie unverändert ist.</summary>
    private string? _suggestedNumber;

    /// <summary>Neues Angebot: nächste Nummer im Angebotskreis der Absendefirma vorschlagen (letzte + 1).</summary>
    private void SuggestOfferNumber()
    {
        if (!IsOffer || InvoiceId is not null || SelectedSender is null) return;
        if (Number.Length > 0 && Number != _suggestedNumber) return; // selbst eingetragen
        _suggestedNumber = _services.Invoices.SuggestNumber(SelectedSender.Id, DocumentType.Offer) ?? "";
        Number = _suggestedNumber;
    }

    // ------------------------------------------------------------------ Kopf

    public long? InvoiceId { get; private set; }

    /// <summary>Fester Bezug auf eine Rechnung dieses Programms (Korrektur/Storno aus der Rechnungsliste).</summary>
    public long? CorrectedInvoiceId { get; private set; }
    /// <summary>Storno: Positionen sind unveränderlich (alle Positionen der Ursprungsrechnung).</summary>
    public bool IsCancellation { get; private set; }
    public bool IsLinkedCorrection => IsCorrection && CorrectedInvoiceId is not null;
    /// <summary>Korrektur zu einer Altrechnung: Nummer und Datum der Ursprungsrechnung frei eingebbar.</summary>
    public bool IsExternalCorrection => IsCorrection && CorrectedInvoiceId is null;
    public bool CanEditLines => !IsCancellation;
    public bool CanChangeSender => !IsLinkedCorrection;
    /// <summary>Korrekturen zu einer Rechnung dieses Programms gehen immer an deren Empfänger.</summary>
    public bool CanChangeRecipient => !IsLinkedCorrection;
    /// <summary>Erläuterung zur Korrektur (Restbetrag bzw. Storno-Hinweis) für die Maske.</summary>
    public string CorrectionHint { get; private set; } = "";

    // Ursprungsrechnung und bisherige Korrekturen – einmal geladen, für die Live-Prüfung
    private Invoice? _original;
    private IReadOnlyList<Invoice> _priorCorrections = [];

    [ObservableProperty] public partial SenderCompany? SelectedSender { get; set; }

    /// <summary>
    /// Preisart der Einzelpreise: bei neuen Rechnungen und beim Wechsel der Absendefirma deren Einstellung; ein geöffneter
    /// Entwurf behält seine gespeicherte Preisart; Korrekturen mit Bezug die der Ursprungsrechnung.
    /// </summary>
    [ObservableProperty] public partial PriceMode PriceMode { get; set; } = PriceMode.Gross;

    /// <summary>Preisart, in der die Preise der Positionen eingegeben wurden (für die Preisart-Warnung).</summary>
    private readonly PriceEntryModes _priceEntries = new();

    /// <summary>Hinweis über den Positionen, z. B. „Einzelpreise netto (zzgl. USt)“.</summary>
    public string PriceModeHint => PriceMode == PriceMode.Net
        ? "Einzelpreise netto – die Umsatzsteuer wird aufgeschlagen."
        : "Einzelpreise brutto – die Umsatzsteuer ist enthalten.";

    partial void OnPriceModeChanged(PriceMode value)
    {
        foreach (var line in Lines) line.PriceMode = value;
        RecentLines = RecentLinesFor(value);
        OnPropertyChanged(nameof(RecentLines));
        OnPropertyChanged(nameof(PriceModeHint));
    }
    [ObservableProperty] public partial bool IsCorrection { get; set; }
    [ObservableProperty] public partial string CorrectedInvoiceNumber { get; set; } = "";
    [ObservableProperty] public partial DateTime? CorrectedInvoiceDate { get; set; }

    [ObservableProperty] public partial string Number { get; set; } = "";
    [ObservableProperty] public partial DateTime? InvoiceDate { get; set; }
    [ObservableProperty] public partial bool UseServicePeriod { get; set; }
    [ObservableProperty] public partial DateTime? ServiceDate { get; set; }
    [ObservableProperty] public partial DateTime? ServicePeriodStart { get; set; }
    [ObservableProperty] public partial DateTime? ServicePeriodEnd { get; set; }
    [ObservableProperty] public partial DateTime? DueDate { get; set; }
    [ObservableProperty] public partial string OrderNumber { get; set; } = "";
    [ObservableProperty] public partial string BuyerReference { get; set; } = "";
    [ObservableProperty] public partial string SellerOrderReference { get; set; } = "";
    [ObservableProperty] public partial string ContactPerson { get; set; } = "";
    [ObservableProperty] public partial string PaymentTerms { get; set; } = "";
    [ObservableProperty] public partial string FreeText { get; set; } = "";

    /// <summary>Auswahl eines früheren Textes – wird übernommen und zurückgesetzt.</summary>
    [ObservableProperty] public partial string? PickPaymentTerms { get; set; }
    [ObservableProperty] public partial string? PickFreeText { get; set; }

    partial void OnPickPaymentTermsChanged(string? value)
    {
        if (value is null) return;
        PaymentTerms = value;
        PickPaymentTerms = null;
    }

    partial void OnPickFreeTextChanged(string? value)
    {
        if (value is null) return;
        FreeText = value;
        PickFreeText = null;
    }

    // ------------------------------------------------------------------ Zustand

    [ObservableProperty] public partial bool IsDirty { get; set; }

    public string Title => InvoiceId is null ? (IsOffer ? "Neues Angebot" : "Neue Rechnung") : $"{KindTitle} {Number}".TrimEnd() + " (Entwurf)";
    public bool HasIssues => Issues.Count > 0;
    public bool HasWarnings => Warnings.Count > 0;
    /// <summary>Beschriftungen wie auf dem PDF der gewählten Absendefirma (im Layout änderbar).</summary>
    public string OrderNumberLabel => _layout.Labels.OrderNumber ?? LayoutLabels.DefaultOrderNumber;
    public string BuyerReferenceLabel => _layout.Labels.BuyerReference ?? LayoutLabels.DefaultBuyerReference;
    public string ServiceDateLabel => _layout.Labels.ServiceDate ?? LayoutLabels.DefaultServiceDate;
    public string SellerOrderReferenceLabel => _layout.Labels.SellerOrderReference ?? LayoutLabels.DefaultSellerOrderReference;

    /// <summary>Art des Belegs als Überschrift: „Rechnung“, „Rechnungskorrektur“, „Stornorechnung“ oder „Angebot“.</summary>
    public string KindTitle => IsOffer ? CorrectionTexts.Offer
        : CorrectionTexts.Title(IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice, IsCancellation);
    public string StatusText =>
        HasIssues ? $"{Issues.Count} Fehler – noch nicht {(IsOffer ? "zu erstellen" : "finalisierbar")}"
        : RequiresReview && ReviewStatus == ReviewStatus.None ? "Bereit zur Prüfung – vor dem Finalisieren einreichen"
        : RequiresReview && ReviewStatus == ReviewStatus.InReview ? "Zur Prüfung eingereicht – wartet auf Freigabe"
        : HasWarnings ? $"Bereit zum {(IsOffer ? "Erstellen" : "Finalisieren")} – {Warnings.Count} Hinweis(e) prüfen"
        : IsOffer ? "Bereit zum Erstellen" : "Bereit zum Finalisieren";

    /// <summary>Die Vorschau sollte neu erzeugt werden (Fenster entprellt).</summary>
    public event EventHandler? PreviewRequested;
    /// <summary>Das Fenster soll geschlossen werden (Ergebnis: gespeichert/finalisiert).</summary>
    public event EventHandler<bool>? CloseRequested;

    // Die Absendefirma wird nach einem gescheiterten Wechsel zurückgestellt – nichts neu laden
    private bool _restoringSender;

    partial void OnSelectedSenderChanged(SenderCompany? oldValue, SenderCompany? newValue)
    {
        if (_restoringSender) return;
        var value = newValue;
        try
        {
            // erst alles lesen (Briefbogen, Layout, Nummernprüfung), dann übernehmen
            string? layoutProblem = null;
            var (template, layout) = value is null ? (null, LayoutConfig.Default) : _services.Workflow.LoadTemplate(value.Id, out layoutProblem);
            CheckNumber(recalculate: false);
            (_template, _layout, _layoutProblem) = (template, layout, layoutProblem);
        }
        catch (Exception ex) when (!_loading && DatabaseMessages.IsAccessFailure(ex))
        {
            // Setter einer Bindung: WPF finge die Ausnahme still ab – die Maske zeigte dann die neue Firma mit Briefbogen,
            // Layout und Beschriftungen der bisherigen. Darum melden und bei der bisherigen Firma bleiben.
            _ui.Error(DatabaseMessages.AccessFailed(_services.Settings, ex) + "\n\nDie Absendefirma wurde nicht gewechselt.");
            _restoringSender = true;
            try { SelectedSender = oldValue; }
            finally { _restoringSender = false; }
            // verzögert, weil WPF eine Änderung während der eigenen Aktualisierung der Auswahl nicht übernimmt
            if (SynchronizationContext.Current is { } context) context.Post(_ => OnPropertyChanged(nameof(SelectedSender)), null);
            return;
        }
        OnPropertyChanged(nameof(OrderNumberLabel));
        OnPropertyChanged(nameof(BuyerReferenceLabel));
        OnPropertyChanged(nameof(ServiceDateLabel));
        OnPropertyChanged(nameof(SellerOrderReferenceLabel));
        RaiseReviewState();
        if (!_loading) SuggestOfferNumber();
        // Wechsel der Firma durch den Benutzer: deren Preisart übernehmen (beim Laden bleibt die gespeicherte)
        // Schon erfasste Preise behalten ihre Preisart → Warnung (PriceModeWarnings), bis sie neu eingegeben sind
        if (!_loading && value is not null && !IsLinkedCorrection && value.PriceMode != PriceMode)
            PriceMode = value.PriceMode;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && !DerivedProperties.Contains(name)) Changed();
        if (e.PropertyName is nameof(IsCorrection)) OnPropertyChanged(nameof(KindTitle));
    }

    private void Changed()
    {
        if (_loading || _syncingSelection) return;
        IsDirty = true;
        Recalculate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ Befehle

    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>
    /// Speichert den Entwurf; <c>false</c> bei Eingabefehlern, Abbruch oder einem Konflikt mit einer anderen Sitzung
    /// (<see cref="MustClose"/> zeigt an, ob die Maske trotzdem schließen muss).
    /// </summary>
    public bool TrySave()
    {
        var errors = new List<string>();
        var invoice = BuildInvoice(errors);
        if (SelectedSender is null) errors.Add("Bitte eine Absendefirma wählen.");
        // Beim Speichern wird die Summe berechnet (Rechnungsliste) – zu große Beträge vorher abfangen
        try { InvoiceCalculator.Calculate(invoice); }
        catch (OverflowException) { errors.Add(AmountTooLarge); }
        if (errors.Count > 0)
        {
            _ui.Error("Speichern nicht möglich:\n• " + string.Join("\n• ", errors));
            return false;
        }

        // Mehrbenutzerbetrieb: erst prüfen, ob der Entwurf noch so gespeichert ist wie geladen – sonst würde der
        // Empfänger-Stamm geändert, obwohl der Entwurf dann nicht gespeichert wird (UpdateDraft prüft endgültig)
        if (!CheckStoredDraft()) return false;

        if (SaveRecipient && !string.IsNullOrWhiteSpace(invoice.Recipient.Address.Name))
        {
            if (SaveToRecipientMaster(invoice.Recipient) is not { } saved) return false;
            invoice = invoice with { RecipientId = saved.Id, Recipient = invoice.Recipient with { Id = saved.Id, CustomerNumber = saved.CustomerNumber } };
        }

        if (!StoreDraft(invoice)) return false;

        IsDirty = false;
        OnPropertyChanged(nameof(Title));
        return true;
    }

    [RelayCommand]
    private void SaveAndClose()
    {
        if (TrySave()) CloseRequested?.Invoke(this, true);
    }

    /// <summary>
    /// Speichert und finalisiert nach Bestätigung. Ist die Rechnungsnummer inzwischen vergeben (z. B. in einer anderen
    /// Sitzung finalisiert), wird eine neue abgefragt und das Finalisieren erneut angeboten.
    /// </summary>
    [RelayCommand]
    private void FinalizeInvoice()
    {
        while (true)
        {
            if (!TrySave()) return;
            if (NumberTaken())
            {
                if (AskNewNumber()) continue; // neue Nummer: speichern und erneut bestätigen lassen
                return;
            }
            CheckNumber(recalculate: false);
            CheckLayoutNow();
            Recalculate();
            var label = $"{KindTitle} {Number.Trim()}".TrimEnd();
            if (NotApprovedProblem() is { } notApproved)
            {
                _ui.Error($"{label} kann noch nicht {FinalizedWord} werden:\n• {notApproved}");
                return;
            }
            if (HasIssues)
            {
                _ui.Error($"{label} kann noch nicht {FinalizedWord} werden:\n• " + string.Join("\n• ", Issues));
                return;
            }
            var hints = HasWarnings ? "\n\nBitte die Hinweise prüfen:\n• " + string.Join("\n• ", Warnings) : "";
            if (!_ui.Confirm(IsOffer
                    ? $"{label} jetzt erstellen?{hints}\n\n" +
                      "Dabei wird das Angebot als PDF/A erzeugt und schreibgeschützt abgelegt. Danach kann es nicht mehr " +
                      "geändert werden – für ein geändertes Angebot das Angebot duplizieren und neu erstellen."
                    : $"{label} jetzt finalisieren?{hints}\n\n" +
                      "Dabei wird die E-Rechnung (PDF/A-3 mit ZUGFeRD-XML) erzeugt und schreibgeschützt abgelegt. " +
                      "Danach kann sie nicht mehr geändert werden – Änderungen nur noch per Rechnungskorrektur."))
                return;
            // Finalisiert wird der gespeicherte Stand: Hat eine andere Sitzung ihn während der Rückfrage geändert,
            // gelöscht oder finalisiert, behandelt das erneute Speichern den Fall (Konflikt, neu anlegen, schließen)
            if (!StoredDraftUnchanged()) continue;

            FinalizeResult result;
            try
            {
                result = _services.Workflow.Finalize(InvoiceId!.Value, _fingerprint);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // z. B. Netzlaufwerk weg während des Sperrens – ob die Rechnung finalisiert ist, zeigt die Rechnungsliste
                _ui.Error($"{label} konnte nicht {FinalizedWord} werden: {ex.Message}\n\nBitte den Status in der Rechnungsliste prüfen.");
                return;
            }
            if (!result.Success)
            {
                // Nummer seit der Prüfung eben in einer anderen Sitzung vergeben
                if (NumberTaken())
                {
                    if (AskNewNumber()) continue;
                    return;
                }
                _ui.Error($"{label} konnte nicht {FinalizedWord} werden:\n• " + string.Join("\n• ", result.Issues.Select(i => i.Message)));
                return;
            }

            ShowFinalized(result);
            return;
        }
    }

    /// <summary>Erfolgsmeldung nach dem Finalisieren; der Editor schließt in jedem Fall.</summary>
    private void ShowFinalized(FinalizeResult result)
    {
        var warnings = result.Warnings.Count > 0 ? "\n\nHinweise:\n• " + string.Join("\n• ", result.Warnings) : "";
        // „nur Datenbank“: keine Datei in der Ablage (PdfPath leer)
        var done = IsOffer ? "Erstellt" : "Finalisiert";
        var where = result.PdfPath is { } path ? $"{done} und abgelegt:\n{path}" : $"{done} – das PDF ist in der Datenbank gespeichert.";
        try
        {
            if (_ui.Confirm($"{where}{warnings}\n\nPDF jetzt öffnen?") && InvoiceId is long id && _services.Invoices.Get(id) is { } invoice)
                new InvoicePdfActions(_services, _ui).Open(invoice);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // z. B. SQL Server direkt nach dem Finalisieren nicht erreichbar – die Rechnung ist finalisiert, die Maske schließt
            _ui.Error($"{(IsOffer ? "Das Angebot ist erstellt" : "Die Rechnung ist finalisiert")}, das PDF konnte aber nicht geöffnet werden: {ex.Message}\n\n" +
                      "Es lässt sich später über die Rechnungsliste öffnen.");
        }
        finally
        {
            CloseRequested?.Invoke(this, true);
        }
    }

    // ------------------------------------------------------------------ Positionen

    [RelayCommand]
    private void ClearLine(LineViewModel? line) => line?.Clear();

    /// <summary>Weitere Position einblenden (höchstens drei; nicht beim Storno).</summary>
    public bool CanAddLine => CanEditLines && Lines.Any(l => !l.IsShown);

    [RelayCommand]
    private void AddLine()
    {
        if (!CanAddLine) return;
        Lines.First(l => !l.IsShown).IsShown = true;
        OnPropertyChanged(nameof(CanAddLine));
    }

    /// <summary>Entfernt eine Position (ab Platz 2): folgende Positionen rücken nach, der letzte Platz wird ausgeblendet.</summary>
    [RelayCommand]
    private void RemoveLine(LineViewModel? line)
    {
        if (line is null || line.IsFirst || !line.IsShown || !CanEditLines) return;
        var shown = Lines.Where(l => l.IsShown).ToList();
        _shiftingLines = true;
        try { _priceEntries.ShiftUp(shown, shown.IndexOf(line), (to, from) => to.CopyFrom(from)); }
        finally { _shiftingLines = false; }
        var last = shown[^1];
        last.Clear();
        last.IsShown = false;
        OnPropertyChanged(nameof(CanAddLine));
    }

    /// <summary>Plätze passend zu den vorhandenen Positionen einblenden (mindestens einer).</summary>
    private void ShowLines(int count)
    {
        foreach (var l in Lines) l.IsShown = l.Position <= Math.Max(1, count);
        OnPropertyChanged(nameof(CanAddLine));
    }

    // ------------------------------------------------------------------ Laden

    private void Load(Invoice inv)
    {
        InvoiceId = inv.Id;
        SelectedSender = Senders.FirstOrDefault(s => s.Id == inv.SenderId);
        PriceMode = inv.PriceMode;
        IsCorrection = inv.Kind == InvoiceKind.Correction;
        CorrectedInvoiceId = inv.CorrectedInvoiceId;
        IsCancellation = inv.IsCancellation;
        // Korrekturen tragen die (ggf. veraltete) Anschrift der Ursprungsrechnung – den Stamm nicht damit überschreiben
        if (IsCorrection) SaveRecipient = false;
        if (inv.CorrectedInvoiceId is long originalId)
        {
            _original = _services.Invoices.Get(originalId);
            _priorCorrections = _services.Invoices.FinalCorrectionsOf(originalId);
            if (_original is not null)
                CorrectionHint = IsCancellation
                    ? $"Storno der Rechnung {_original.Number}: Alle Positionen werden unverändert storniert und können nicht geändert werden."
                    : $"Noch nicht korrigierter Betrag von Rechnung {_original.Number}: {De.Euro(CorrectionRules.Remaining(_original, _priorCorrections))}. " +
                      "Positionen auf die zu erstattenden Mengen bzw. Beträge anpassen.";
        }
        CorrectedInvoiceNumber = inv.CorrectedInvoiceNumber ?? "";
        CorrectedInvoiceDate = De.ToDateTime(inv.CorrectedInvoiceDate);
        Number = inv.Number ?? "";
        InvoiceDate = De.ToDateTime(inv.InvoiceDate);
        UseServicePeriod = inv.ServicePeriodStart is not null;
        ServiceDate = De.ToDateTime(inv.ServiceDate);
        ServicePeriodStart = De.ToDateTime(inv.ServicePeriodStart);
        ServicePeriodEnd = De.ToDateTime(inv.ServicePeriodEnd);
        DueDate = De.ToDateTime(inv.DueDate);
        OrderNumber = inv.OrderNumber ?? "";
        BuyerReference = inv.BuyerReference ?? "";
        SellerOrderReference = inv.SellerOrderReference ?? "";
        ContactPerson = inv.ContactPerson ?? "";
        PaymentTerms = inv.PaymentTerms ?? "";
        FreeText = inv.FreeText ?? "";
        ValidUntil = De.ToDateTime(inv.ValidUntil);
        IntroText = inv.IntroText ?? "";
        _offerId = inv.OfferId;
        _offer = inv.Offer;
        OnPropertyChanged(nameof(OfferReferenceText));

        LoadRecipient(inv);

        for (int i = 0; i < Lines.Count; i++)
        {
            if (i < inv.Lines.Count) Lines[i].Load(inv.Lines[i]);
            else Lines[i].Clear();
        }
        ShowLines(inv.Lines.Count);
    }
}
