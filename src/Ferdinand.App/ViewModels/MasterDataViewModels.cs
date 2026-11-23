using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Absendefirmen der Gruppe inkl. Briefbogen-Vorlage. Ist eine Admin-PIN festgelegt, ist das Fenster bis zur
/// Entsperrung nur zum Ansehen (<see cref="IsLocked"/>).
/// </summary>
public sealed partial class SendersViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IUiService _ui;

    public SendersViewModel(AppServices services, IUiService ui)
    {
        _services = services;
        _ui = ui;
        IsLocked = !services.AdminLock.IsUnlocked;
        _guard = new UnsavedChanges(ui, () => IsDirty, v => IsDirty = v, () => ShortName);
        Load();
    }

    /// <summary>Firmen wurden geändert (Hauptliste aktualisieren).</summary>
    public event EventHandler? Changed;

    public ObservableCollection<SenderCompany> Items { get; } = [];

    /// <summary>Auswahl; bei ungespeicherten Änderungen wird vorher gefragt (Ja = speichern, Nein = verwerfen, Abbrechen = bleiben).</summary>
    public SenderCompany? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (!_reloading && !_guard.ConfirmLeave(TrySave)) { _guard.Revert(() => OnPropertyChanged(nameof(Selected))); return; }
            // Nach dem Speichern ist die Liste neu geladen – das gewünschte Element dort wiederfinden
            if (value is not null && !Items.Contains(value)) value = Items.FirstOrDefault(s => s.Id == value.Id) ?? value;
            if (!SetProperty(ref _selected, value)) return;
            OnSelectedChanged(value);
        }
    }
    private SenderCompany? _selected;
    private bool _reloading;
    private readonly UnsavedChanges _guard;

    /// <summary>Bearbeitungsfelder wurden seit dem Laden geändert.</summary>
    [ObservableProperty] public partial bool IsDirty { get; set; }

    private static readonly HashSet<string> EditFields =
    [
        nameof(ShortName), nameof(Name), nameof(Street), nameof(Postcode), nameof(City), nameof(CountryCode), nameof(VatId),
        nameof(TaxNumber), nameof(CommercialRegister), nameof(Iban), nameof(Bic), nameof(BankName), nameof(ContactName),
        nameof(ContactPhone), nameof(ContactEmail), nameof(ElectronicAddress), nameof(PriceMode),
    ];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && EditFields.Contains(name) && !_guard.Filling) IsDirty = true;
    }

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
    /// <summary>Preisart neuer Rechnungen (bestehende Rechnungen und Entwürfe behalten ihre).</summary>
    [ObservableProperty] public partial PriceMode PriceMode { get; set; } = PriceMode.Gross;
    public IReadOnlyList<Option<PriceMode>> PriceModeOptions { get; } =
        Enum.GetValues<PriceMode>().Select(m => new Option<PriceMode>(m, PriceTexts.Label(m))).ToList();
    [ObservableProperty] public partial string TemplateInfo { get; set; } = "";

    public bool IsEditing => Selected is not null || _isNew;
    private bool _isNew;

    /// <summary>Gesperrt durch die Admin-PIN: nur ansehen, nichts ändern.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand), nameof(SaveCommand), nameof(UploadTemplateCommand),
        nameof(RemoveTemplateCommand), nameof(EditLayoutCommand))]
    public partial bool IsLocked { get; set; }

    public bool CanEdit => !IsLocked;

    internal const string LockedHint = "Firmenstammdaten, Briefbogen und Layout sind durch die Admin-PIN gesperrt. Bitte zuerst „Entsperren…“ wählen.";

    /// <summary>Fragt die Admin-PIN ab und gibt die Bearbeitung für diese Sitzung frei.</summary>
    [RelayCommand]
    private void Unlock()
    {
        if (!IsLocked) return;
        var pin = _ui.AskPin("Entsperren", "Bitte die Admin-PIN eingeben, um Firmenstammdaten, Briefbogen und Layout zu ändern.");
        if (pin is null) return;
        if (!_services.AdminLock.TryUnlock(pin)) { _ui.Error("Die PIN ist falsch."); return; }
        IsLocked = false;
    }

    /// <summary><c>true</c>, wenn geändert werden darf; sonst Hinweis (Schutz zusätzlich zur Oberfläche).</summary>
    private bool EnsureUnlocked()
    {
        if (!IsLocked && _services.AdminLock.IsUnlocked) return true;
        IsLocked = true;
        _ui.Error(LockedHint);
        return false;
    }

    private void OnSelectedChanged(SenderCompany? value)
    {
        _isNew = false;
        Fill(value ?? new SenderCompany());
        OnPropertyChanged(nameof(IsEditing));
    }

    private void Load(long? selectId = null)
    {
        _reloading = true;
        try
        {
            Items.Clear();
            foreach (var s in _services.Senders.List()) Items.Add(s);
            Selected = Items.FirstOrDefault(s => s.Id == selectId) ?? Items.FirstOrDefault();
        }
        finally { _reloading = false; }
    }

    private void Fill(SenderCompany s)
    {
        using var _ = _guard.Fill();
        ShortName = s.ShortName; Name = s.Address.Name; Street = s.Address.Street; Postcode = s.Address.Postcode;
        City = s.Address.City; CountryCode = s.Address.CountryCode; VatId = s.VatId ?? ""; TaxNumber = s.TaxNumber ?? "";
        CommercialRegister = s.CommercialRegister ?? ""; Iban = s.Iban; Bic = s.Bic ?? ""; BankName = s.BankName ?? "";
        ContactName = s.ContactName ?? ""; ContactPhone = s.ContactPhone ?? ""; ContactEmail = s.ContactEmail ?? "";
        ElectronicAddress = s.ElectronicAddress ?? "";
        PriceMode = s.PriceMode;
        TemplateInfo = TemplateText(s.Id);
    }

    private string TemplateText(long senderId)
    {
        var t = senderId == 0 ? null : _services.Senders.GetTemplate(senderId);
        return t is null ? "Kein Briefbogen hinterlegt (Rechnung wird auf weißem Papier erzeugt)." : $"Briefbogen: {t.Value.FileName}";
    }

    private SenderCompany ToModel() => new()
    {
        Id = _isNew ? 0 : Selected?.Id ?? 0,
        ShortName = Text(ShortName),
        Address = new Address { Name = Text(Name), Street = Text(Street), Postcode = Text(Postcode), City = Text(City), CountryCode = Text(CountryCode).ToUpperInvariant() },
        VatId = VatIdOrNull(VatId), TaxNumber = Blank(TaxNumber), CommercialRegister = Blank(CommercialRegister),
        Iban = Text(Iban), Bic = Blank(Bic), BankName = Blank(BankName), ContactName = Blank(ContactName),
        ContactPhone = Blank(ContactPhone), ContactEmail = Blank(ContactEmail), ElectronicAddress = Blank(ElectronicAddress),
        PriceMode = PriceMode,
    };

    // Steuerzeichen (z. B. aus Word kopiert) still bereinigen – im XML nicht zulässig
    private static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();
    private static string? Blank(string? s) => Text(s) is { Length: > 0 } t ? t : null;

    internal const string VatIdHint = "USt-IdNr. ist ungültig: Länderkürzel und 2–12 Buchstaben/Ziffern (z. B. DE123456789).";

    /// <summary>USt-IdNr. in Normalform („de 123 456 789“ → „DE123456789“), leer → <c>null</c>.</summary>
    internal static string? VatIdOrNull(string? s) => Blank(s) is { } v ? VatIdFormat.Normalize(v) : null;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void New()
    {
        if (!EnsureUnlocked() || !_guard.ConfirmLeave(TrySave)) return;
        Selected = null;
        _isNew = true;
        Fill(new SenderCompany());
        TemplateInfo = "Briefbogen kann nach dem ersten Speichern hochgeladen werden.";
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Save() => TrySave();

    /// <summary>Beim Schließen des Fensters: <c>true</c>, wenn keine ungespeicherten Änderungen verloren gehen.</summary>
    public bool ConfirmClose() => _guard.ConfirmLeave(TrySave);

    /// <summary>Speichert die Firma; <c>false</c> bei Eingabefehlern oder Sperre.</summary>
    public bool TrySave()
    {
        if (!EnsureUnlocked()) return false;
        var model = ToModel();
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(model.ShortName)) problems.Add("Kurzname fehlt.");
        else if (model.ShortName.Length > SenderRules.MaxShortNameLength)
            problems.Add($"Kurzname ist zu lang (höchstens {SenderRules.MaxShortNameLength} Zeichen).");
        else if (_services.Senders.ShortNameInUse(model.ShortName, model.Id))
            problems.Add($"Der Kurzname „{model.ShortName}“ wird schon von einer anderen Absendefirma verwendet (er bestimmt den Ablageordner).");
        if (string.IsNullOrWhiteSpace(model.Address.Name)) problems.Add("Firmenname fehlt.");
        if (!InvoiceValidator.IsValidIban(model.Iban)) problems.Add("IBAN fehlt oder ist ungültig.");
        if (!IsoCountries.IsValid(model.Address.CountryCode)) problems.Add("Ländercode ist ungültig (z. B. DE).");
        if (model.VatId is null && model.TaxNumber is null) problems.Add("USt-IdNr. oder Steuernummer angeben.");
        if (model.VatId is not null && !VatIdFormat.IsValid(model.VatId)) problems.Add(VatIdHint);
        if (problems.Count > 0) { _ui.Error("Nicht gespeichert:\n• " + string.Join("\n• ", problems)); return false; }

        long id;
        if (model.Id == 0) id = _services.Senders.Insert(model);
        else { _services.Senders.Update(model); id = model.Id; }
        IsDirty = false;
        Load(id);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Größte zulässige Briefbogen-Datei (vor dem Einlesen geprüft).</summary>
    public const long MaxTemplateBytes = 5 * 1024 * 1024;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void UploadTemplate()
    {
        if (!EnsureUnlocked()) return;
        if (Selected is null) { _ui.Info("Bitte die Firma zuerst speichern."); return; }
        var file = _ui.PickPdfFile();
        if (file is null) return;

        var name = Path.GetFileName(file);
        byte[] pdf;
        try
        {
            var size = new FileInfo(file).Length;
            if (size > MaxTemplateBytes)
            {
                _ui.Error($"Der Briefbogen „{name}“ ist zu groß ({(size / 1024d / 1024d).ToString("0.0", De.Culture)} MB). " +
                          "Erlaubt sind höchstens 5 MB – bitte die PDF-Datei verkleinern (z. B. Bilder mit geringerer Auflösung).");
                return;
            }
            pdf = File.ReadAllBytes(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Datei konnte nicht gelesen werden:\n{ex.Message}");
            return;
        }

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

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void RemoveTemplate()
    {
        if (!EnsureUnlocked()) return;
        if (Selected is null || _services.Senders.GetTemplate(Selected.Id) is null) return;
        if (!_ui.Confirm($"Briefbogen von „{Selected.ShortName}“ entfernen?\n\nNeue Rechnungen werden dann auf weißem Papier erzeugt. " +
                         "Bereits finalisierte Rechnungen bleiben unverändert.")) return;
        _services.Senders.RemoveTemplate(Selected.Id);
        TemplateInfo = TemplateText(Selected.Id); // Bearbeitungsfelder nicht zurücksetzen
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void EditLayout()
    {
        if (!EnsureUnlocked()) return;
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
        _guard = new UnsavedChanges(ui, () => IsDirty, v => IsDirty = v, () => Name);
        Load();
    }

    public ObservableCollection<Recipient> Items { get; } = [];

    /// <summary>Suche; bei ungespeicherten Änderungen wird vorher gefragt.</summary>
    public string Search
    {
        get => _search;
        set
        {
            value ??= "";
            if (_search == value) return;
            if (!_guard.ConfirmLeave(TrySave)) { _guard.Revert(() => OnPropertyChanged(nameof(Search))); return; }
            if (SetProperty(ref _search, value)) Load();
        }
    }
    private string _search = "";

    /// <summary>Auswahl; bei ungespeicherten Änderungen wird vorher gefragt (Ja = speichern, Nein = verwerfen, Abbrechen = bleiben).</summary>
    public Recipient? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (!_reloading && !_guard.ConfirmLeave(TrySave)) { _guard.Revert(() => OnPropertyChanged(nameof(Selected))); return; }
            if (value is not null && !Items.Contains(value)) value = Items.FirstOrDefault(r => r.Id == value.Id) ?? value;
            if (!SetProperty(ref _selected, value)) return;
            OnSelectedChanged(value);
        }
    }
    private Recipient? _selected;
    private bool _reloading;
    private readonly UnsavedChanges _guard;

    /// <summary>Bearbeitungsfelder wurden seit dem Laden geändert.</summary>
    [ObservableProperty] public partial bool IsDirty { get; set; }

    private static readonly HashSet<string> EditFields =
    [
        nameof(CustomerNumber), nameof(Name), nameof(Line2), nameof(Street), nameof(Postcode), nameof(City), nameof(CountryCode),
        nameof(VatId), nameof(DefaultContact), nameof(Email),
    ];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && EditFields.Contains(name) && !_guard.Filling) IsDirty = true;
    }

    /// <summary>Kundennummer; leer = beim Speichern automatisch vergeben (bei vorhandenen Kunden: bisherige behalten).</summary>
    [ObservableProperty] public partial string CustomerNumber { get; set; } = "";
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

    private void OnSelectedChanged(Recipient? value)
    {
        _isNew = false;
        using var _ = _guard.Fill();
        var r = value ?? new Recipient();
        CustomerNumber = r.CustomerNumber ?? "";
        Name = r.Address.Name; Line2 = r.Address.Line2 ?? ""; Street = r.Address.Street; Postcode = r.Address.Postcode;
        City = r.Address.City; CountryCode = r.Address.CountryCode; VatId = r.VatId ?? "";
        DefaultContact = r.DefaultContact ?? ""; Email = r.ElectronicAddress ?? "";
    }

    public void Load(long? selectId = null)
    {
        _reloading = true;
        try
        {
            Items.Clear();
            foreach (var r in _services.Recipients.Search(Search, 1000)) Items.Add(r);
            Selected = Items.FirstOrDefault(r => r.Id == selectId);
        }
        finally { _reloading = false; }
        if (Selected is null && !_isNew) IsDirty = false; // Felder gehören zu keinem Datensatz mehr
    }

    [RelayCommand]
    private void New()
    {
        if (!_guard.ConfirmLeave(TrySave)) return;
        Selected = null;
        _isNew = true;
    }

    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>Beim Schließen des Fensters: <c>true</c>, wenn keine ungespeicherten Änderungen verloren gehen.</summary>
    public bool ConfirmClose() => _guard.ConfirmLeave(TrySave);

    /// <summary>Speichert den Empfänger; <c>false</c> bei Eingabefehlern.</summary>
    public bool TrySave()
    {
        if (string.IsNullOrWhiteSpace(Name)) { _ui.Error("Name fehlt."); return false; }
        if (!IsoCountries.IsValid(CountryCode.Trim().ToUpperInvariant())) { _ui.Error("Ländercode ist ungültig (z. B. DE)."); return false; }
        if (!string.IsNullOrWhiteSpace(VatId) && !VatIdFormat.IsValid(VatId)) { _ui.Error(SendersViewModel.VatIdHint); return false; }
        var id = _isNew ? 0 : Selected?.Id ?? 0;
        var number = CustomerNumbers.Normalize(CustomerNumber);
        if (CustomerNumbers.Problem(number) is { } problem) { _ui.Error(problem); return false; }
        if (_services.Recipients.GetByCustomerNumber(number) is { } owner && owner.Id != id)
        {
            _ui.Error($"Die Kundennummer „{number}“ gehört schon zu „{owner.Address.Name}“.");
            return false;
        }
        var model = new Recipient
        {
            Id = id,
            CustomerNumber = number,
            Address = new Address
            {
                Name = Text(Name), Line2 = Blank(Line2), Street = Text(Street), Postcode = Text(Postcode), City = Text(City),
                CountryCode = Text(CountryCode).ToUpperInvariant(),
            },
            VatId = SendersViewModel.VatIdOrNull(VatId), DefaultContact = Blank(DefaultContact), ElectronicAddress = Blank(Email),
        };
        try
        {
            if (model.Id == 0) id = _services.Recipients.Insert(model);
            else _services.Recipients.Update(model);
        }
        catch (Ferdinand.Data.CustomerNumberInUseException ex)
        {
            _ui.Error(ex.Message);
            return false;
        }
        IsDirty = false;
        _isNew = false;
        Load(id);
        return true;
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        if (!_ui.Confirm($"Empfänger „{Selected.Address.Name}“ aus dem Stamm löschen?\n\nBestehende Rechnungen behalten ihre Empfängerdaten.")) return;
        _services.Recipients.Delete(Selected.Id);
        IsDirty = false; // gelöschter Datensatz – nichts mehr zu speichern
        Load();
    }

    // Steuerzeichen (z. B. aus Word kopiert) still bereinigen – im XML nicht zulässig
    private static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();
    private static string? Blank(string? s) => Text(s) is { Length: > 0 } t ? t : null;
}

