using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Core.Calculation;
using Ferdinand.Output.Lists;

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
    public bool IsFinalized => Summary.Status == InvoiceStatus.Finalized;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    public MainViewModel(AppServices services, IUiService ui, SettingsStore? settingsStore = null)
    {
        _services = services;
        _ui = ui;
        _settingsStore = settingsStore ?? new SettingsStore();
        Refresh();
    }

    private readonly SettingsStore _settingsStore;

    /// <summary>Ordner der PDF-Anleitungen (für Tests änderbar).</summary>
    internal string HelpDirectory { get; set; } = AppInfo.HelpDirectory;

    public string Location => $"Daten: {_services.Settings.DataDirectory}   ·   Ablage: {_services.Settings.EffectiveArchiveDirectory}";

    public string VersionText => AppInfo.Title;

    /// <summary>Demo-Modus: Hinweisband im Hauptfenster, „Speicherorte“ gesperrt (Plan Abschnitt 25).</summary>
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

    private bool HasSelection => Selected is not null;
    private bool SelectedIsDraft => Selected?.IsDraft == true;
    private bool SelectedIsFinal => Selected is { IsDraft: false };

    /// <summary>Entwurf bearbeiten bzw. PDF einer finalisierten Rechnung öffnen.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        if (Selected is null) return;
        if (!Selected.IsDraft) { OpenPdf(); return; }
        var invoice = _services.Invoices.Get(Selected.Summary.Id)!;
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, invoice));
        Refresh();
    }

    private bool CanDuplicate => Selected is { IsCorrection: false };
    private bool CanCancelSelected => Selected?.CanCancel == true;
    private bool CanCorrectSelected => Selected?.CanCorrect == true;

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate()
    {
        if (Selected is null) return;
        var id = _services.Invoices.Duplicate(Selected.Summary.Id, DateOnly.FromDateTime(DateTime.Today));
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanCancelSelected))]
    private void Cancel()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Rechnung {Selected.Number} vollständig stornieren?\n\n" +
                         "Es wird ein Entwurf einer Stornorechnung mit allen Positionen angelegt. Die Positionen können nicht geändert werden; " +
                         "die Stornorechnung erhält eine eigene Nummer und wird wie eine Rechnung finalisiert.")) return;
        OpenNewCorrection(cancellation: true);
    }

    [RelayCommand(CanExecute = nameof(CanCorrectSelected))]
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
    [RelayCommand(CanExecute = nameof(IsFinalizedSelected))]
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
    [RelayCommand(CanExecute = nameof(SelectedIsFinal))]
    private void Print()
    {
        if (Selected is null) return;
        var invoice = _services.Invoices.Get(Selected.Summary.Id)!;
        var path = _services.Workflow.ResolveArchivePath(invoice);
        if (path is null || !File.Exists(path) || !_services.Workflow.VerifyArchive(invoice.Id))
        {
            _ui.Error($"Rechnung {Selected.Number}: Die abgelegte Datei fehlt oder wurde verändert – sie wird nicht gedruckt.");
            return;
        }
        _ui.ShowPrint(path, $"Drucken – {CorrectionTexts.Title(invoice.Kind, invoice.IsCancellation)} {invoice.Number}");
    }

    private bool IsFinalizedSelected => Selected?.IsFinalized == true;

    [RelayCommand(CanExecute = nameof(SelectedIsDraft))]
    private void DeleteDraft()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Entwurf {Selected.Number} an {Selected.Recipient} wirklich löschen?")) return;
        _services.Invoices.DeleteDraft(Selected.Summary.Id);
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(SelectedIsFinal))]
    private void OpenPdf()
    {
        if (Selected is null) return;
        var invoice = _services.Invoices.Get(Selected.Summary.Id)!;
        var path = _services.Workflow.ResolveArchivePath(invoice);
        if (path is null) { _ui.Error("Der gespeicherte Ablagepfad ist ungültig (liegt nicht in der Ablage oder ist keine PDF-Datei)."); return; }
        if (!File.Exists(path)) { _ui.Error($"Die abgelegte Datei wurde nicht gefunden:\n{path}"); return; }
        _ui.OpenFile(path);
    }

    [RelayCommand(CanExecute = nameof(SelectedIsFinal))]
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

    // ------------------------------------------------------------------ Rechnungsliste exportieren und drucken

    /// <summary>
    /// Alle Rechnungen zu Status, Firma und Suche (ohne die Begrenzung der Anzeige), sortiert wie die Liste. Beträge
    /// mit Vorzeichen: Korrekturen und Stornos negativ; Netto und USt aus den gespeicherten Positionen.
    /// </summary>
    internal IReadOnlyList<InvoiceListEntry> ListEntries()
    {
        var names = _services.Senders.List().ToDictionary(s => s.Id, s => s.ShortName);
        var rows = _services.Invoices.List(StatusFilter?.Value, SenderFilter?.Value, Search, limit: -1)
            .Select(s => new InvoiceRow(s, names.GetValueOrDefault(s.SenderId, "?")))
            .ToList();
        // alle Rechnungen mit Positionen in einem Durchgang laden (nicht je Zeile)
        var invoices = _services.Invoices.GetMany(rows.Select(r => r.Summary.Id));
        return SortLikeView(rows).Select(r =>
        {
            var sign = r.IsCorrection ? -1m : 1m;
            var calc = invoices.TryGetValue(r.Summary.Id, out var invoice)
                ? InvoiceCalculator.Calculate(invoice)
                : InvoiceCalculator.Calculate([]);
            return new InvoiceListEntry(r.Number, r.Kind, r.Summary.InvoiceDate, r.SenderName, r.Summary.CustomerNumber, r.Recipient,
                sign * calc.NetTotal, sign * calc.TaxTotal, sign * r.Summary.GrossTotal, r.StatusText, r.CorrectionText,
                r.Summary.SentAt is { } sent ? DateOnly.FromDateTime(sent.LocalDateTime) : null);
        }).ToList();
    }

    /// <summary>Sortierung der Listenansicht (Klick auf Spaltenköpfe) auf alle Zeilen anwenden.</summary>
    private IEnumerable<InvoiceRow> SortLikeView(List<InvoiceRow> rows)
    {
        var sorts = CollectionViewSource.GetDefaultView(Invoices)?.SortDescriptions;
        if (sorts is null || sorts.Count == 0) return rows;
        IOrderedEnumerable<InvoiceRow>? ordered = null;
        foreach (var sort in sorts)
        {
            object? Key(InvoiceRow row) => sort.PropertyName.Split('.').Aggregate((object?)row,
                (value, name) => value?.GetType().GetProperty(name)?.GetValue(value));
            var descending = sort.Direction == ListSortDirection.Descending;
            ordered = ordered is null
                ? descending ? rows.OrderByDescending(Key, Comparer<object?>.Default) : rows.OrderBy(Key, Comparer<object?>.Default)
                : descending ? ordered.ThenByDescending(Key, Comparer<object?>.Default) : ordered.ThenBy(Key, Comparer<object?>.Default);
        }
        return ordered ?? (IEnumerable<InvoiceRow>)rows;
    }

    /// <summary>Kopfangaben: Titel und eingestellter Filter.</summary>
    internal InvoiceListInfo ListInfo()
    {
        var parts = new List<string>();
        if (StatusFilter?.Value is not null) parts.Add("Status: " + StatusFilter.Label);
        if (SenderFilter?.Value is not null) parts.Add("Firma: " + SenderFilter.Label);
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"Suche: „{Search.Trim()}“");
        return new InvoiceListInfo("Rechnungsliste", parts.Count == 0 ? "Alle Rechnungen" : string.Join(" · ", parts), DateTime.Now, IsDemo);
    }

    private string DefaultListFileName(string extension) => $"Rechnungsliste_{DateTime.Today:yyyy-MM-dd}.{extension}";

    [RelayCommand]
    private void ExportListExcel() =>
        SaveList("Rechnungsliste als Excel exportieren", "Excel-Arbeitsmappe (*.xlsx)|*.xlsx", "xlsx",
            () => InvoiceListExcel.Create(ListEntries(), ListInfo()));

    [RelayCommand]
    private void ExportListPdf() =>
        SaveList("Rechnungsliste als PDF speichern", "PDF-Dateien (*.pdf)|*.pdf", "pdf",
            () => InvoiceListPdf.Create(ListEntries(), ListInfo()));

    private void SaveList(string title, string filter, string extension, Func<byte[]> create)
    {
        var path = _ui.PickSaveFile(title, filter, DefaultListFileName(extension));
        if (path is null) return;
        try
        {
            File.WriteAllBytes(path, create());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Datei konnte nicht gespeichert werden (ist sie noch geöffnet?):\n{path}\n\n{ex.Message}");
            return;
        }
        if (_ui.Confirm($"Gespeichert:\n{path}\n\nDatei jetzt öffnen?"))
        {
            try { _ui.OpenFile(path); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _ui.Error($"Die Datei konnte nicht geöffnet werden: {ex.Message}"); }
        }
    }

    /// <summary>Rechnungsliste als PDF im Druckfenster (Windows-Druckdialog); die Datei wird danach gelöscht.</summary>
    [RelayCommand]
    private void PrintList()
    {
        var path = PreviewFiles.NewPath();
        File.WriteAllBytes(path, InvoiceListPdf.Create(ListEntries(), ListInfo()));
        try { _ui.ShowPrint(path, "Drucken – Rechnungsliste"); }
        // reines Aufräumen der temporären Datei: Fehler still, Reste entfernt das Aufräumen beim nächsten Start
        finally { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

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

    internal const string PinResetHint =
        "Bei vergessener PIN: im Datenordner eine leere Datei „pin-reset“ anlegen und Ferdinand neu starten – die PIN wird dann entfernt.";

    /// <summary>
    /// Admin-PIN festlegen, ändern oder entfernen (Sperre für Firmenstammdaten, Briefbogen und Layout). Ist schon eine
    /// PIN festgelegt, muss sie zuerst eingegeben werden; eine leere neue PIN entfernt sie.
    /// </summary>
    [RelayCommand]
    private void EditAdminPin()
    {
        var adminLock = _services.AdminLock;
        var hadPin = adminLock.IsPinSet;
        if (hadPin)
        {
            var current = _ui.AskPin("Admin-PIN ändern", "Bitte zuerst die bisherige Admin-PIN eingeben.");
            if (current is null) return;
            if (!adminLock.TryUnlock(current)) { _ui.Error("Die PIN ist falsch.\n\n" + PinResetHint); return; }
        }

        var message = hadPin
            ? "Neue Admin-PIN eingeben. Beide Felder leer lassen, um die PIN zu entfernen – dann ist nichts mehr gesperrt."
            : $"Mit einer Admin-PIN lassen sich Firmenstammdaten, Briefbogen und Layout nur noch nach Eingabe der PIN ändern. " +
              $"Sie gilt für alle Benutzer dieses Datenordners. Mindestens {AdminLock.MinLength} Zeichen.";
        var pin = _ui.AskPin(hadPin ? "Admin-PIN ändern" : "Admin-PIN festlegen", message, confirm: true);
        if (pin is null) return;

        if (pin.Length == 0 && hadPin)
        {
            if (!_ui.Confirm("Admin-PIN entfernen?\n\nDanach kann jeder Benutzer Firmenstammdaten, Briefbogen und Layout ändern.")) return;
            adminLock.RemovePin();
            _ui.Info("Die Admin-PIN wurde entfernt.");
            return;
        }
        if (AdminLock.Problem(pin) is { } problem) { _ui.Error(problem); return; }
        adminLock.SetPin(pin);
        _ui.Info((hadPin ? "Die Admin-PIN wurde geändert." : "Die Admin-PIN ist festgelegt.") +
                 " In dieser Sitzung bleibt die Bearbeitung freigegeben; nach dem nächsten Start ist sie gesperrt.\n\n" + PinResetHint);
    }

    // ------------------------------------------------------------------ Speicherorte

    /// <summary>Speicherorte ändern; gespeichert wird pro Benutzer, wirksam nach einem Neustart. Im Demo-Modus gesperrt.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSettings))]
    private void EditSettings()
    {
        var result = _ui.EditSettings(_services.Settings);
        if (result is null) return;
        if (result == _services.Settings) { _ui.Info("Die Speicherorte wurden nicht geändert."); return; }
        try
        {
            _settingsStore.Save(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Speicherorte konnten nicht gespeichert werden:\n{_settingsStore.UserFile}\n\n{ex.Message}");
            return;
        }
        var message = $"Die Speicherorte wurden gespeichert. Sie gelten nach einem Neustart von {AppInfo.Name}.";
        if (_settingsStore.FindOverride() is { } file)
            message += $"\n\nAchtung: Die Vorgabe in\n{file}\nhat Vorrang vor den eigenen Einstellungen. Solange diese Datei " +
                       "vorhanden ist, bleiben die bisherigen Speicherorte wirksam – bitte die Datei ändern lassen (Administrator).";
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
