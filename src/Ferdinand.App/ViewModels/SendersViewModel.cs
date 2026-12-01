using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Data;
using Ferdinand.Output.Pdf;
using static Ferdinand.App.ViewModels.InputText;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Absendefirmen der Gruppe inkl. Briefbogen-Vorlage. Ist eine Admin-PIN festgelegt, ist das Fenster bis zur
/// Entsperrung nur zum Ansehen (<see cref="IsLocked"/>).
/// </summary>
public sealed partial class SendersViewModel : MasterDetailViewModel<SenderCompany>
{
    private static readonly HashSet<string> EditFields =
    [
        nameof(ShortName), nameof(Name), nameof(Street), nameof(Postcode), nameof(City), nameof(CountryCode), nameof(VatId),
        nameof(TaxNumber), nameof(CommercialRegister), nameof(Iban), nameof(Bic), nameof(BankName), nameof(ContactName),
        nameof(ContactPhone), nameof(ContactEmail), nameof(ElectronicAddress), nameof(PriceMode),
        nameof(RequireReview),
    ];

    private readonly AppServices _services;

    /// <summary>
    /// Gespeicherter Stand der ausgewählten Firma (frisch gelesen) mit ihrem Bearbeitungsstand
    /// (<see cref="SenderCompany.RowVersion"/>). Eigene Änderungen an Briefbogen und Layout schreiben ihn fort, damit das
    /// nächste Speichern keinen Konflikt meldet; Stammdaten, Briefbogen und Layout teilen sich einen Stand.
    /// </summary>
    private SenderCompany? _loaded;

    public SendersViewModel(AppServices services, IUiService ui) : base(ui, services.Settings, EditFields, s => s.Id)
    {
        _services = services;
        IsLocked = !services.AdminLock.IsUnlocked;
        Load();
    }

    /// <summary>Firmen wurden geändert (Hauptliste aktualisieren).</summary>
    public event EventHandler? Changed;

    protected override string GuardLabel => ShortName;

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
    /// <summary>Rechnungen vor dem Finalisieren prüfen lassen (Vier-Augen-Prinzip).</summary>
    [ObservableProperty] public partial bool RequireReview { get; set; }
    public IReadOnlyList<Option<PriceMode>> PriceModeOptions { get; } =
        Enum.GetValues<PriceMode>().Select(m => new Option<PriceMode>(m, PriceTexts.Label(m))).ToList();
    [ObservableProperty] public partial string TemplateInfo { get; set; } = "";

