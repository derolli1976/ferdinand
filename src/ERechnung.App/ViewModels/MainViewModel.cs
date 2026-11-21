using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ERechnung.App.Services;
using ERechnung.Core.Model;
using ERechnung.Data;

namespace ERechnung.App.ViewModels;

/// <summary>Zeile der Rechnungsliste.</summary>
public sealed record InvoiceRow(InvoiceSummary Summary, string SenderName)
{
    public string Number => Summary.Number ?? "–";
    public string Date => De.Date(Summary.InvoiceDate);
    public string Recipient => Summary.RecipientName;
    public string Amount => De.Euro(Summary.GrossTotal);
    public string Kind => Summary.Kind == InvoiceKind.Correction ? "Korrektur" : "Rechnung";
    public string Status => Summary.Status switch
    {
        InvoiceStatus.Draft => "Entwurf",
        InvoiceStatus.Finalized => "Finalisiert",
        _ => "Versendet",
    };
    public string SentAt => Summary.SentAt is { } s ? s.ToLocalTime().ToString("dd.MM.yyyy", De.Culture) : "";
    public bool IsDraft => Summary.Status == InvoiceStatus.Draft;
    public bool IsFinalized => Summary.Status == InvoiceStatus.Finalized;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    public MainViewModel(AppServices services, IUiService ui)
    {
        _services = services;
        _ui = ui;
        SendersPage = new SendersViewModel(services, ui);
        RecipientsPage = new RecipientsViewModel(services, ui);
        SendersPage.Changed += (_, _) => Refresh();
        Refresh();
    }

    public SendersViewModel SendersPage { get; }
    public RecipientsViewModel RecipientsPage { get; }

    public string Location => $"Daten: {_services.Settings.DataDirectory}   ·   Ablage: {_services.Settings.EffectiveArchiveDirectory}";

    public IReadOnlyList<Option<InvoiceStatus?>> StatusOptions { get; } =
    [
        new(null, "Alle"), new(InvoiceStatus.Draft, "Entwürfe"), new(InvoiceStatus.Finalized, "Finalisiert (nicht versendet)"),
        new(InvoiceStatus.Sent, "Versendet"),
    ];

    public ObservableCollection<Option<long?>> SenderOptions { get; } = [];
    public ObservableCollection<InvoiceRow> Invoices { get; } = [];

    [ObservableProperty] public partial Option<InvoiceStatus?>? StatusFilter { get; set; }
    [ObservableProperty] public partial Option<long?>? SenderFilter { get; set; }
    [ObservableProperty] public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(DuplicateCommand), nameof(CorrectionCommand),
        nameof(MarkSentCommand), nameof(DeleteDraftCommand), nameof(OpenPdfCommand), nameof(VerifyCommand))]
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
        var names = _services.Senders.List().ToDictionary(s => s.Id, s => s.ShortName);
        var selectedId = Selected?.Summary.Id;
        Invoices.Clear();
        foreach (var s in _services.Invoices.List(StatusFilter.Value, SenderFilter.Value, Search))
            Invoices.Add(new InvoiceRow(s, names.GetValueOrDefault(s.SenderId, "?")));
        Selected = Invoices.FirstOrDefault(r => r.Summary.Id == selectedId);
    }

    [RelayCommand]
    private void New()
    {
        if (_services.Senders.List().Count == 0)
        {
            _ui.Info("Bitte zuerst unter „Absendefirmen“ mindestens eine Firma anlegen.");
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

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate()
    {
        if (Selected is null) return;
        var id = _services.Invoices.Duplicate(Selected.Summary.Id, DateOnly.FromDateTime(DateTime.Today));
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(SelectedIsFinal))]
    private void Correction()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Rechnungskorrektur zu Rechnung {Selected.Number} anlegen?\n\n" +
                         "Die Positionen werden übernommen und können angepasst werden (z. B. für eine Teilkorrektur).")) return;
        var id = _services.Invoices.CreateCorrection(Selected.Summary.Id, DateOnly.FromDateTime(DateTime.Today));
        _ui.ShowEditor(new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id)!));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(IsFinalizedSelected))]
    private void MarkSent()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Rechnung {Selected.Number} als versendet markieren?")) return;
        _services.Invoices.MarkSent(Selected.Summary.Id, DateTimeOffset.Now);
        Refresh();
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
        if (path is null || !File.Exists(path)) { _ui.Error($"Die abgelegte Datei wurde nicht gefunden:\n{path}"); return; }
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
}
