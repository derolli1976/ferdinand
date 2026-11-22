using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ERechnung.App.Services;
using ERechnung.Core.Model;
using ERechnung.Core.Validation;

namespace ERechnung.App.ViewModels;

/// <summary>Absendefirmen der Gruppe inkl. Briefbogen-Vorlage.</summary>
public sealed partial class SendersViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    public SendersViewModel(AppServices services, IUiService ui)
    {
        _services = services;
        _ui = ui;
        Load();
    }

    /// <summary>Firmen wurden geändert (Hauptliste aktualisieren).</summary>
    public event EventHandler? Changed;

    public ObservableCollection<SenderCompany> Items { get; } = [];

    [ObservableProperty] public partial SenderCompany? Selected { get; set; }

    // Bearbeitungsfelder
    [ObservableProperty] public partial string ShortName { get; set; } = "";
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Street { get; set; } = "";
    [ObservableProperty] public partial string Postcode { get; set; } = "";
    [ObservableProperty] public partial string City { get; set; } = "";
    [ObservableProperty] public partial string CountryCode { get; set; } = "DE";
    [ObservableProperty] public partial string VatId { get; set; } = "";
    [ObservableProperty] public partial string TaxNumber { get; set; } = "";
    [ObservableProperty] public partial string CommercialRegister { get; set; } = "";
    [ObservableProperty] public partial string Iban { get; set; } = "";
    [ObservableProperty] public partial string Bic { get; set; } = "";
    [ObservableProperty] public partial string BankName { get; set; } = "";
    [ObservableProperty] public partial string ContactName { get; set; } = "";
    [ObservableProperty] public partial string ContactPhone { get; set; } = "";
    [ObservableProperty] public partial string ContactEmail { get; set; } = "";
    [ObservableProperty] public partial string ElectronicAddress { get; set; } = "";
    [ObservableProperty] public partial string TemplateInfo { get; set; } = "";

    public bool IsEditing => Selected is not null || _isNew;
    private bool _isNew;

    partial void OnSelectedChanged(SenderCompany? value)
    {
        _isNew = false;
        Fill(value ?? new SenderCompany());
        OnPropertyChanged(nameof(IsEditing));
    }

    private void Load(long? selectId = null)
    {
        Items.Clear();
        foreach (var s in _services.Senders.List()) Items.Add(s);
        Selected = Items.FirstOrDefault(s => s.Id == selectId) ?? Items.FirstOrDefault();
    }

    private void Fill(SenderCompany s)
    {
        ShortName = s.ShortName; Name = s.Address.Name; Street = s.Address.Street; Postcode = s.Address.Postcode;
        City = s.Address.City; CountryCode = s.Address.CountryCode; VatId = s.VatId ?? ""; TaxNumber = s.TaxNumber ?? "";
        CommercialRegister = s.CommercialRegister ?? ""; Iban = s.Iban; Bic = s.Bic ?? ""; BankName = s.BankName ?? "";
        ContactName = s.ContactName ?? ""; ContactPhone = s.ContactPhone ?? ""; ContactEmail = s.ContactEmail ?? "";
        ElectronicAddress = s.ElectronicAddress ?? "";
        var t = s.Id == 0 ? null : _services.Senders.GetTemplate(s.Id);
        TemplateInfo = t is null ? "Kein Briefbogen hinterlegt (Rechnung wird auf weißem Papier erzeugt)." : $"Briefbogen: {t.Value.FileName}";
    }

    private SenderCompany ToModel() => new()
    {
        Id = _isNew ? 0 : Selected?.Id ?? 0,
        ShortName = Text(ShortName),
        Address = new Address { Name = Text(Name), Street = Text(Street), Postcode = Text(Postcode), City = Text(City), CountryCode = Text(CountryCode).ToUpperInvariant() },
        VatId = VatIdOrNull(VatId), TaxNumber = Blank(TaxNumber), CommercialRegister = Blank(CommercialRegister),
        Iban = Text(Iban), Bic = Blank(Bic), BankName = Blank(BankName), ContactName = Blank(ContactName),
        ContactPhone = Blank(ContactPhone), ContactEmail = Blank(ContactEmail), ElectronicAddress = Blank(ElectronicAddress),
    };

    // Steuerzeichen (z. B. aus Word kopiert) still bereinigen – im XML nicht zulässig
    private static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();
    private static string? Blank(string? s) => Text(s) is { Length: > 0 } t ? t : null;

    internal const string VatIdHint = "USt-IdNr. ist ungültig: Länderkürzel und 2–12 Buchstaben/Ziffern (z. B. DE123456789).";

    /// <summary>USt-IdNr. in Normalform („de 123 456 789“ → „DE123456789“), leer → <c>null</c>.</summary>
    internal static string? VatIdOrNull(string? s) => Blank(s) is { } v ? VatIdFormat.Normalize(v) : null;

    [RelayCommand]
    private void New()
    {
        Selected = null;
        _isNew = true;
        Fill(new SenderCompany());
        TemplateInfo = "Briefbogen kann nach dem ersten Speichern hochgeladen werden.";
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private void Save()
    {
        var model = ToModel();
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(model.ShortName)) problems.Add("Kurzname fehlt.");
        if (string.IsNullOrWhiteSpace(model.Address.Name)) problems.Add("Firmenname fehlt.");
        if (!InvoiceValidator.IsValidIban(model.Iban)) problems.Add("IBAN fehlt oder ist ungültig.");
        if (!IsoCountries.IsValid(model.Address.CountryCode)) problems.Add("Ländercode ist ungültig (z. B. DE).");
        if (model.VatId is null && model.TaxNumber is null) problems.Add("USt-IdNr. oder Steuernummer angeben.");
        if (model.VatId is not null && !VatIdFormat.IsValid(model.VatId)) problems.Add(VatIdHint);
        if (problems.Count > 0) { _ui.Error("Nicht gespeichert:\n• " + string.Join("\n• ", problems)); return; }

        long id;
        if (model.Id == 0) id = _services.Senders.Insert(model);
        else { _services.Senders.Update(model); id = model.Id; }
        Load(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void UploadTemplate()
    {
        if (Selected is null) { _ui.Info("Bitte die Firma zuerst speichern."); return; }
        var file = _ui.PickPdfFile();
        if (file is null) return;

        byte[] pdf;
        try { pdf = File.ReadAllBytes(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Datei konnte nicht gelesen werden:\n{ex.Message}");
            return;
        }

        var name = Path.GetFileName(file);
        var result = _services.Workflow.SaveTemplate(Selected.Id, name, pdf);
        if (!result.Accepted)
        {
            _ui.Error($"Der Briefbogen „{name}“ wurde nicht übernommen:\n\n• " + string.Join("\n• ", result.Errors));
            return;
        }

        TemplateInfo = $"Briefbogen: {name}";
        var notes = result.Notes.Count > 0 ? "\n\nHinweise:\n• " + string.Join("\n• ", result.Notes) : "";
        _ui.Info("Briefbogen gespeichert – bei der Prüfung wurden keine Hindernisse für PDF/A-3 gefunden." + notes +
                 "\n\nIm Layout-Editor lässt sich prüfen, ob alle Blöcke an der richtigen Stelle stehen.");
    }

    [RelayCommand]
    private void RemoveTemplate()
    {
        if (Selected is null || _services.Senders.GetTemplate(Selected.Id) is null) return;
        if (!_ui.Confirm($"Briefbogen von „{Selected.ShortName}“ entfernen?\n\nNeue Rechnungen werden dann auf weißem Papier erzeugt. " +
                         "Bereits finalisierte Rechnungen bleiben unverändert.")) return;
        _services.Senders.RemoveTemplate(Selected.Id);
        Fill(Selected);
    }

    [RelayCommand]
    private void EditLayout()
    {
        if (Selected is null) { _ui.Info("Bitte die Firma zuerst speichern."); return; }
        _ui.ShowLayoutEditor(new LayoutEditorViewModel(_services, _ui, Selected));
    }
}

/// <summary>Wiederverwendbare Rechnungsempfänger.</summary>
public sealed partial class RecipientsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    public RecipientsViewModel(AppServices services, IUiService ui)
    {
        _services = services;
        _ui = ui;
        Load();
    }

    public ObservableCollection<Recipient> Items { get; } = [];

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial Recipient? Selected { get; set; }

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Line2 { get; set; } = "";
    [ObservableProperty] public partial string Street { get; set; } = "";
    [ObservableProperty] public partial string Postcode { get; set; } = "";
    [ObservableProperty] public partial string City { get; set; } = "";
    [ObservableProperty] public partial string CountryCode { get; set; } = "DE";
    [ObservableProperty] public partial string VatId { get; set; } = "";
    [ObservableProperty] public partial string DefaultContact { get; set; } = "";
    [ObservableProperty] public partial string Email { get; set; } = "";

    private bool _isNew;

    partial void OnSearchChanged(string value) => Load();

    partial void OnSelectedChanged(Recipient? value)
    {
        _isNew = false;
        var r = value ?? new Recipient();
        Name = r.Address.Name; Line2 = r.Address.Line2 ?? ""; Street = r.Address.Street; Postcode = r.Address.Postcode;
        City = r.Address.City; CountryCode = r.Address.CountryCode; VatId = r.VatId ?? "";
        DefaultContact = r.DefaultContact ?? ""; Email = r.ElectronicAddress ?? "";
    }

    public void Load(long? selectId = null)
    {
        Items.Clear();
        foreach (var r in _services.Recipients.Search(Search, 1000)) Items.Add(r);
        Selected = Items.FirstOrDefault(r => r.Id == selectId);
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        _isNew = true;
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Name)) { _ui.Error("Name fehlt."); return; }
        if (!IsoCountries.IsValid(CountryCode.Trim().ToUpperInvariant())) { _ui.Error("Ländercode ist ungültig (z. B. DE)."); return; }
        if (!string.IsNullOrWhiteSpace(VatId) && !VatIdFormat.IsValid(VatId)) { _ui.Error(SendersViewModel.VatIdHint); return; }
        var model = new Recipient
        {
            Id = _isNew ? 0 : Selected?.Id ?? 0,
            Address = new Address
            {
                Name = Text(Name), Line2 = Blank(Line2), Street = Text(Street), Postcode = Text(Postcode), City = Text(City),
                CountryCode = Text(CountryCode).ToUpperInvariant(),
            },
            VatId = SendersViewModel.VatIdOrNull(VatId), DefaultContact = Blank(DefaultContact), ElectronicAddress = Blank(Email),
        };
        long id;
        if (model.Id == 0) id = _services.Recipients.Insert(model);
        else { _services.Recipients.Update(model); id = model.Id; }
        Load(id);
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Empfänger „{Selected.Address.Name}“ aus dem Stamm löschen?\n\nBestehende Rechnungen behalten ihre Empfängerdaten.")) return;
        _services.Recipients.Delete(Selected.Id);
        Load();
    }

    // Steuerzeichen (z. B. aus Word kopiert) still bereinigen – im XML nicht zulässig
    private static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();
    private static string? Blank(string? s) => Text(s) is { Length: > 0 } t ? t : null;
}