/// <summary>
/// Rückfrage bei ungespeicherten Stammdaten (wie in der Rechnungsmaske): Ja = speichern, Nein = verwerfen,
/// Abbrechen = beim Datensatz bleiben.
/// </summary>
internal sealed class UnsavedChanges(IUiService ui, Func<bool> isDirty, Action<bool> setDirty, Func<string> label)
{
    /// <summary>Felder werden gerade aus einem Datensatz gefüllt (zählt nicht als Änderung).</summary>
    public bool Filling { get; private set; }

    public IDisposable Fill()
    {
        Filling = true;
        return new Scope(this);
    }

    private void EndFill()
    {
        Filling = false;
        setDirty(false);
    }

    /// <summary><c>true</c>, wenn der aktuelle Datensatz verlassen werden darf.</summary>
    public bool ConfirmLeave(Func<bool> save)
    {
        if (!isDirty()) return true;
        var name = label().Trim();
        var subject = name.Length > 0 ? $"an „{name}“ " : "";
        switch (ui.AskYesNoCancel($"Die Änderungen {subject}sind noch nicht gespeichert. Jetzt speichern?"))
        {
            case true: return save();
            case false: setDirty(false); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Auswahl/Suche in der Oberfläche auf den bisherigen Wert zurücksetzen. Verzögert, weil WPF eine Änderung
    /// während der eigenen Aktualisierung (z. B. der ListBox-Auswahl) nicht übernimmt.
    /// </summary>
    public void Revert(Action notify)
    {
        if (SynchronizationContext.Current is { } context) context.Post(_ => notify(), null);
        else notify();
    }

    private sealed class Scope(UnsavedChanges owner) : IDisposable
    {
        public void Dispose() => owner.EndFill();
    }
}
