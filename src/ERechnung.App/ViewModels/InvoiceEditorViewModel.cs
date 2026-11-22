using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ERechnung.App.Services;
using ERechnung.Core.Calculation;
using ERechnung.Core.Model;
using ERechnung.Core.Validation;
using ERechnung.Data;
using ERechnung.Output.Layout;

namespace ERechnung.App.ViewModels;

public sealed record Option<T>(T Value, string Label);

public sealed record TotalRow(string Label, string Amount, bool Bold = false);

/// <summary>Rechnungsmaske: Erfassen, live rechnen und prüfen, speichern, finalisieren.</summary>
public sealed partial class InvoiceEditorViewModel : ObservableObject
{
    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(IsDirty), nameof(Title), nameof(HasIssues), nameof(IsCorrectionText), nameof(StatusText),
    ];

    private readonly AppServices _services;
    private readonly IUiService _ui;
    private bool _loading;

    // Zwischenspeicher, damit nicht jeder Tastendruck die (ggf. entfernte) Datenbank abfragt
    private byte[]? _template;
    private LayoutConfig _layout = LayoutConfig.Default;
    private bool _numberTaken;

    public InvoiceEditorViewModel(AppServices services, IUiService ui, Invoice? existing = null)
    {
        _services = services;
        _ui = ui;
        Senders = services.Senders.List();
        Recipients = new ObservableCollection<Recipient>(services.Recipients.Search(null, 1000));
        RecentPaymentTerms = services.Invoices.RecentPaymentTerms();
        RecentFreeTexts = services.Invoices.RecentFreeTexts();
        RecentLines = services.Invoices.RecentLines();
        Lines = [new LineViewModel(1), new LineViewModel(2), new LineViewModel(3)];
        foreach (var line in Lines)
            line.PropertyChanged += (_, e) => { if (e.PropertyName is not (nameof(LineViewModel.LineTotal) or nameof(LineViewModel.Suggestion))) Changed(); };

        _loading = true;
        if (existing is null)
        {
            var today = DateTime.Today;
            InvoiceDate = today;
            ServiceDate = today;
            SelectedSender = Senders.FirstOrDefault();
        }
        else
        {
            Load(existing);
        }
        _loading = false;
        IsDirty = false;
        Recalculate();
    }

    // ------------------------------------------------------------------ Auswahllisten

    public IReadOnlyList<SenderCompany> Senders { get; }
    public ObservableCollection<Recipient> Recipients { get; }
    public IReadOnlyList<string> RecentPaymentTerms { get; }
    public IReadOnlyList<string> RecentFreeTexts { get; }
    public IReadOnlyList<LineSuggestion> RecentLines { get; }
    public IReadOnlyList<UnitOfMeasure> UnitOptions => Units.All;
    public IReadOnlyList<Option<TaxCategory>> TaxCategoryOptions { get; } =
        Enum.GetValues<TaxCategory>().Select(c => new Option<TaxCategory>(c, TaxTexts.Label(c))).ToList();
    public IReadOnlyList<string> TaxRateOptions { get; } = ["19", "7"];

    public ObservableCollection<LineViewModel> Lines { get; }
    public ObservableCollection<TotalRow> Totals { get; } = [];
    public ObservableCollection<string> Issues { get; } = [];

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
    /// <summary>Erläuterung zur Korrektur (Restbetrag bzw. Storno-Hinweis) für die Maske.</summary>
    public string CorrectionHint { get; private set; } = "";

    // Ursprungsrechnung und bisherige Korrekturen – einmal geladen, für die Live-Prüfung
    private Invoice? _original;
    private IReadOnlyList<Invoice> _priorCorrections = [];

    [ObservableProperty] public partial SenderCompany? SelectedSender { get; set; }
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

    // ------------------------------------------------------------------ Empfänger

    [ObservableProperty] public partial Recipient? SelectedRecipient { get; set; }
    public long? RecipientId { get; private set; }
    [ObservableProperty] public partial string RecipientName { get; set; } = "";
    [ObservableProperty] public partial string RecipientLine2 { get; set; } = "";
    [ObservableProperty] public partial string RecipientStreet { get; set; } = "";
    [ObservableProperty] public partial string RecipientPostcode { get; set; } = "";
    [ObservableProperty] public partial string RecipientCity { get; set; } = "";
    [ObservableProperty] public partial string RecipientCountry { get; set; } = "DE";
    [ObservableProperty] public partial string RecipientVatId { get; set; } = "";
    [ObservableProperty] public partial string RecipientEmail { get; set; } = "";
    /// <summary>Empfänger beim Speichern im Stamm anlegen bzw. aktualisieren.</summary>
    [ObservableProperty] public partial bool SaveRecipient { get; set; } = true;

    [ObservableProperty] public partial bool HasDeliveryAddress { get; set; }
    [ObservableProperty] public partial string DeliveryName { get; set; } = "";
    [ObservableProperty] public partial string DeliveryStreet { get; set; } = "";
    [ObservableProperty] public partial string DeliveryPostcode { get; set; } = "";
    [ObservableProperty] public partial string DeliveryCity { get; set; } = "";
    [ObservableProperty] public partial string DeliveryCountry { get; set; } = "DE";

    // ------------------------------------------------------------------ Zustand

    [ObservableProperty] public partial bool IsDirty { get; set; }

    public string Title => InvoiceId is null ? "Neue Rechnung" : $"{IsCorrectionText} {Number}".TrimEnd() + " (Entwurf)";
    public bool HasIssues => Issues.Count > 0;
    public string IsCorrectionText => CorrectionTexts.Title(IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice, IsCancellation);
    public string StatusText => HasIssues ? $"{Issues.Count} Hinweis(e) – noch nicht finalisierbar" : "Bereit zum Finalisieren";

    /// <summary>Die Vorschau sollte neu erzeugt werden (Fenster entprellt).</summary>
    public event EventHandler? PreviewRequested;
    /// <summary>Das Fenster soll geschlossen werden (Ergebnis: gespeichert/finalisiert).</summary>
    public event EventHandler<bool>? CloseRequested;

    partial void OnSelectedSenderChanged(SenderCompany? value)
    {
        (_template, _layout) = value is null ? (null, LayoutConfig.Default) : _services.Workflow.LoadTemplate(value.Id);
        UpdateNumberTaken();
    }

    partial void OnNumberChanged(string value) => UpdateNumberTaken();

    private void UpdateNumberTaken() =>
        _numberTaken = SelectedSender is not null && !string.IsNullOrWhiteSpace(Number)
                       && _services.Invoices.NumberExists(SelectedSender.Id, Number);

    partial void OnSelectedRecipientChanged(Recipient? value)
    {
        if (value is null || _loading) return;
        RecipientId = value.Id;
        var a = value.Address;
        RecipientName = a.Name;
        RecipientLine2 = a.Line2 ?? "";
        RecipientStreet = a.Street;
        RecipientPostcode = a.Postcode;
        RecipientCity = a.City;
        RecipientCountry = a.CountryCode;
        RecipientVatId = value.VatId ?? "";
        RecipientEmail = value.ElectronicAddress ?? "";
        if (string.IsNullOrWhiteSpace(ContactPerson)) ContactPerson = value.DefaultContact ?? "";
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && !DerivedProperties.Contains(name)) Changed();
        if (e.PropertyName is nameof(IsCorrection)) OnPropertyChanged(nameof(IsCorrectionText));
    }

    private void Changed()
    {
        if (_loading) return;
        IsDirty = true;
        Recalculate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ Rechnen und prüfen

    public void Recalculate()
    {
        var errors = new List<string>();
        var invoice = BuildInvoice(errors);
        var calc = InvoiceCalculator.Calculate(invoice.Lines);

        int index = 0;
        foreach (var line in Lines)
            line.LineTotal = line.IsEmpty || index >= calc.Lines.Count ? "" : De.Euro(calc.Lines[index++].Gross);

        Totals.Clear();
        var sGroups = calc.TaxBreakdowns.Where(t => t.Category == TaxCategory.S).ToList();
        if (calc.RoundingAmount == 0m)
        {
            Totals.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: false), De.Euro(calc.DuePayable), true));
            foreach (var t in sGroups) Totals.Add(new($"darin {De.Number(t.Rate)} % USt", De.Euro(t.Tax)));
            if (sGroups.Count > 0) Totals.Add(new("Nettobetrag", De.Euro(calc.NetTotal)));
        }
        else
        {
            Totals.Add(new("Nettobetrag", De.Euro(calc.NetTotal)));
            foreach (var t in sGroups) Totals.Add(new($"zzgl. {De.Number(t.Rate)} % USt", De.Euro(t.Tax)));
            Totals.Add(new("Rundungsdifferenz", De.Euro(calc.RoundingAmount)));
            Totals.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: true), De.Euro(calc.DuePayable), true));
        }

        Issues.Clear();
        foreach (var e in errors) Issues.Add(e);
        if (errors.Count == 0)
        {
            if (SelectedSender is null) Issues.Add("Bitte eine Absendefirma wählen.");
            else foreach (var issue in InvoiceValidator.Validate(invoice, SelectedSender)) Issues.Add(issue.Message);
            if (_numberTaken) Issues.Add($"Die Rechnungsnummer „{Number.Trim()}“ ist für diese Absendefirma bereits vergeben.");
            if (IsLinkedCorrection)
                foreach (var issue in CorrectionRules.Validate(invoice, _original, _priorCorrections)) Issues.Add(issue.Message);
        }
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(StatusText));
    }

    public Invoice BuildInvoice(List<string> errors)
    {
        Address? delivery = HasDeliveryAddress
            ? new Address { Name = DeliveryName.Trim(), Street = DeliveryStreet.Trim(), Postcode = DeliveryPostcode.Trim(), City = DeliveryCity.Trim(), CountryCode = DeliveryCountry.Trim().ToUpperInvariant() }
            : null;

        return new Invoice
        {
            Id = InvoiceId ?? 0,
            Kind = IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice,
            SenderId = SelectedSender?.Id ?? 0,
            RecipientId = RecipientId,
            Recipient = new Recipient
            {
                Id = RecipientId ?? 0,
                Address = new Address
                {
                    Name = RecipientName.Trim(), Line2 = Blank(RecipientLine2), Street = RecipientStreet.Trim(),
                    Postcode = RecipientPostcode.Trim(), City = RecipientCity.Trim(), CountryCode = RecipientCountry.Trim().ToUpperInvariant(),
                },
                VatId = Blank(RecipientVatId),
                ElectronicAddress = Blank(RecipientEmail),
                DefaultContact = Blank(ContactPerson),
            },
            DeliveryAddress = delivery,
            Number = Blank(Number),
            InvoiceDate = De.ToDateOnly(InvoiceDate) ?? DateOnly.FromDateTime(DateTime.Today),
            ServiceDate = UseServicePeriod ? null : De.ToDateOnly(ServiceDate),
            ServicePeriodStart = UseServicePeriod ? De.ToDateOnly(ServicePeriodStart) : null,
            ServicePeriodEnd = UseServicePeriod ? De.ToDateOnly(ServicePeriodEnd) : null,
            DueDate = De.ToDateOnly(DueDate),
            OrderNumber = Blank(OrderNumber),
            BuyerReference = Blank(BuyerReference),
            ContactPerson = Blank(ContactPerson),
            CorrectedInvoiceId = IsCorrection ? CorrectedInvoiceId : null,
            IsCancellation = IsCorrection && IsCancellation,
            CorrectedInvoiceNumber = IsCorrection ? Blank(CorrectedInvoiceNumber) : null,
            CorrectedInvoiceDate = IsCorrection ? De.ToDateOnly(CorrectedInvoiceDate) : null,
            PaymentTerms = Blank(PaymentTerms),
            FreeText = Blank(FreeText),
            Lines = Lines.Select(l => l.ToModel(errors)).OfType<InvoiceLine>().ToList(),
        };

        static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    // ------------------------------------------------------------------ Befehle

    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>Speichert den Entwurf; <c>false</c> bei Eingabefehlern.</summary>
    public bool TrySave()
    {
        var errors = new List<string>();
        var invoice = BuildInvoice(errors);
        if (SelectedSender is null) errors.Add("Bitte eine Absendefirma wählen.");
        if (errors.Count > 0)
        {
            _ui.Error("Speichern nicht möglich:\n• " + string.Join("\n• ", errors));
            return false;
        }

        if (SaveRecipient && !string.IsNullOrWhiteSpace(invoice.Recipient.Address.Name))
        {
            var recipient = invoice.Recipient;
            // Nur aktualisieren, wenn der verknüpfte Stammsatz noch derselbe Empfänger ist (gleicher Name).
            // Wurde z. B. nach "Duplizieren" ein anderer Kunde eingetragen, entsteht ein neuer Stammsatz –
            // der ursprüngliche bleibt unverändert.
            var linked = RecipientId is long id ? _services.Recipients.Get(id) : null;
            if (linked is not null && SameName(linked.Address.Name, recipient.Address.Name))
                _services.Recipients.Update(recipient with { Id = linked.Id });
            else
                RecipientId = _services.Recipients.Insert(recipient with { Id = 0 });
            invoice = invoice with { RecipientId = RecipientId, Recipient = recipient with { Id = RecipientId ?? 0 } };
        }

        if (InvoiceId is null)
            InvoiceId = _services.Invoices.CreateDraft(invoice);
        else
            _services.Invoices.UpdateDraft(invoice with { Id = InvoiceId.Value });

        IsDirty = false;
        OnPropertyChanged(nameof(Title));
        return true;
    }

    [RelayCommand]
    private void SaveAndClose()
    {
        if (TrySave()) CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void FinalizeInvoice()
    {
        if (!TrySave()) return;
        Recalculate();
        if (HasIssues)
        {
            _ui.Error("Die Rechnung kann noch nicht finalisiert werden:\n• " + string.Join("\n• ", Issues));
            return;
        }
        if (!_ui.Confirm($"{IsCorrectionText} {Number} jetzt finalisieren?\n\n" +
                         "Dabei wird die E-Rechnung (PDF/A-3 mit ZUGFeRD-XML) erzeugt und schreibgeschützt abgelegt. " +
                         "Danach kann sie nicht mehr geändert werden – Änderungen nur noch per Rechnungskorrektur."))
            return;

        var result = _services.Workflow.Finalize(InvoiceId!.Value);
        if (!result.Success)
        {
            _ui.Error("Nicht finalisiert:\n• " + string.Join("\n• ", result.Issues.Select(i => i.Message)));
            return;
        }

        var warnings = result.Warnings.Count > 0 ? "\n\nHinweise:\n• " + string.Join("\n• ", result.Warnings) : "";
        if (_ui.Confirm($"Finalisiert und abgelegt:\n{result.PdfPath}{warnings}\n\nPDF jetzt öffnen?"))
            _ui.OpenFile(result.PdfPath!);
        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void OpenPreviewExternal()
    {
        var path = WritePreviewFile();
        if (path is not null) _ui.OpenFile(path);
    }

    [RelayCommand]
    private void ClearLine(LineViewModel? line) => line?.Clear();

    /// <summary>Momentaufnahme für die Vorschau (kann im Hintergrund gerendert werden).</summary>
    public Invoice? PreviewSnapshot() => SelectedSender is null ? null : BuildInvoice([]);

    /// <summary>Erzeugt die Vorschau-PDF in einer temporären Datei.</summary>
    public string? WritePreviewFile(Invoice? snapshot = null)
    {
        snapshot ??= PreviewSnapshot();
        if (snapshot is null) return null;
        var result = SelectedSender is { } sender
            ? _services.Workflow.Preview(snapshot, sender, _template, _layout)
            : _services.Workflow.Preview(snapshot);
        var dir = Path.Combine(Path.GetTempPath(), "ERechnung");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"vorschau-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, result.Pdf);
        return path;
    }

    // ------------------------------------------------------------------ Laden

    private void Load(Invoice inv)
    {
        InvoiceId = inv.Id;
        SelectedSender = Senders.FirstOrDefault(s => s.Id == inv.SenderId);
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
        ContactPerson = inv.ContactPerson ?? "";
        PaymentTerms = inv.PaymentTerms ?? "";
        FreeText = inv.FreeText ?? "";

        RecipientId = inv.RecipientId;
        var a = inv.Recipient.Address;
        RecipientName = a.Name;
        RecipientLine2 = a.Line2 ?? "";
        RecipientStreet = a.Street;
        RecipientPostcode = a.Postcode;
        RecipientCity = a.City;
        RecipientCountry = a.CountryCode;
        RecipientVatId = inv.Recipient.VatId ?? "";
        RecipientEmail = inv.Recipient.ElectronicAddress ?? "";

        if (inv.DeliveryAddress is { } d)
        {
            HasDeliveryAddress = true;
            DeliveryName = d.Name; DeliveryStreet = d.Street; DeliveryPostcode = d.Postcode; DeliveryCity = d.City; DeliveryCountry = d.CountryCode;
        }

        for (int i = 0; i < Lines.Count; i++)
        {
            if (i < inv.Lines.Count) Lines[i].Load(inv.Lines[i]);
            else Lines[i].Clear();
        }
    }

    private static bool SameName(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
