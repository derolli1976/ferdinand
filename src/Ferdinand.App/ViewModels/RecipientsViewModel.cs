using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Data;
using static Ferdinand.App.ViewModels.InputText;

namespace Ferdinand.App.ViewModels;

/// <summary>Wiederverwendbare Rechnungsempfänger.</summary>
public sealed partial class RecipientsViewModel : MasterDetailViewModel<Recipient>
{
    private static readonly HashSet<string> EditFields =
    [
        nameof(CustomerNumber), nameof(Name), nameof(Line2), nameof(Street), nameof(Postcode), nameof(City), nameof(CountryCode),
        nameof(VatId), nameof(DefaultContact), nameof(Email),
    ];

    private readonly AppServices _services;

    public RecipientsViewModel(AppServices services, IUiService ui) : base(ui, services.Settings, EditFields, r => r.Id)
    {
        _services = services;
        Load();
    }

    protected override string GuardLabel => Name;

    protected override HistoryViewModel LoadHistory(Recipient item) =>
        HistoryViewModel.Load(_services.Audit, Data.AuditEntity.Recipient, item.Id);

    /// <summary>Bezeichnung des gespeicherten Empfängers für Konfliktmeldungen.</summary>
    private string Subject => $"Der Empfänger „{Selected?.Address.Name ?? Name}“";

    /// <summary>Suche; bei ungespeicherten Änderungen wird vorher gefragt.</summary>
    public string Search
    {
        get => _search;
        set
        {
            value ??= "";
            if (_search == value) return;
            if (!Guard.ConfirmLeave(TrySave)) { Guard.Revert(() => OnPropertyChanged(nameof(Search))); return; }
            if (!SetProperty(ref _search, value)) return;
            // Setter einer Bindung: WPF finge die Ausnahme still ab, die Liste passte dann nicht zur Suche
            try
            {
                Load();
            }
            catch (Exception ex) when (DatabaseMessages.IsAccessFailure(ex))
            {
                Ui.Error(DatabaseMessages.AccessFailed(_services.Settings, ex) + "\n\nDie Liste zeigt noch den Stand vor der Suche.");
            }
        }
    }
    private string _search = "";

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

    protected override void OnSelectedChanged(Recipient? value)
    {
        IsNew = false;
        using var _ = Guard.Fill();
        var r = value ?? new Recipient();
        CustomerNumber = r.CustomerNumber ?? "";
        Name = r.Address.Name; Line2 = r.Address.Line2 ?? ""; Street = r.Address.Street; Postcode = r.Address.Postcode;
        City = r.Address.City; CountryCode = r.Address.CountryCode; VatId = r.VatId ?? "";
        DefaultContact = r.DefaultContact ?? ""; Email = r.ElectronicAddress ?? "";
    }

    /// <summary>Liste zur Suche neu laden; Auswahl: der Empfänger <paramref name="selectId"/>, sonst keiner.</summary>
    public void Load(long? selectId = null)
    {
        Reload(_services.Recipients.Search(Search, 1000), () => Items.FirstOrDefault(r => r.Id == selectId));
        if (Selected is null && !IsNew) IsDirty = false; // Felder gehören zu keinem Datensatz mehr
    }

    [RelayCommand]
    private void New()
    {
        if (!Guard.ConfirmLeave(TrySave)) return;
        Selected = null;
        // ausdrücklich leeren: war schon nichts markiert, ändert „Selected = null“ nichts, und verworfene Eingaben
        // (Rückfrage mit „Nein“) stünden sonst im neuen Empfänger
        OnSelectedChanged(null);
        IsNew = true;
    }

    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>Speichert den Empfänger; <c>false</c> bei Eingabefehlern.</summary>
    public override bool TrySave()
    {
        if (string.IsNullOrWhiteSpace(Name)) { Ui.Error("Name fehlt."); return false; }
        if (!IsoCountries.IsValid(CountryCode.Trim().ToUpperInvariant())) { Ui.Error("Ländercode ist ungültig (z. B. DE)."); return false; }
        if (!string.IsNullOrWhiteSpace(VatId) && !VatIdFormat.IsValid(VatId)) { Ui.Error(VatIdHint); return false; }
        var id = IsNew ? 0 : Selected?.Id ?? 0;
        var number = CustomerNumbers.Normalize(CustomerNumber);
        if (CustomerNumbers.Problem(number) is { } problem) { Ui.Error(problem); return false; }
        if (_services.Recipients.GetByCustomerNumber(number) is { } owner && owner.Id != id)
        {
            Ui.Error($"Die Kundennummer „{number}“ gehört schon zu „{owner.Address.Name}“.");
            return false;
        }
        var model = new Recipient
        {
            Id = id,
            CustomerNumber = number,
            Address = new Address
            {
                Name = Text(Name), Line2 = OrNull(Line2), Street = Text(Street), Postcode = Text(Postcode), City = Text(City),
                CountryCode = Text(CountryCode).ToUpperInvariant(),
            },
            VatId = VatIdOrNull(VatId), DefaultContact = OrNull(DefaultContact), ElectronicAddress = OrNull(Email),
            // erwarteter Stand: wie geladen (nach dem eigenen Speichern wird die Liste neu geladen)
            RowVersion = id == 0 ? null : Selected?.RowVersion,
        };
        try
        {
            if (model.Id == 0) id = _services.Recipients.Insert(model);
            else _services.Recipients.Update(model);
        }
        catch (CustomerNumberInUseException ex)
        {
            Ui.Error(ex.Message);
            return false;
        }
        catch (ConcurrencyConflictException)
        {
            // nie überschreiben: neu laden (eigene Änderungen verwerfen) oder weiter bearbeiten
            if (EditConflict.AskReload(Ui, Subject))
            {
                IsDirty = false;
                Load(id);
            }
            return false;
        }
        catch (RecordDeletedException)
        {
            EditConflict.ReportDeleted(Ui, Subject);
            IsDirty = false;
            IsNew = false;
            Load();
            return false;
        }
        IsDirty = false;
        IsNew = false;
        Load(id);
        return true;
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        if (!Ui.Confirm($"Empfänger „{Selected.Address.Name}“ aus dem Stamm löschen?\n\nBestehende Rechnungen behalten ihre Empfängerdaten.")) return;
        _services.Recipients.Delete(Selected.Id);
        IsDirty = false; // gelöschter Datensatz – nichts mehr zu speichern
        Load();
    }
}