    public bool IsEditing => Selected is not null || IsNew;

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
        var pin = Ui.AskPin("Entsperren", "Bitte die Admin-PIN eingeben, um Firmenstammdaten, Briefbogen und Layout zu ändern.");
        if (pin is null) return;
        if (!_services.AdminLock.TryUnlock(pin)) { Ui.Error("Die PIN ist falsch."); return; }
        IsLocked = false;
    }

    /// <summary><c>true</c>, wenn geändert werden darf; sonst Hinweis (Schutz zusätzlich zur Oberfläche).</summary>
    private bool EnsureUnlocked()
    {
        if (!IsLocked && _services.AdminLock.IsUnlocked) return true;
        IsLocked = true;
        Ui.Error(LockedHint);
        return false;
    }

    protected override void OnSelectedChanged(SenderCompany? value)
    {
        IsNew = false;
        // frisch lesen: der Listeneintrag kann nach eigenen Briefbogen-/Layout-Änderungen einen alten Stand tragen
        _loaded = value is null ? null : _services.Senders.Get(value.Id) ?? value;
        Fill(_loaded ?? new SenderCompany());
        OnPropertyChanged(nameof(IsEditing));
    }

    /// <summary>Bezeichnung der gespeicherten Firma für Konfliktmeldungen.</summary>
    private string Subject => $"Die Absendefirma „{_loaded?.ShortName ?? ShortName}“";

    /// <summary>Konflikt beim Speichern: neu laden oder weiter bearbeiten (nie überschreiben). Immer <c>false</c>.</summary>
    private bool OnConflict()
    {
        if (EditConflict.AskReload(Ui, Subject))
        {
            IsDirty = false;
            Load(_loaded?.Id);
        }
        return false;
    }

    /// <summary>Die Firma wurde in einer anderen Sitzung gelöscht: Hinweis, Liste neu laden. Immer <c>false</c>.</summary>
    private bool OnDeleted()
    {
        EditConflict.ReportDeleted(Ui, Subject);
        IsDirty = false;
        IsNew = false;
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
        return false;
    }

    /// <summary>Eigene Änderung an Briefbogen oder Layout gespeichert: neuen Stand übernehmen.</summary>
    private void Advance(string rowVersion)
    {
        if (_loaded is not null) _loaded = _loaded with { RowVersion = rowVersion };
        RefreshHistory(); // Briefbogen und Layout ändern die Historie, ohne die Liste neu zu laden
    }

    protected override HistoryViewModel LoadHistory(SenderCompany item) =>
        HistoryViewModel.Load(_services.Audit, Data.AuditEntity.Sender, item.Id);

    /// <summary>Liste neu laden; Auswahl: die Firma <paramref name="selectId"/>, sonst die erste.</summary>
    private void Load(long? selectId = null) =>
        Reload(_services.Senders.List(), () => Items.FirstOrDefault(s => s.Id == selectId) ?? Items.FirstOrDefault());

    private void Fill(SenderCompany s)
    {
        using var _ = Guard.Fill();
        ShortName = s.ShortName; Name = s.Address.Name; Street = s.Address.Street; Postcode = s.Address.Postcode;
        City = s.Address.City; CountryCode = s.Address.CountryCode; VatId = s.VatId ?? ""; TaxNumber = s.TaxNumber ?? "";
        CommercialRegister = s.CommercialRegister ?? ""; Iban = s.Iban; Bic = s.Bic ?? ""; BankName = s.BankName ?? "";
        ContactName = s.ContactName ?? ""; ContactPhone = s.ContactPhone ?? ""; ContactEmail = s.ContactEmail ?? "";
        ElectronicAddress = s.ElectronicAddress ?? "";
        PriceMode = s.PriceMode;
        RequireReview = s.RequireReview;
        TemplateInfo = TemplateText(s.Id);
    }

    private string TemplateText(long senderId)
    {
        var t = senderId == 0 ? null : _services.Senders.GetTemplate(senderId);
        return t is null ? "Kein Briefbogen hinterlegt (Rechnung wird auf weißem Papier erzeugt)." : $"Briefbogen: {t.Value.FileName}";
    }

    private SenderCompany ToModel() => new()
    {
        Id = IsNew ? 0 : Selected?.Id ?? 0,
        ShortName = Text(ShortName),
        Address = new Address { Name = Text(Name), Street = Text(Street), Postcode = Text(Postcode), City = Text(City), CountryCode = Text(CountryCode).ToUpperInvariant() },
        VatId = VatIdOrNull(VatId), TaxNumber = OrNull(TaxNumber), CommercialRegister = OrNull(CommercialRegister),
        Iban = Text(Iban), Bic = OrNull(Bic), BankName = OrNull(BankName), ContactName = OrNull(ContactName),
        ContactPhone = OrNull(ContactPhone), ContactEmail = OrNull(ContactEmail), ElectronicAddress = OrNull(ElectronicAddress),
        PriceMode = PriceMode,
        RequireReview = RequireReview,
        RowVersion = IsNew ? null : _loaded?.RowVersion,
    };

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void New()
    {
        if (!EnsureUnlocked() || !Guard.ConfirmLeave(TrySave)) return;
        Selected = null;
        IsNew = true;
        Fill(new SenderCompany());
        TemplateInfo = "Briefbogen kann nach dem ersten Speichern hochgeladen werden.";
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Save() => TrySave();

    /// <summary>Speichert die Firma; <c>false</c> bei Eingabefehlern oder Sperre.</summary>
    public override bool TrySave()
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
        if (problems.Count > 0) { Ui.Error("Nicht gespeichert:\n• " + string.Join("\n• ", problems)); return false; }
        if (!ConfirmApprovalsWithdrawn(model)) return false;

        long id;
        try
        {
            if (model.Id == 0) id = _services.Senders.Insert(model);
            else { _services.Senders.Update(model); id = model.Id; }
        }
        catch (ConcurrencyConflictException) { return OnConflict(); }
        catch (RecordDeletedException) { return OnDeleted(); }
        IsDirty = false;
        Load(id);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Bankverbindung oder Steuerdaten geändert: Freigegebene Rechnungen der Firma fallen beim Speichern auf „zur
    /// Prüfung“ zurück – vorher nachfragen. <c>false</c> = nicht speichern.
    /// </summary>
    private bool ConfirmApprovalsWithdrawn(SenderCompany model)
    {
        if (model.Id == 0 || Selected is not { } stored || !SenderRepository.ChangesApprovalData(stored, model)) return true;
        var approved = _services.Senders.ApprovedInvoices(model.Id);
        if (approved.Count == 0) return true;
        var which = approved.Count == 1
            ? $"Die freigegebene Rechnung {approved[0]} muss"
            : $"Die {approved.Count} freigegebenen Rechnungen ({string.Join(", ", approved)}) müssen";
        return Ui.Confirm($"Bankverbindung bzw. Steuerdaten der Firma ändern sich. {which} danach erneut geprüft und freigegeben " +
                          "werden (sie stehen wieder auf „zur Prüfung“).\n\nJetzt speichern?");
    }

    /// <summary>Größte zulässige Briefbogen-Datei (vor dem Einlesen geprüft).</summary>
    public const long MaxTemplateBytes = 5 * 1024 * 1024;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void UploadTemplate()
    {
        if (!EnsureUnlocked()) return;
        if (Selected is null) { Ui.Info("Bitte die Firma zuerst speichern."); return; }
        var file = Ui.PickPdfFile();
        if (file is null) return;

        var name = Path.GetFileName(file);
        byte[] pdf;
        try
        {
            var size = new FileInfo(file).Length;
            if (size > MaxTemplateBytes)
            {
                Ui.Error($"Der Briefbogen „{name}“ ist zu groß ({(size / 1024d / 1024d).ToString("0.0", De.Culture)} MB). " +
                         "Erlaubt sind höchstens 5 MB – bitte die PDF-Datei verkleinern (z. B. Bilder mit geringerer Auflösung).");
                return;
            }
            pdf = File.ReadAllBytes(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.Error($"Die Datei konnte nicht gelesen werden:\n{ex.Message}");
            return;
        }

        TemplateCheckResult result;
        try
        {
            result = _services.Workflow.SaveTemplate(Selected.Id, name, pdf, _loaded?.RowVersion, out var rowVersion);
            if (rowVersion is not null) Advance(rowVersion);
        }
        catch (ConcurrencyConflictException) { OnConflict(); return; }
        catch (RecordDeletedException) { OnDeleted(); return; }
        if (!result.Accepted)
        {
            Ui.Error($"Der Briefbogen „{name}“ wurde nicht übernommen:\n\n• " + string.Join("\n• ", result.Errors));
            return;
        }

        TemplateInfo = $"Briefbogen: {name}";
        var notes = result.Notes.Count > 0 ? "\n\nHinweise:\n• " + string.Join("\n• ", result.Notes) : "";
        Ui.Info("Briefbogen gespeichert – bei der Prüfung wurden keine Hindernisse für PDF/A-3 gefunden." + notes +
                "\n\nIm Layout-Editor lässt sich prüfen, ob alle Blöcke an der richtigen Stelle stehen.");
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void RemoveTemplate()
    {
        if (!EnsureUnlocked()) return;
        if (Selected is null || _services.Senders.GetTemplate(Selected.Id) is null) return;
        if (!Ui.Confirm($"Briefbogen von „{Selected.ShortName}“ entfernen?\n\nNeue Rechnungen werden dann auf weißem Papier erzeugt. " +
                        "Bereits finalisierte Rechnungen bleiben unverändert.")) return;
        try
        {
            Advance(_services.Senders.RemoveTemplate(Selected.Id, _loaded?.RowVersion));
        }
        catch (ConcurrencyConflictException) { OnConflict(); return; }
        catch (RecordDeletedException) { OnDeleted(); return; }
        TemplateInfo = TemplateText(Selected.Id); // Bearbeitungsfelder nicht zurücksetzen
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void EditLayout()
    {
        if (!EnsureUnlocked()) return;
        if (Selected is null) { Ui.Info("Bitte die Firma zuerst speichern."); return; }
        var editor = new LayoutEditorViewModel(_services, Ui, _loaded ?? Selected);
        // Nur eigene Speicherungen übernehmen: Hat der Editor nach einem Konflikt neu geladen, enthält sein Stand fremde
        // Änderungen, die diese Felder nicht zeigen – dann meldet das nächste Speichern hier zu Recht einen Konflikt.
        editor.Saved += (_, rowVersion) =>
        {
            if (!editor.ReloadedAfterConflict && _loaded?.Id == editor.Sender.Id) Advance(rowVersion);
        };
        Ui.ShowLayoutEditor(editor);
    }
}
