using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>Hauptfenster: Rechnungsliste mit Filter und Befehlen zur markierten Rechnung, Stammdaten, Einstellungen.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    /// <param name="time">Uhr für die Pause zwischen zwei Aktualisierungen (Tests); Standard: Systemuhr.</param>
    public MainViewModel(AppServices services, IUiService ui, SettingsStore? settingsStore = null, TimeProvider? time = null)
    {
        _services = services;
        _ui = ui;
        _settingsStore = settingsStore ?? new SettingsStore();
        _time = time ?? TimeProvider.System;
        Refresh();
    }

    private readonly TimeProvider _time;
    private long _lastLoad;

    /// <summary>
    /// Mindestabstand zum letzten Laden, bevor <see cref="RefreshOnActivation"/> erneut lädt (kein doppeltes Laden,
    /// z. B. nach dem Schließen der Rechnungsmaske, die selbst aktualisiert).
    /// </summary>
    public static readonly TimeSpan ActivationPause = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _settingsStore;

    /// <summary>Ordner der PDF-Anleitungen (für Tests änderbar).</summary>
    internal string HelpDirectory { get; set; } = AppInfo.HelpDirectory;

    public string Location => _services.Settings.DatabaseKind == DatabaseKind.SqlServer
        ? $"Datenbank: {_services.Settings.DatabaseDisplay}   ·   Ablage: {_services.Settings.EffectiveArchiveDirectory}"
        : $"Daten: {_services.Settings.DataDirectory}   ·   Ablage: {_services.Settings.EffectiveArchiveDirectory}";

    public string VersionText => AppInfo.Title;

    /// <summary>Demo-Modus (temporäre Beispieldaten): Hinweisband im Hauptfenster, „Speicherorte“ gesperrt.</summary>
    public bool IsDemo => _services.Settings.IsDemo;
    private bool CanEditSettings() => !IsDemo;

    public const string DemoBanner =
        "DEMO-MODUS – fiktive Beispieldaten. Alle Änderungen werden beim Beenden verworfen; erzeugte PDFs tragen das Wasserzeichen „DEMO“.";

    public IReadOnlyList<Option<InvoiceStatus?>> StatusOptions { get; } =
    [
        new(null, "Alle"), new(InvoiceStatus.Draft, "Entwürfe"), new(InvoiceStatus.Finalized, "Finalisiert (nicht versendet)"),
        new(InvoiceStatus.Sent, "Versendet"),
    ];

    public ObservableCollection<Option<long?>> SenderOptions { get; } = [];
    public ObservableCollection<InvoiceRow> Invoices { get; } = [];

    [ObservableProperty] public partial Option<InvoiceStatus?>? StatusFilter { get; set; }
    [ObservableProperty] public partial Option<long?>? SenderFilter { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    public partial string Search { get; set; } = "";

    public bool HasSearch => Search.Length > 0;

    /// <summary>Anzahl der angezeigten Rechnungen.</summary>
    [ObservableProperty] public partial string CountText { get; private set; } = "";

    /// <summary>Summe der finalisierten, noch nicht versendeten Belege der Liste (Korrekturen abgezogen).</summary>
    [ObservableProperty] public partial string OpenSumText { get; private set; } = "";

    /// <summary>Die Liste ist leer (Hinweis statt leerer Tabelle).</summary>
    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    [ObservableProperty] public partial string EmptyText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(DuplicateCommand), nameof(CorrectionCommand), nameof(CancelCommand),
        nameof(MarkSentCommand), nameof(DeleteDraftCommand), nameof(OpenPdfCommand), nameof(VerifyCommand), nameof(PrintCommand))]
    public partial InvoiceRow? Selected { get; set; }

    partial void OnStatusFilterChanged(Option<InvoiceStatus?>? value) => LoadInvoices();
    partial void OnSenderFilterChanged(Option<long?>? value) => LoadInvoices();
    partial void OnSearchChanged(string value) => LoadInvoices();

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
        catch (Exception ex) when (ex is System.Data.Common.DbException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            // Aktualisieren beim Aktivieren ist nur eine Bequemlichkeit: still übergehen, F5 meldet den Fehler
        }
    }

    [RelayCommand]
    public void Refresh()
    {
        var senders = _services.Senders.List();
        var current = SenderFilter?.Value;
        SenderOptions.Clear();
        SenderOptions.Add(new(null, "Alle Firmen"));
        foreach (var s in senders) SenderOptions.Add(new(s.Id, s.ShortName));
        SenderFilter = SenderOptions.FirstOrDefault(o => o.Value == current) ?? SenderOptions[0];
        StatusFilter ??= StatusOptions[0];
        LoadInvoices();
    }

    private void LoadInvoices()
    {
        if (StatusFilter is null || SenderFilter is null) return;
        // Firmennamen aus der Filterauswahl (geladen in Refresh, also nach Stammdatenänderungen) – nicht bei jedem
        // Tastendruck der Suche die Datenbank (Netzlaufwerk) abfragen
        var names = SenderOptions.Where(o => o.Value is not null).ToDictionary(o => o.Value!.Value, o => o.Label);
        _lastLoad = _time.GetTimestamp();
        var selectedId = Selected?.Summary.Id;
        Invoices.Clear();
        foreach (var s in _services.Invoices.List(StatusFilter.Value, SenderFilter.Value, Search))
            Invoices.Add(new InvoiceRow(s, names.GetValueOrDefault(s.SenderId, "?")));
        Selected = Invoices.FirstOrDefault(r => r.Summary.Id == selectedId);
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        CountText = Invoices.Count == 1 ? "1 Rechnung" : $"{Invoices.Count} Rechnungen";
        OpenSumText = "offen (nicht versendet): " + De.Euro(OpenSum(Invoices));
        IsEmpty = Invoices.Count == 0;
        var filtered = StatusFilter?.Value is not null || SenderFilter?.Value is not null || !string.IsNullOrWhiteSpace(Search);
        EmptyText = filtered ? "Keine Rechnungen gefunden." : "Noch keine Rechnungen – mit „Neue Rechnung“ beginnen.";
    }

    /// <summary>
    /// Summe der finalisierten, nicht versendeten Belege. Korrekturen und Stornos (positiv gespeichert) mindern die
    /// Summe, weil sie dem Kunden gutgeschrieben werden.
    /// </summary>
    internal static decimal OpenSum(IEnumerable<InvoiceRow> rows) =>
        rows.Where(r => r.IsFinalized).Sum(r => r.IsCorrection ? -r.Summary.GrossTotal : r.Summary.GrossTotal);

    [RelayCommand]
    private void ClearSearch() => Search = "";

    [RelayCommand]
    private void New()
    {
        if (_services.Senders.List().Count == 0)
        {
            _ui.Info(NoSenderHint);
            return;
        }
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui));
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

    /// <summary>Die markierte Rechnung gibt es nicht mehr (in einer anderen Sitzung gelöscht): Hinweis, Liste neu laden.</summary>
    private void ReportDeleted(InvoiceRow row)
    {
        _ui.Info($"{(row.IsDraft ? "Der Entwurf" : "Die Rechnung")} {row.Number} existiert nicht mehr (in einer anderen Sitzung gelöscht). " +
                 "Die Liste wird aktualisiert.");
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
        if (Selected is null) return;
        var invoice = _services.Invoices.Get(Selected.Summary.Id);
        if (invoice?.FinalizedAt is not { } finalizedAt) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = DateOnly.FromDateTime(finalizedAt.LocalDateTime);
        var date = _ui.AskDate("Als versendet markieren",
            $"Rechnung {Selected.Number} als versendet markieren. Wann wurde sie verschickt?", today, first, today);
        if (date is null) return;
        if (date < first || date > today)
        {
            _ui.Error($"Das Versanddatum muss zwischen {De.Date(first)} (Finalisierung) und {De.Date(today)} liegen.");
            return;
        }
        _services.Invoices.MarkSent(Selected.Summary.Id, SentAt(date.Value, today, finalizedAt));
        Refresh();
    }

    /// <summary>Heute: jetzt; früherer Tag: 12 Uhr, aber nie vor der Finalisierung.</summary>
    internal static DateTimeOffset SentAt(DateOnly date, DateOnly today, DateTimeOffset finalizedAt)
    {
        if (date == today) return DateTimeOffset.Now;
        var noon = new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(new TimeOnly(12, 0))));
        return noon < finalizedAt ? finalizedAt : noon;
    }

    /// <summary>Druckt die abgelegte PDF – nur, wenn sie unverändert ist (SHA-256).</summary>
    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void Print()
    {
        if (Selected is null) return;
        var (invoice, path) = SelectedArchive(Selected);
        if (path is null || !File.Exists(path) || !_services.Workflow.VerifyArchive(invoice.Id))
        {
            _ui.Error($"Rechnung {Selected.Number}: Die abgelegte Datei fehlt oder wurde verändert – sie wird nicht gedruckt.");
            return;
        }
        _ui.ShowPrint(path, $"Drucken – {CorrectionTexts.Title(invoice.Kind, invoice.IsCancellation)} {invoice.Number}");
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

    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void OpenPdf()
    {
        if (Selected is null) return;
        var (_, path) = SelectedArchive(Selected);
        if (path is null) { _ui.Error("Der gespeicherte Ablagepfad ist ungültig (liegt nicht in der Ablage oder ist keine PDF-Datei)."); return; }
        if (!File.Exists(path)) { _ui.Error($"Die abgelegte Datei wurde nicht gefunden:\n{path}"); return; }
        _ui.OpenFile(path);
    }

    /// <summary>Rechnung zur Zeile und Pfad ihrer abgelegten PDF (<c>null</c>: Ablagepfad ungültig).</summary>
    private (Invoice Invoice, string? Path) SelectedArchive(InvoiceRow row)
    {
        var invoice = _services.Invoices.Get(row.Summary.Id)!;
        return (invoice, _services.Workflow.ResolveArchivePath(invoice));
    }

    [RelayCommand(CanExecute = nameof(SelectedHasArchivedPdf))]
    private void Verify()
    {
        if (Selected is null) return;
        if (_services.Workflow.VerifyArchive(Selected.Summary.Id))
            _ui.Info($"Rechnung {Selected.Number}: Die abgelegte Datei ist unverändert (SHA-256 stimmt überein).");
        else
            _ui.Error($"Rechnung {Selected.Number}: Die abgelegte Datei fehlt oder wurde verändert!");
    }

    [RelayCommand]
    private void OpenArchive()
    {
        Directory.CreateDirectory(_services.Settings.EffectiveArchiveDirectory);
        _ui.OpenFolder(_services.Settings.EffectiveArchiveDirectory);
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
}
