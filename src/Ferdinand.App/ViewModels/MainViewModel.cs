using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Hauptfenster: Rechnungsliste (Rechnungen und Angebote) mit Filter und Befehlen zum markierten Beleg, Stammdaten,
/// Einstellungen.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    /// <param name="time">Uhr für die Pause zwischen zwei Aktualisierungen (Tests); Standard: Systemuhr.</param>
    /// <param name="preferences">Persönliche Anzeige-Einstellungen; Standard: je Benutzer in der Datenbank.</param>
    public MainViewModel(AppServices services, IUiService ui, SettingsStore? settingsStore = null, TimeProvider? time = null,
        UiPreferences? preferences = null)
    {
        _services = services;
        _ui = ui;
        _settingsStore = settingsStore ?? new SettingsStore();
        _time = time ?? TimeProvider.System;
        Preferences = preferences ?? new UiPreferences(new Data.UserSettingsRepository(services.Database));
        Refresh();
    }

    /// <summary>Persönliche Anzeige-Einstellungen (Spalten der Rechnungsliste).</summary>
    public UiPreferences Preferences { get; }

    private readonly TimeProvider _time;
    private long _lastLoad;
    private bool _rebuildingFilters;

    /// <summary>
    /// Mindestabstand zum letzten Laden, bevor <see cref="RefreshOnActivation"/> erneut lädt (kein doppeltes Laden,
    /// z. B. nach dem Schließen der Rechnungsmaske, die selbst aktualisiert).
    /// </summary>
    public static readonly TimeSpan ActivationPause = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _settingsStore;

    /// <summary>Ordner der PDF-Anleitungen (für Tests änderbar).</summary>
    internal string HelpDirectory { get; set; } = AppInfo.HelpDirectory;

    public string Location => _services.Settings.DatabaseKind == DatabaseKind.SqlServer
        ? $"Datenbank: {_services.Settings.DatabaseDisplay}   ·   Ablage: {AboutViewModel.ArchiveText(_services.Settings)}"
        : $"Daten: {_services.Settings.DataDirectory}   ·   Ablage: {_services.Settings.EffectiveArchiveDirectory}";

    public string VersionText => AppInfo.Title;

    /// <summary>Demo-Modus (temporäre Beispieldaten): Hinweisband im Hauptfenster, „Speicherorte“ gesperrt.</summary>
    public bool IsDemo => _services.Settings.IsDemo;
    private bool CanEditSettings() => !IsDemo;

    public const string DemoBanner =
        "DEMO-MODUS – fiktive Beispieldaten. Alle Änderungen werden beim Beenden verworfen; erzeugte PDFs tragen das Wasserzeichen „DEMO“.";

    public IReadOnlyList<Option<StatusChoice>> StatusOptions { get; } =
    [
        new(new(null), "Alle"), new(new(InvoiceStatus.Draft), "Entwürfe"),
        new(new(InvoiceStatus.Draft, ReviewStatus.InReview), "Zur Prüfung"), new(new(InvoiceStatus.Draft, ReviewStatus.Approved), "Freigegeben"),
        new(new(InvoiceStatus.Finalized), "Finalisiert (nicht versendet)"), new(new(InvoiceStatus.Sent), "Versendet"),
        new(new(null, Offer: OfferListState.Accepted), "Angebote: angenommen"),
        new(new(null, Offer: OfferListState.Rejected), "Angebote: abgelehnt"),
        new(new(null, Offer: OfferListState.Billed), "Angebote: abgerechnet"),
    ];

    /// <summary>Filter „Belegart“: alle, nur Rechnungen (mit Korrekturen und Stornos) oder nur Angebote.</summary>
    public IReadOnlyList<Option<DocumentType?>> DocumentTypeOptions { get; } =
    [
        new(null, "Alle"), new(DocumentType.Invoice, "Rechnungen"), new(DocumentType.Offer, "Angebote"),
    ];

    [ObservableProperty] public partial Option<DocumentType?>? DocumentTypeFilter { get; set; }

    public ObservableCollection<Option<long?>> SenderOptions { get; } = [];
    public ObservableCollection<InvoiceRow> Invoices { get; } = [];

    [ObservableProperty] public partial Option<StatusChoice>? StatusFilter { get; set; }
    [ObservableProperty] public partial Option<long?>? SenderFilter { get; set; }

    /// <summary>Empfänger aus dem Stamm, sortiert nach Name; „Alle Empfänger“ zuerst.</summary>
    public ObservableCollection<RecipientFilterOption> RecipientOptions { get; } = [];

    [ObservableProperty] public partial RecipientFilterOption? RecipientFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    public partial string Search { get; set; } = "";

    public bool HasSearch => Search.Length > 0;

    /// <summary>Anzahl der angezeigten Belege.</summary>
    [ObservableProperty] public partial string CountText { get; private set; } = "";

    /// <summary>Summe der finalisierten, noch nicht versendeten Rechnungen der Liste (Korrekturen abgezogen, ohne Angebote).</summary>
    [ObservableProperty] public partial string OpenSumText { get; private set; } = "";

    /// <summary>Die Liste ist leer (Hinweis statt leerer Tabelle).</summary>
    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    [ObservableProperty] public partial string EmptyText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(DuplicateCommand), nameof(CorrectionCommand), nameof(CancelCommand),
        nameof(MarkSentCommand), nameof(DeleteDraftCommand), nameof(OpenPdfCommand), nameof(VerifyCommand), nameof(PrintCommand),
        nameof(ShowPdfInExplorerCommand), nameof(SavePdfAsCommand), nameof(InvoiceFromOfferCommand), nameof(AcceptOfferCommand),
        nameof(RejectOfferCommand), nameof(ResetOfferDecisionCommand))]
    public partial InvoiceRow? Selected { get; set; }

    partial void OnStatusFilterChanged(Option<StatusChoice>? oldValue, Option<StatusChoice>? newValue) =>
        ReloadAfterFilterChange(() => StatusFilter = oldValue, nameof(StatusFilter));
    partial void OnDocumentTypeFilterChanged(Option<DocumentType?>? oldValue, Option<DocumentType?>? newValue) =>
        ReloadAfterFilterChange(() => DocumentTypeFilter = oldValue, nameof(DocumentTypeFilter));
    partial void OnSenderFilterChanged(Option<long?>? oldValue, Option<long?>? newValue) =>
        ReloadAfterFilterChange(() => SenderFilter = oldValue, nameof(SenderFilter));
    partial void OnRecipientFilterChanged(RecipientFilterOption? oldValue, RecipientFilterOption? newValue) =>
        ReloadAfterFilterChange(() => RecipientFilter = oldValue, nameof(RecipientFilter));
    partial void OnSearchChanged(string value) => ReloadAfterFilterChange(null, null);

    /// <summary>
    /// Filter oder Suche geändert. Läuft im Setter einer Bindung, wo WPF Ausnahmen still abfängt – darum hier fangen und
    /// melden. Die Liste behält ihren bisherigen Inhalt (<see cref="LoadInvoices"/> tauscht erst nach dem Lesen), und ein
    /// Auswahlfeld springt auf den bisherigen Wert zurück, damit es zur Liste passt (im laufenden Programm mit offline
    /// genommener Datenbank nachgestellt). Die Suche behält den getippten Text.
    /// </summary>
    /// <param name="revert">Setzt das Auswahlfeld auf den bisherigen Wert (ohne erneutes Laden); <c>null</c> bei der Suche.</param>
    private void ReloadAfterFilterChange(Action? revert, string? property)
    {
        if (_revertingFilter) return;
        try
        {
            LoadInvoices();
        }
        catch (Exception ex) when (DatabaseMessages.IsAccessFailure(ex))
        {
            // erst melden, dann zurücksetzen: Die verzögerte Benachrichtigung liefe sonst noch in der modalen Meldung,
            // also während WPF die Auswahl aktualisiert – und würde übergangen (im laufenden Programm beobachtet)
            _ui.Error(DatabaseMessages.AccessFailed(_services.Settings, ex) +
                      (revert is null
                          ? "\n\nDie Rechnungsliste zeigt noch den Stand vor der Änderung der Suche."
                          : "\n\nDie Rechnungsliste und der Filter zeigen weiter den bisherigen Stand."));
            if (revert is not null)
            {
                _revertingFilter = true;
                try { revert(); }
                finally { _revertingFilter = false; }
                // verzögert, weil WPF eine Änderung während der eigenen Aktualisierung der Auswahl nicht übernimmt
                UiLater.Run(() => OnPropertyChanged(property));
            }
        }
    }

    private bool _revertingFilter;

    /// <summary>
    /// Das Hauptfenster ist wieder aktiv (z. B. nach Outlook oder einem anderen Fenster): Liste neu laden, damit
    /// Änderungen anderer Sitzungen erscheinen – nicht, wenn eben erst geladen wurde. Filter, Suche und Auswahl bleiben.
    /// </summary>
    public void RefreshOnActivation()
    {
        if (_time.GetElapsedTime(_lastLoad) < ActivationPause) return;
        // Auch ein Fehlversuch zählt als Laden: Sonst würde die Fehlermeldung das Fenster erneut aktivieren und
        // sofort den nächsten Versuch auslösen (Endlosschleife bei getrenntem Netzlaufwerk oder SQL Server).
        _lastLoad = _time.GetTimestamp();
        try
        {
            Refresh();
        }
        catch (Exception ex) when (DatabaseMessages.IsAccessFailure(ex))
        {
            // Aktualisieren beim Aktivieren ist nur eine Bequemlichkeit: still übergehen, F5 meldet den Fehler
        }
    }

    [RelayCommand]
    public void Refresh()
    {
        // erst lesen, dann die Auswahlen neu aufbauen: Scheitert eine Abfrage, bleiben Filter und Liste, wie sie waren
        var senders = _services.Senders.List();
        var recipients = _services.Recipients.Search(null, -1)
            .OrderBy(r => r.Address.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.CustomerNumber).ToList();
        var current = SenderFilter?.Value;
        SenderOptions.Clear();
        SenderOptions.Add(new(null, "Alle Firmen"));
        foreach (var s in senders) SenderOptions.Add(new(s.Id, s.ShortName));
        // Während des Neuaufbaus der Auswahlen nicht laden (sonst je geänderter Auswahl eine Abfrage)
        _rebuildingFilters = true;
        try
        {
            SenderFilter = SenderOptions.FirstOrDefault(o => o.Value == current) ?? SenderOptions[0];
            var currentRecipient = RecipientFilter?.Value;
            RecipientOptions.Clear();
            RecipientOptions.Add(RecipientFilterOption.All);
            foreach (var r in recipients) RecipientOptions.Add(RecipientFilterOption.From(r));
            // Gelöschter Empfänger: Filter zurück auf „Alle“
            RecipientFilter = RecipientOptions.FirstOrDefault(o => o.Value == currentRecipient) ?? RecipientOptions[0];
            StatusFilter ??= StatusOptions[0];
            DocumentTypeFilter ??= DocumentTypeOptions[0];
        }
        finally
        {
            _rebuildingFilters = false;
        }
        LoadInvoices();
    }

    private void LoadInvoices()
    {
        if (_rebuildingFilters || StatusFilter is null || SenderFilter is null) return;
        // Firmennamen aus der Filterauswahl (geladen in Refresh, also nach Stammdatenänderungen) – nicht bei jedem
        // Tastendruck der Suche die Datenbank (Netzlaufwerk) abfragen
        var names = SenderOptions.Where(o => o.Value is not null).ToDictionary(o => o.Value!.Value, o => o.Label);
        _lastLoad = _time.GetTimestamp();
        var selectedId = Selected?.Summary.Id;
        // erst lesen, dann tauschen: Scheitert die Abfrage, bleibt die bisherige Liste stehen (nicht leer)
        var lastEdits = _services.Audit.Latest(AuditEntity.Invoice);
        var rows = ListSummaries(limit: 500)
            .Select(s => new InvoiceRow(s, names.GetValueOrDefault(s.SenderId, "?")) { LastEdit = lastEdits.GetValueOrDefault(s.Id) })
            .ToList();
        Invoices.Clear();
        foreach (var row in rows) Invoices.Add(row);
        Selected = Invoices.FirstOrDefault(r => r.Summary.Id == selectedId);
        UpdateSummary();
    }

    /// <summary>Belege zu den eingestellten Filtern und der Suche (<paramref name="limit"/> &lt; 0 = alle, für den Export).</summary>
    private IReadOnlyList<InvoiceSummary> ListSummaries(int limit)
    {
        var status = StatusFilter?.Value ?? StatusOptions[0].Value;
        return _services.Invoices.List(status.Status, SenderFilter?.Value, Search, limit, RecipientFilter?.Value,
            DocumentTypeFilter?.Value, status.Review, status.Offer);
    }

    /// <summary>Ein Filter außer „Alle“ ist eingestellt oder es wird gesucht.</summary>
    private bool IsFiltered =>
        StatusFilter is { } status && status != StatusOptions[0] || DocumentTypeFilter?.Value is not null || SenderFilter?.Value is not null
        || RecipientFilter?.Value is not null || !string.IsNullOrWhiteSpace(Search);

    private void UpdateSummary()
    {
        CountText = Invoices.Count == 1 ? "1 Beleg" : $"{Invoices.Count} Belege";
        OpenSumText = "offen (nicht versendet): " + De.Euro(OpenSum(Invoices));
        IsEmpty = Invoices.Count == 0;
        EmptyText = IsFiltered ? "Keine Belege gefunden." : "Noch keine Belege – mit „Neue Rechnung“ oder „Neues Angebot“ beginnen.";
    }

    /// <summary>
    /// Summe der finalisierten, nicht versendeten Rechnungen. Korrekturen und Stornos (positiv gespeichert) mindern die
    /// Summe, weil sie dem Kunden gutgeschrieben werden. Angebote zählen nicht (keine Forderung).
    /// </summary>
    internal static decimal OpenSum(IEnumerable<InvoiceRow> rows) =>
        rows.Where(r => r.IsFinalized && !r.IsOffer).Sum(r => r.IsCorrection ? -r.Summary.GrossTotal : r.Summary.GrossTotal);

    [RelayCommand]
    private void ClearSearch() => Search = "";

    [RelayCommand]
    private void New() => OpenNew(DocumentType.Invoice);

    /// <summary>Neues Angebot (Maske ohne Leistungsdatum und Fälligkeit, Nummernvorschlag aus dem Angebotskreis).</summary>
    [RelayCommand]
    private void NewOffer() => OpenNew(DocumentType.Offer);

    private void OpenNew(DocumentType type)
    {
        if (_services.Senders.List().Count == 0)
        {
            _ui.Info(NoSenderHint);
            return;
        }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, documentType: type));
        Refresh();
    }

    // Freigabe der Befehle nach der markierten Zeile (siehe InvoiceRow)
    private bool HasSelection => Selected is not null;
    private bool SelectedIsDraft => Selected?.IsDraft == true;
    private bool SelectedHasArchivedPdf => Selected?.HasArchivedPdf == true;
    private bool SelectedCanMarkSent => Selected?.CanMarkSent == true;
    private bool SelectedCanDuplicate => Selected?.CanDuplicate == true;
    private bool SelectedCanCancel => Selected?.CanCancel == true;
    private bool SelectedCanCorrect => Selected?.CanCorrect == true;
    private bool SelectedCanCreateInvoice => Selected?.CanCreateInvoice == true;
    private bool SelectedCanAccept => Selected is { CanDecide: true } s && s.Summary.OfferDecision != OfferDecision.Accepted;
    private bool SelectedCanReject => Selected is { CanDecide: true } s && s.Summary.OfferDecision != OfferDecision.Rejected;
    private bool SelectedCanResetDecision => Selected is { CanDecide: true } s && s.Summary.OfferDecision != OfferDecision.None;

    /// <summary>Entwurf bearbeiten bzw. PDF einer finalisierten Rechnung öffnen.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        if (Selected is null) return;
        if (Selected.HasArchivedPdf) { OpenPdf(); return; }
        // Die Liste kann veraltet sein (Mehrbenutzerbetrieb): Stand der Datenbank zählt
        var invoice = _services.Invoices.Get(Selected.Summary.Id);
        if (invoice is null) { ReportDeleted(Selected); return; }
        if (invoice.Status != InvoiceStatus.Draft)
        {
            _ui.Info($"Der Entwurf {Selected.Number} wurde inzwischen in einer anderen Sitzung finalisiert und kann nicht mehr " +
                     "bearbeitet werden. Die abgelegte PDF wird geöffnet.");
            Refresh(); // markiert dieselbe Rechnung, jetzt als finalisiert
            if (Selected?.HasArchivedPdf == true) OpenPdf();
            return;
        }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, invoice));
        Refresh();
    }

    /// <summary>Der markierte Beleg existiert nicht mehr (in einer anderen Sitzung gelöscht): Hinweis, Liste neu laden.</summary>
    private void ReportDeleted(InvoiceRow row)
    {
        _ui.Info($"{(row.IsDraft ? "Der Entwurf" : row.IsOffer ? "Das Angebot" : "Die Rechnung")} {row.Number} existiert nicht mehr " +
                 "(in einer anderen Sitzung gelöscht). Die Liste wird aktualisiert.");
        Refresh();
    }

    // ------------------------------------------------------------------ Angebote

    /// <summary>
    /// Neuer Rechnungsentwurf aus dem markierten (erstellten oder versendeten) Angebot. Gibt es schon Rechnungen daraus
    /// oder ist das Angebot abgelehnt, wird nachgefragt.
    /// </summary>
    [RelayCommand(CanExecute = nameof(SelectedCanCreateInvoice))]
    private void InvoiceFromOffer()
    {
        if (Selected is not { } row) return;
        var offer = _services.Invoices.Get(row.Summary.Id);
        if (offer is null) { ReportDeleted(row); return; }
        var earlier = _services.Invoices.InvoicesFromOffer(offer.Id);
        var questions = new List<string>();
        if (earlier.Count > 0)
            questions.Add($"Aus Angebot {row.Number} wurde bereits {(earlier.Count == 1 ? "eine Rechnung" : $"{earlier.Count} Rechnungen")} angelegt: " +
                          string.Join(", ", earlier.Select(i => i.Status == InvoiceStatus.Draft ? $"{i.Number ?? "ohne Nummer"} (Entwurf)" : i.Number)) + ".");
        if (offer.OfferDecision == OfferDecision.Rejected)
            questions.Add($"Angebot {row.Number} ist als abgelehnt markiert.");
        if (questions.Count > 0 && !_ui.Confirm(string.Join("\n\n", questions) + "\n\nTrotzdem eine weitere Rechnung aus dem Angebot anlegen?"))
            return;
        long id;
        try { id = _services.Invoices.CreateInvoiceFromOffer(offer.Id, DateOnly.FromDateTime(DateTime.Today)); }
        catch (KeyNotFoundException) { ReportDeleted(row); return; }
        catch (InvalidOperationException ex) { _ui.Error(ex.Message); Refresh(); return; }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(SelectedCanAccept))]
    private void AcceptOffer() => SetOfferDecision(OfferDecision.Accepted);

    [RelayCommand(CanExecute = nameof(SelectedCanReject))]
    private void RejectOffer() => SetOfferDecision(OfferDecision.Rejected);

    [RelayCommand(CanExecute = nameof(SelectedCanResetDecision))]
    private void ResetOfferDecision() => SetOfferDecision(OfferDecision.None);

    /// <summary>Entscheidung des Kunden am markierten Angebot festhalten (jederzeit änderbar, im Protokoll vermerkt).</summary>
    private void SetOfferDecision(OfferDecision decision)
    {
        if (Selected is not { } row) return;
        try { _services.Invoices.SetOfferDecision(row.Summary.Id, decision); }
        catch (RecordDeletedException) { ReportDeleted(row); return; }
        catch (InvalidOperationException ex) { _ui.Error(ex.Message); }
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(SelectedCanDuplicate))]
    private void Duplicate()
    {
        if (Selected is null) return;
        long id;
        try { id = _services.Invoices.Duplicate(Selected.Summary.Id, DateOnly.FromDateTime(DateTime.Today)); }
        catch (KeyNotFoundException) { ReportDeleted(Selected); return; }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(SelectedCanCancel))]
    private void Cancel()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Rechnung {Selected.Number} vollständig stornieren?\n\n" +
                         "Es wird ein Entwurf einer Stornorechnung mit allen Positionen angelegt. Die Positionen können nicht geändert werden; " +
                         "die Stornorechnung erhält eine eigene Nummer und wird wie eine Rechnung finalisiert.")) return;
        OpenNewCorrection(cancellation: true);
    }

    [RelayCommand(CanExecute = nameof(SelectedCanCorrect))]
    private void Correction()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Rechnungskorrektur zu Rechnung {Selected.Number} anlegen?\n\n" +
                         "Die Positionen werden übernommen und auf die zu erstattenden Mengen bzw. Beträge angepasst. " +
                         "Höchstens der noch nicht korrigierte Betrag kann erstattet werden.")) return;
        OpenNewCorrection(cancellation: false);
    }

    private void OpenNewCorrection(bool cancellation)
    {
        long id;
        try { id = _services.Invoices.CreateCorrection(Selected!.Summary.Id, DateOnly.FromDateTime(DateTime.Today), cancellation); }
        catch (InvalidOperationException ex) { _ui.Error(ex.Message); Refresh(); return; }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    /// <summary>Korrektur zu einer Rechnung, die nicht mit diesem Programm erstellt wurde (Altsystem).</summary>
    [RelayCommand]
    private void ExternalCorrection()
    {
        var senders = _services.Senders.List();
        if (senders.Count == 0) { _ui.Info(NoSenderHint); return; }
        if (!_ui.Confirm("Korrektur zu einer Rechnung aus dem Altsystem anlegen?\n\n" +
                         "Nummer und Datum der Ursprungsrechnung sowie die Positionen werden von Hand eingetragen. " +
                         "Für Rechnungen aus diesem Programm bitte „Stornieren“ bzw. „Rechnungskorrektur“ verwenden – " +
                         "nur dann wird der Betrag gegen die Ursprungsrechnung geprüft.")) return;
        var sender = senders.FirstOrDefault(s => s.Id == SenderFilter?.Value) ?? senders[0];
        var id = _services.Invoices.CreateExternalCorrection(sender.Id, DateOnly.FromDateTime(DateTime.Today), sender.PriceMode);
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    /// <summary>
    /// Als versendet markieren – mit Versanddatum (Vorschlag heute; zulässig vom Tag der Finalisierung bis heute),
    /// falls der Versand schon früher war und nur das Markieren vergessen wurde.
    /// </summary>
    [RelayCommand(CanExecute = nameof(SelectedCanMarkSent))]
    private void MarkSent()
    {
        if (Selected is not { } row) return;
        var invoice = _services.Invoices.Get(row.Summary.Id);
        if (invoice is null) { ReportDeleted(row); return; }
        if (invoice.Status == InvoiceStatus.Sent) { ReportAlreadySent(row); return; }
        if (invoice.FinalizedAt is not { } finalizedAt) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = DateOnly.FromDateTime(finalizedAt.LocalDateTime);
        var date = _ui.AskDate("Als versendet markieren",
            $"{Selected.Label} als versendet markieren. Wann wurde {(Selected.IsOffer ? "es" : "sie")} verschickt?", today, first, today);
        if (date is null) return;
        if (date < first || date > today)
        {
            _ui.Error($"Das Versanddatum muss zwischen {De.Date(first)} ({(Selected.IsOffer ? "Erstellung" : "Finalisierung")}) und {De.Date(today)} liegen.");
            return;
        }
        // Während der Rückfrage kann eine andere Sitzung schon markiert haben (MarkSent prüft den Status)
        try { _services.Invoices.MarkSent(row.Summary.Id, SentAt(date.Value, today, finalizedAt)); }
        catch (InvalidOperationException) { ReportAlreadySent(row); return; }
        Refresh();
    }

    /// <summary>Inzwischen in einer anderen Sitzung als versendet markiert: Hinweis, Liste neu laden.</summary>
    private void ReportAlreadySent(InvoiceRow row)
    {
        _ui.Info($"{row.Label} wurde inzwischen in einer anderen Sitzung als versendet markiert. Die Liste wird aktualisiert.");
        Refresh();
    }

    /// <summary>Heute: jetzt; früherer Tag: 12 Uhr, aber nie vor der Finalisierung.</summary>
    internal static DateTimeOffset SentAt(DateOnly date, DateOnly today, DateTimeOffset finalizedAt)
    {
        if (date == today) return DateTimeOffset.Now;
        var noon = new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(new TimeOnly(12, 0))));
        return noon < finalizedAt ? finalizedAt : noon;
    }

    /// <summary>Druckt das PDF – nur, wenn es unverändert ist (SHA-256).</summary>
    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void Print()
    {
        if (SelectedInvoice() is { } invoice) Pdf.Print(invoice);
    }

    [RelayCommand(CanExecute = nameof(SelectedIsDraft))]
    private void DeleteDraft()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Entwurf {Selected.Number} an {Selected.Recipient} wirklich löschen?")) return;
        try { _services.Invoices.DeleteDraft(Selected.Summary.Id); }
        catch (RecordDeletedException) { } // schon in einer anderen Sitzung gelöscht – Ziel erreicht
        catch (InvoiceLockedException)
        {
            _ui.Info($"Der Entwurf {Selected.Number} wurde inzwischen in einer anderen Sitzung finalisiert und wird nicht gelöscht.");
        }
        Refresh();
    }

    /// <summary>Öffnet das PDF (aus der Datenbank bzw. der Ablage) – nur, wenn es unverändert ist.</summary>
    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void OpenPdf()
    {
        if (SelectedInvoice() is { } invoice) Pdf.Open(invoice);
    }

    /// <summary>Zeigt die Datei im Explorer, z. B. zum Ziehen in eine E-Mail (bei „nur Datenbank“ eine temporäre Kopie).</summary>
    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void ShowPdfInExplorer()
    {
        if (SelectedInvoice() is { } invoice) Pdf.ShowInExplorer(invoice);
    }

    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void SavePdfAs()
    {
        if (SelectedInvoice() is { } invoice) Pdf.SaveAs(invoice);
    }

    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void Verify()
    {
        if (SelectedInvoice() is { } invoice) Pdf.Verify(invoice);
    }

    private InvoicePdfActions Pdf => new(_services, _ui);

    /// <summary>Rechnung der markierten Zeile; <c>null</c> (nach Hinweis), wenn sie inzwischen gelöscht wurde.</summary>
    private Invoice? SelectedInvoice()
    {
        if (Selected is null) return null;
        if (_services.Invoices.Get(Selected.Summary.Id) is { } invoice) return invoice;
        ReportDeleted(Selected);
        return null;
    }

    [RelayCommand]
    private void OpenArchive()
    {
        var archive = _services.Settings.EffectiveArchiveDirectory;
        if (archive.Length == 0)
        {
            _ui.Info("Es ist keine Ablage eingestellt – die Rechnungs-PDFs liegen nur in der Datenbank. Zum Versenden: Rechnung " +
                     "markieren und „Im Explorer zeigen“ oder „PDF speichern unter…“ wählen.");
            return;
        }
        Directory.CreateDirectory(archive);
        _ui.OpenFolder(archive);
    }

    // ------------------------------------------------------------------ PDF-Ablage (SQL Server)

    /// <summary>Die PDF-Ablage ist wählbar (SQL Server; Menüpunkt nur dann sichtbar).</summary>
    public bool CanChoosePdfStorage => _services.PdfStorage.IsSelectable && !IsDemo;

    /// <summary>
    /// PDF-Ablage für alle Benutzer wählen: Datenbank und Datei oder nur Datenbank. Geschützt mit der Admin-PIN, wirksam
    /// ab dem nächsten Finalisieren (auch in anderen Sitzungen).
    /// </summary>
    [RelayCommand]
    private void EditPdfStorage()
    {
        if (!CanChoosePdfStorage) return;
        if (!_services.AdminLock.IsUnlocked)
        {
            var pin = _ui.AskPin("PDF-Ablage", "Die PDF-Ablage gilt für alle Benutzer. Bitte die Admin-PIN eingeben.");
            if (pin is null) return;
            if (!_services.AdminLock.TryUnlock(pin)) { _ui.Error("Die PIN ist falsch."); return; }
        }
        var current = _services.PdfStorage.Mode;
        var choice = _ui.Choose("PDF-Ablage (alle Benutzer)",
            $"Wo sollen die PDFs finalisierter Rechnungen gespeichert werden? Derzeit: {PdfStorage.Describe(current)}.\n\n" +
            "• Datenbank und Datei: zusätzlich als Datei in der Ablage, z. B. zum Anhängen an E-Mails (empfohlen).\n" +
            "• Nur Datenbank: keine Dateien; zum Versenden „Im Explorer zeigen“ oder „PDF speichern unter…“.\n\n" +
            "Die Einstellung gilt für alle Benutzer ab dem nächsten Finalisieren. Bereits finalisierte Rechnungen bleiben, " +
            "wie sie sind.",
            "Datenbank und Datei", "Nur Datenbank", "Abbrechen");
        var mode = choice switch { 0 => PdfStorageMode.DatabaseAndFile, 1 => PdfStorageMode.DatabaseOnly, _ => (PdfStorageMode?)null };
        if (mode is not { } selected || selected == current) return;
        if (selected == PdfStorageMode.DatabaseAndFile && _services.Settings.EffectiveArchiveDirectory.Length == 0)
            _ui.Info("Hinweis: In Ihren Einstellungen ist keine Ablage eingetragen. Ohne Ablage kann nicht finalisiert werden – " +
                     "bitte unter „Datei → Datenbank und Speicherorte“ eine Ablage angeben (für alle Benutzer derselbe Ordner).");
        _services.PdfStorage.Set(selected);
        _ui.Info($"Die PDFs werden ab jetzt {PdfStorage.Describe(selected)} gespeichert.");
    }
    internal const string NoSenderHint = "Bitte zuerst unter „Stammdaten → Absendefirmen…“ mindestens eine Firma anlegen.";

    // ------------------------------------------------------------------ Stammdaten

    /// <summary>Absendefirmen in einem eigenen Fenster; danach Liste und Firmenfilter neu laden.</summary>
    [RelayCommand]
    private void ShowSenders()
    {
        _ui.ShowSenders(new SendersViewModel(_services, _ui));
        Refresh();
    }

    [RelayCommand]
    private void ShowRecipients()
    {
        _ui.ShowRecipients(new RecipientsViewModel(_services, _ui));
        Refresh();
    }

    /// <summary>Admin-PIN festlegen, ändern oder entfernen.</summary>
    [RelayCommand]
    private void EditAdminPin() => new AdminPinFlow(_services.AdminLock, _ui).Run();

    // ------------------------------------------------------------------ Datenbank und Speicherorte

    /// <summary>
    /// Datenbank und Speicherorte ändern; gespeichert wird pro Benutzer, wirksam nach einem Neustart. Im Demo-Modus
    /// gesperrt.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEditSettings))]
    private void EditSettings()
    {
        var result = _ui.EditSettings(_services.Settings);
        if (result is null) return;
        if (result == _services.Settings) { _ui.Info("Die Einstellungen wurden nicht geändert."); return; }
        try
        {
            _settingsStore.Save(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Einstellungen konnten nicht gespeichert werden:\n{_settingsStore.UserFile}\n\n{ex.Message}");
            return;
        }
        var message = $"Die Einstellungen wurden gespeichert. Sie gelten nach einem Neustart von {AppInfo.Name}.";
        if (_settingsStore.FindOverride() is { } file)
            message += $"\n\nAchtung: Die Vorgabe in\n{file}\nhat Vorrang vor den eigenen Einstellungen. Solange diese Datei " +
                       "vorhanden ist, bleiben die bisherigen Einstellungen wirksam – bitte die Datei ändern lassen (Administrator).";
        _ui.Info(message);
    }

    // ------------------------------------------------------------------ Hilfe

    [RelayCommand]
    private void OpenManual() => OpenHelp(AppInfo.ManualFile);

    [RelayCommand]
    private void OpenSetupGuide() => OpenHelp(AppInfo.SetupGuideFile);

    private void OpenHelp(string file)
    {
        var path = Path.Combine(HelpDirectory, file);
        if (!File.Exists(path))
        {
            _ui.Info($"Die Anleitung wurde nicht gefunden:\n{path}\n\nSie wird mit dem Installationsprogramm installiert.");
            return;
        }
        try { _ui.OpenFile(path); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _ui.Error($"Die Anleitung konnte nicht geöffnet werden ({ex.Message}).\n{path}");
        }
    }

    [RelayCommand]
    private void About() => _ui.ShowAbout(new AboutViewModel(_services.Settings));

    /// <summary>Fenster „Protokoll“: gesamtes Bearbeitungsprotokoll (lesend, für alle Benutzer).</summary>
    [RelayCommand]
    private void ShowAuditLog() => _ui.ShowAuditLog(new AuditLogViewModel(_services, _ui));

    /// <summary>Die Spalten der Liste wurden im Dialog geändert: das Fenster wendet <see cref="UiPreferences.ListColumns"/> neu an.</summary>
    public event EventHandler? ColumnsChanged;

    /// <summary>Dialog „Spalten auswählen“; das Ergebnis gilt für diesen Benutzer an jedem Arbeitsplatz.</summary>
    [RelayCommand]
    private void ChooseColumns()
    {
        var dialog = new ColumnsViewModel(Preferences.ListColumns);
        if (!_ui.ChooseColumns(dialog)) return;
        Preferences.ListColumns = dialog.Result;
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
    }
}
