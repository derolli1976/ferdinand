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

/// <summary>Ergebnis einer Vorschau: Datei (falls geschrieben) und Probleme, die das Finalisieren verhindern.</summary>
public sealed record PreviewResult(string? Path, IReadOnlyList<string> LayoutProblems);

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

    partial void OnSelectedRecipientChanged(Recipient? oldValue, Recipient? newValue)
    {
        var value = newValue;
        if (value is null || _loading) return;

        // Nach dem Öffnen eines Entwurfs ist nur die Id des bisherigen Empfängers bekannt
        var previous = oldValue ?? Recipients.FirstOrDefault(r => r.Id == RecipientId);
        if (previous is null || previous.Id != value.Id)
        {
            // Ansprechpartner und Lieferanschrift gehören zum bisherigen Kunden – nicht auf den neuen übertragen.
            // Ein eigener (abweichender) Ansprechpartner bleibt stehen.
            if (string.IsNullOrWhiteSpace(ContactPerson) || ContactPerson.Trim() == (previous?.DefaultContact ?? "").Trim())
                ContactPerson = value.DefaultContact ?? "";
            HasDeliveryAddress = false;
            DeliveryName = DeliveryStreet = DeliveryPostcode = DeliveryCity = "";
            DeliveryCountry = "DE";
        }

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

    /// <summary>Meldung, wenn Beträge den Zahlenbereich sprengen (statt des allgemeinen Fehlerdialogs).</summary>
    public const string AmountTooLarge = "Betrag zu groß – bitte Menge und Einzelpreis prüfen.";

    public void Recalculate()
    {
        var errors = new List<string>();
        var invoice = BuildInvoice(errors);
        try
        {
            Recalculate(invoice, errors);
        }
        catch (OverflowException)
        {
            // Sehr große Mengen/Preise: Summen nicht darstellbar – als Prüfmeldung zeigen, Status nicht „bereit“
            foreach (var line in Lines) line.LineTotal = "";
            Totals.Clear();
            Issues.Clear();
            foreach (var e in errors) Issues.Add(e);
            Issues.Add(AmountTooLarge);
        }
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(StatusText));
    }

    private void Recalculate(Invoice invoice, List<string> errors)
    {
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

        // erst vollständig prüfen, dann übernehmen – eine OverflowException darf keine halbe Liste hinterlassen
        var issues = new List<string>(errors);
        if (errors.Count == 0)
        {
            if (SelectedSender is null) issues.Add("Bitte eine Absendefirma wählen.");
            else issues.AddRange(InvoiceValidator.Validate(invoice, SelectedSender).Select(i => i.Message));
            if (_numberTaken) issues.Add($"Die Rechnungsnummer „{Number.Trim()}“ ist für diese Absendefirma bereits vergeben.");
            if (IsLinkedCorrection)
                issues.AddRange(CorrectionRules.Validate(invoice, _original, _priorCorrections).Select(i => i.Message));
        }
        // Überlauf/Überlappung aus der letzten Vorschau – verhindern das Finalisieren
        issues.AddRange(_layoutProblems);

        Issues.Clear();
        foreach (var issue in issues) Issues.Add(issue);
    }

    public Invoice BuildInvoice(List<string> errors)
    {
        // Alle Texte still von Steuerzeichen bereinigen (z. B. U+000B aus Word) – im XML nicht zulässig
        Address? delivery = HasDeliveryAddress
            ? new Address { Name = Text(DeliveryName), Street = Text(DeliveryStreet), Postcode = Text(DeliveryPostcode), City = Text(DeliveryCity), CountryCode = Text(DeliveryCountry).ToUpperInvariant() }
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
                    Name = Text(RecipientName), Line2 = Blank(RecipientLine2), Street = Text(RecipientStreet),
                    Postcode = Text(RecipientPostcode), City = Text(RecipientCity), CountryCode = Text(RecipientCountry).ToUpperInvariant(),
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

        static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();
        static string? Blank(string? s) => Text(s) is { Length: > 0 } t ? t : null;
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
        // Beim Speichern wird die Summe berechnet (Rechnungsliste) – zu große Beträge vorher abfangen
        try { InvoiceCalculator.Calculate(invoice.Lines); }
        catch (OverflowException) { errors.Add(AmountTooLarge); }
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
        CheckLayoutNow();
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
        var preview = RenderPreview();
        if (preview?.Path is null) return;
        ApplyLayoutProblems(preview.LayoutProblems);
        _ui.OpenFile(preview.Path);
    }

    [RelayCommand]
    private void ClearLine(LineViewModel? line) => line?.Clear();

    /// <summary>Momentaufnahme für die Vorschau (kann im Hintergrund gerendert werden).</summary>
    public Invoice? PreviewSnapshot() => SelectedSender is null ? null : BuildInvoice([]);

    /// <summary>Erzeugt die Vorschau-PDF in einer temporären Datei.</summary>
    public string? WritePreviewFile(Invoice? snapshot = null) => RenderPreview(snapshot)?.Path;

    /// <summary>
    /// Rendert die Vorschau (kann im Hintergrund laufen) und liefert die Layoutprobleme (Überlauf, Überlappung);
    /// <paramref name="writeFile"/> = <c>false</c> nur zur Prüfung. Übernehmen mit <see cref="ApplyLayoutProblems"/> (UI-Thread).
    /// </summary>
    public PreviewResult? RenderPreview(Invoice? snapshot = null, bool writeFile = true)
    {
        snapshot ??= PreviewSnapshot();
        if (snapshot is null) return null;
        var result = SelectedSender is { } sender
            ? _services.Workflow.Preview(snapshot, sender, _template, _layout)
            : _services.Workflow.Preview(snapshot);
        if (!writeFile) return new PreviewResult(null, result.Blocking);

        var dir = Path.Combine(Path.GetTempPath(), "ERechnung");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"vorschau-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, result.Pdf);
        return new PreviewResult(path, result.Blocking);
    }

    // Blockierende Layoutprobleme der letzten Vorschau – erscheinen in den Prüfmeldungen
    private IReadOnlyList<string> _layoutProblems = [];

    /// <summary>Layoutprobleme der Vorschau in die Prüfmeldungen übernehmen (UI-Thread).</summary>
    public void ApplyLayoutProblems(IReadOnlyList<string> problems)
    {
        if (problems.SequenceEqual(_layoutProblems)) return;
        _layoutProblems = problems;
        Recalculate();
    }

    /// <summary>Layout des aktuellen Stands sofort prüfen (vor dem Finalisieren, ohne auf die Vorschau zu warten).</summary>
    private void CheckLayoutNow()
    {
        try { ApplyLayoutProblems(RenderPreview(writeFile: false)?.LayoutProblems ?? []); }
        // „Betrag zu groß“ meldet Recalculate; andere Fehler (z. B. defekter Briefbogen) meldet das Finalisieren selbst
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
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
