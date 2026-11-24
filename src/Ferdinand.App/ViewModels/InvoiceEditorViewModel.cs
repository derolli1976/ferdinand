using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Data;
using Ferdinand.Output.Layout;

namespace Ferdinand.App.ViewModels;

public sealed record Option<T>(T Value, string Label);

public sealed record TotalRow(string Label, string Amount, bool Bold = false);

/// <summary>Ergebnis einer Vorschau: Datei (falls geschrieben) und Probleme, die das Finalisieren verhindern.</summary>
public sealed record PreviewResult(string? Path, IReadOnlyList<string> LayoutProblems);

/// <summary>Rechnungsmaske: Erfassen, live rechnen und prüfen, speichern, finalisieren.</summary>
public sealed partial class InvoiceEditorViewModel : ObservableObject
{
    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(IsDirty), nameof(Title), nameof(HasIssues), nameof(HasWarnings), nameof(IsCorrectionText), nameof(StatusText),
        nameof(CanAddLine), nameof(RecentLines), nameof(PriceModeHint),
    ];

    private readonly AppServices _services;
    private readonly IUiService _ui;
    private bool _loading;

    // Zwischenspeicher, damit nicht jeder Tastendruck die (ggf. entfernte) Datenbank abfragt
    private byte[]? _template;
    private LayoutConfig _layout = LayoutConfig.Default;
    private ValidationIssue? _numberIssue;

    public InvoiceEditorViewModel(AppServices services, IUiService ui, Invoice? existing = null)
    {
        _services = services;
        _ui = ui;
        Senders = services.Senders.List();
        Recipients = new ObservableCollection<Recipient>(services.Recipients.Search(null, 1000));
        RecentPaymentTerms = services.Invoices.RecentPaymentTerms();
        RecentFreeTexts = services.Invoices.RecentFreeTexts();
        _allRecentLines = services.Invoices.RecentLines();
        Lines = [new LineViewModel(1), new LineViewModel(2), new LineViewModel(3)];
        foreach (var line in Lines)
            line.PropertyChanged += (_, e) =>
            {
                // vor Changed(): die Preisart-Warnung hängt davon ab, in welcher Preisart der Preis eingegeben wurde
                if (e.PropertyName is nameof(LineViewModel.Price) && !_loading && !_shiftingLines) NotePriceEntered(line);
                // Ein- und Ausblenden allein ist keine Änderung der Rechnung
                if (e.PropertyName is not (nameof(LineViewModel.LineTotal) or nameof(LineViewModel.Suggestion) or nameof(LineViewModel.IsShown))) Changed();
            };

        _loading = true;
        if (existing is null)
        {
            var today = DateTime.Today;
            InvoiceDate = today;
            ServiceDate = today;
            SelectedSender = Senders.FirstOrDefault();
            PriceMode = SelectedSender?.PriceMode ?? PriceMode.Gross;
        }
        else
        {
            Load(existing);
        }
        _loading = false;
        foreach (var line in Lines) NotePriceEntered(line); // gespeicherte Preise gelten in der gespeicherten Preisart
        IsDirty = false;
        CheckNumber(recalculate: false);
        Recalculate();
    }

    // ------------------------------------------------------------------ Auswahllisten

    public IReadOnlyList<SenderCompany> Senders { get; }
    public ObservableCollection<Recipient> Recipients { get; }
    public IReadOnlyList<string> RecentPaymentTerms { get; }
    public IReadOnlyList<string> RecentFreeTexts { get; }
    private readonly IReadOnlyList<LineSuggestion> _allRecentLines;
    /// <summary>Frühere Positionen in der Preisart dieser Rechnung (Preise anderer Preisart würden falsch übernommen).</summary>
    public IReadOnlyList<LineSuggestion> RecentLines => _allRecentLines.Where(l => l.PriceMode == PriceMode).ToList();
    public IReadOnlyList<UnitOfMeasure> UnitOptions => Units.All;
    public IReadOnlyList<Option<TaxCategory>> TaxCategoryOptions { get; } =
        Enum.GetValues<TaxCategory>().Select(c => new Option<TaxCategory>(c, TaxTexts.Label(c))).ToList();
    public IReadOnlyList<string> TaxRateOptions { get; } = ["19", "7"];

    public ObservableCollection<LineViewModel> Lines { get; }
    public ObservableCollection<TotalRow> Totals { get; } = [];
    /// <summary>Fehler – verhindern das Finalisieren.</summary>
    public ObservableCollection<string> Issues { get; } = [];
    /// <summary>Hinweise (<see cref="IssueSeverity.Warning"/>) – blockieren nicht, werden vor dem Finalisieren bestätigt.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Zusätzliche Prüfungen (nur für Tests, z. B. um einen Hinweis zu erzeugen).</summary>
    internal Func<Invoice, IEnumerable<ValidationIssue>>? ExtraChecks { get; set; }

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
    /// <summary>Korrekturen zu einer Rechnung dieses Programms gehen immer an deren Empfänger.</summary>
    public bool CanChangeRecipient => !IsLinkedCorrection;
    /// <summary>Erläuterung zur Korrektur (Restbetrag bzw. Storno-Hinweis) für die Maske.</summary>
    public string CorrectionHint { get; private set; } = "";

    // Ursprungsrechnung und bisherige Korrekturen – einmal geladen, für die Live-Prüfung
    private Invoice? _original;
    private IReadOnlyList<Invoice> _priorCorrections = [];

    [ObservableProperty] public partial SenderCompany? SelectedSender { get; set; }

    /// <summary>
    /// Preisart der Einzelpreise: bei neuen Rechnungen und beim Wechsel der Absendefirma deren Einstellung; ein geöffneter
    /// Entwurf behält seine gespeicherte Preisart; Korrekturen mit Bezug die der Ursprungsrechnung (Plan Abschnitt 24).
    /// </summary>
    [ObservableProperty] public partial PriceMode PriceMode { get; set; } = PriceMode.Gross;

    /// <summary>
    /// Preisart, in der der Einzelpreis jeder Position eingegeben (bzw. gespeichert) wurde. Weicht sie nach einem
    /// Wechsel der Absendefirma von <see cref="PriceMode"/> ab, erscheint die Preisart-Warnung – bis der Preis neu
    /// eingegeben, die Position geleert oder zur ursprünglichen Preisart zurückgewechselt wird.
    /// </summary>
    private readonly Dictionary<LineViewModel, PriceMode> _priceEnteredIn = [];

    // Beim Nachrücken der Positionen (RemoveLine) gilt ein kopierter Preis nicht als neu eingegeben
    private bool _shiftingLines;

    private void NotePriceEntered(LineViewModel line)
    {
        if (string.IsNullOrWhiteSpace(line.Price)) _priceEnteredIn.Remove(line);
        else _priceEnteredIn[line] = PriceMode;
    }

    /// <summary>Die Preisart wurde durch einen Wechsel der Absendefirma umgestellt, nachdem schon Preise erfasst waren.</summary>
    private bool PriceModeSwitched =>
        _priceEnteredIn.Any(p => p.Value != PriceMode && !string.IsNullOrWhiteSpace(p.Key.Price));

    /// <summary>Hinweis über den Positionen, z. B. „Einzelpreise netto (zzgl. USt)“.</summary>
    public string PriceModeHint => PriceMode == PriceMode.Net
        ? "Einzelpreise netto – die Umsatzsteuer wird aufgeschlagen."
        : "Einzelpreise brutto – die Umsatzsteuer ist enthalten.";

    partial void OnPriceModeChanged(PriceMode value)
    {
        foreach (var line in Lines) line.PriceMode = value;
        OnPropertyChanged(nameof(RecentLines));
        OnPropertyChanged(nameof(PriceModeHint));
    }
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
    /// <summary>Verknüpfter Stammsatz – maßgeblich für „aktualisieren oder neu anlegen“ (nicht der Name).</summary>
    public long? RecipientId { get; private set; }
    /// <summary>
    /// Kundennummer. Bei einem verknüpften Kunden dessen Nummer; eine eingetippte vorhandene Nummer übernimmt diesen
    /// Kunden (die Maske bindet beim Verlassen des Feldes). Ohne Verknüpfung: eigene Nummer für den neuen Kunden,
    /// leer = automatisch beim Speichern.
    /// </summary>
    [ObservableProperty] public partial string RecipientCustomerNumber { get; set; } = "";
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
    public bool HasWarnings => Warnings.Count > 0;
    public string IsCorrectionText => CorrectionTexts.Title(IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice, IsCancellation);
    public string StatusText =>
        HasIssues ? $"{Issues.Count} Fehler – noch nicht finalisierbar"
        : HasWarnings ? $"Bereit zum Finalisieren – {Warnings.Count} Hinweis(e) prüfen"
        : "Bereit zum Finalisieren";

    /// <summary>Die Vorschau sollte neu erzeugt werden (Fenster entprellt).</summary>
    public event EventHandler? PreviewRequested;
    /// <summary>Das Fenster soll geschlossen werden (Ergebnis: gespeichert/finalisiert).</summary>
    public event EventHandler<bool>? CloseRequested;

    partial void OnSelectedSenderChanged(SenderCompany? value)
    {
        (_template, _layout) = value is null ? (null, LayoutConfig.Default) : _services.Workflow.LoadTemplate(value.Id);
        // Wechsel der Firma durch den Benutzer: deren Preisart übernehmen (beim Laden bleibt die gespeicherte)
        // Schon erfasste Preise behalten ihre Preisart → Warnung (PriceModeWarnings), bis sie neu eingegeben sind
        if (!_loading && value is not null && !IsLinkedCorrection && value.PriceMode != PriceMode)
            PriceMode = value.PriceMode;
        CheckNumber(recalculate: false);
    }

    // Nicht bei jedem Tastendruck die Datenbank fragen: Das Fenster ruft CheckNumber entprellt auf (mit der Vorschau)
    partial void OnNumberChanged(string value) => _numberIssue = null;

    /// <summary>
    /// Prüft, ob die Rechnungsnummer für die Absendefirma schon vergeben ist oder denselben Dateinamen in der Ablage
    /// ergibt wie eine andere Rechnung (Datenbankabfrage). Wird entprellt nach Eingaben, beim Wechsel der
    /// Absendefirma und vor dem Finalisieren aufgerufen.
    /// </summary>
    public void CheckNumber(bool recalculate = true)
    {
        var issue = SelectedSender is null || string.IsNullOrWhiteSpace(Number) || InvoiceDate is null
            ? null
            : _services.Workflow.NumberIssue(SelectedSender, new Invoice
            {
                Id = InvoiceId ?? 0, SenderId = SelectedSender.Id, Number = Number,
                InvoiceDate = DateOnly.FromDateTime(InvoiceDate.Value),
            });
        if (issue?.Message == _numberIssue?.Message) return;
        _numberIssue = issue;
        if (recalculate && !_loading) Recalculate();
    }

    partial void OnSelectedRecipientChanged(Recipient? oldValue, Recipient? newValue)
    {
        if (newValue is null || _loading || _syncingSelection) return;
        // Bisheriger Kunde ist der verknüpfte (die Auswahl kann z. B. nach dem Öffnen noch leer sein)
        ApplyRecipient(Recipients.FirstOrDefault(r => r.Id == RecipientId) ?? oldValue, newValue);
    }

    // Auswahl „Aus Stamm“ nur nachführen (nach Speichern/Nummerneingabe), ohne Felder zu überschreiben
    private bool _syncingSelection;

    private void SyncSelection(Recipient? item)
    {
        _syncingSelection = true;
        try { SelectedRecipient = item; }
        finally { _syncingSelection = false; }
    }

    /// <summary>Übernimmt einen Stammkunden in die Empfängerfelder und verknüpft die Rechnung mit ihm.</summary>
    private void ApplyRecipient(Recipient? previous, Recipient value)
    {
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
        SetCustomerNumber(value.CustomerNumber);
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

    private bool _settingNumber;

    private void SetCustomerNumber(string? number)
    {
        _settingNumber = true;
        try { RecipientCustomerNumber = number ?? ""; }
        finally { _settingNumber = false; }
    }

    internal const string UnknownNumberWhileLinked =
        "Die Kundennummer „{0}“ gibt es noch nicht. Die Nummer eines vorhandenen Kunden lässt sich unter „Stammdaten → Empfänger…“ ändern; " +
        "für einen anderen, neuen Kunden bitte „Neuer Kunde“ wählen.";

    partial void OnRecipientCustomerNumberChanged(string value)
    {
        if (_loading || _settingNumber) return;
        var number = CustomerNumbers.Normalize(value);
        var linked = RecipientId is long id ? _services.Recipients.Get(id) : null;
        if (linked is not null && (number is null || CustomerNumbers.Same(number, linked.CustomerNumber)))
        {
            SetCustomerNumber(linked.CustomerNumber); // geleert oder unverändert: bleibt beim verknüpften Kunden
            return;
        }
        if (number is null) return;

        if (_services.Recipients.GetByCustomerNumber(number) is { } match)
        {
            // Vorhandene Nummer: diesen Kunden übernehmen (wie die Auswahl aus dem Stamm) – direkt, denn ist er in der
            // Auswahl schon markiert, löst das Setzen der Auswahl nichts aus
            ApplyRecipient(linked is null ? null : Recipients.FirstOrDefault(r => r.Id == linked.Id) ?? linked, match);
            SyncSelection(ShowInList(match));
        }
        else if (linked is not null)
        {
            _ui.Info(string.Format(De.Culture, UnknownNumberWhileLinked, number));
            SetCustomerNumber(linked.CustomerNumber);
        }
        // sonst: eigene Nummer für den neuen Kunden (geprüft beim Speichern)
    }

    /// <summary>Stand des Kunden in der Auswahlliste aktualisieren bzw. einfügen; liefert den Listeneintrag.</summary>
    private Recipient ShowInList(Recipient recipient)
    {
        _syncingSelection = true; // ersetzt die Liste den markierten Eintrag, setzt WPF die Auswahl kurz auf null
        try
        {
            var index = Recipients.ToList().FindIndex(r => r.Id == recipient.Id);
            if (index < 0) Recipients.Insert(0, recipient);
            else if (!Equals(Recipients[index], recipient)) Recipients[index] = recipient;
            return Recipients[Math.Max(index, 0)];
        }
        finally { _syncingSelection = false; }
    }

    /// <summary>Löst die Verknüpfung zum bisherigen Kunden und leert die Empfängerfelder (neuer Kunde).</summary>
    [RelayCommand(CanExecute = nameof(CanChangeRecipient))]
    private void NewRecipient()
    {
        if (!CanChangeRecipient) return;
        RecipientId = null;
        SelectedRecipient = null;
        SetCustomerNumber(null);
        RecipientName = RecipientLine2 = RecipientStreet = RecipientPostcode = RecipientCity = RecipientVatId = RecipientEmail = "";
        RecipientCountry = "DE";
        ContactPerson = "";
        HasDeliveryAddress = false;
        DeliveryName = DeliveryStreet = DeliveryPostcode = DeliveryCity = "";
        DeliveryCountry = "DE";
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && !DerivedProperties.Contains(name)) Changed();
        if (e.PropertyName is nameof(IsCorrection)) OnPropertyChanged(nameof(IsCorrectionText));
    }

    private void Changed()
    {
        if (_loading || _syncingSelection) return;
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
            Warnings.Clear();
            foreach (var e in errors) Issues.Add(e);
            Issues.Add(AmountTooLarge);
        }
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(StatusText));
    }

    private void Recalculate(Invoice invoice, List<string> errors)
    {
        var calc = InvoiceCalculator.Calculate(invoice);

        int index = 0;
        foreach (var line in Lines)
            line.LineTotal = line.IsEmpty || index >= calc.Lines.Count ? "" : De.Euro(calc.Lines[index++].Amount);

        Totals.Clear();
        var sGroups = calc.TaxBreakdowns.Where(t => t.Category == TaxCategory.S).ToList();
        if (invoice.PriceMode == PriceMode.Net)
        {
            if (sGroups.Count > 0)
            {
                Totals.Add(new("Nettobetrag", De.Euro(calc.NetTotal)));
                foreach (var t in sGroups) Totals.Add(new($"zzgl. {De.Number(t.Rate)} % USt", De.Euro(t.Tax)));
            }
            Totals.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: false), De.Euro(calc.DuePayable), true));
        }
        else if (calc.RoundingAmount == 0m)
        {
            Totals.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: false), De.Euro(calc.DuePayable), true));
            foreach (var t in sGroups) Totals.Add(new($"darin enthalten {De.Number(t.Rate)} % USt", De.Euro(t.Tax)));
            if (sGroups.Count > 0) Totals.Add(new("Nettobetrag", De.Euro(calc.NetTotal)));
        }
        else
        {
            Totals.Add(new("Nettobetrag", De.Euro(calc.NetTotal)));
            foreach (var t in sGroups) Totals.Add(new($"zzgl. {De.Number(t.Rate)} % USt", De.Euro(t.Tax)));
            Totals.Add(new("Summe", De.Euro(calc.GrandTotal)));
            Totals.Add(new("Rundungsdifferenz", De.Euro(calc.RoundingAmount)));
            Totals.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: true), De.Euro(calc.DuePayable), true));
        }

        // erst vollständig prüfen, dann übernehmen – eine OverflowException darf keine halbe Liste hinterlassen
        var issues = new List<string>(errors);
        var warnings = new List<string>();
        if (errors.Count == 0)
        {
            var checks = new List<ValidationIssue>();
            if (SelectedSender is null) issues.Add("Bitte eine Absendefirma wählen.");
            else checks.AddRange(InvoiceValidator.Validate(invoice, SelectedSender, DateOnly.FromDateTime(DateTime.Today)));
            if (_numberIssue is not null) checks.Add(_numberIssue);
            if (IsLinkedCorrection) checks.AddRange(CorrectionRules.Validate(invoice, _original, _priorCorrections));
            checks.AddRange(PriceModeWarnings());
            if (ExtraChecks is { } extra) checks.AddRange(extra(invoice));
            // Fehler blockieren, Hinweise nur anzeigen
            issues.AddRange(checks.Where(i => i.IsError).Select(i => i.Message));
            warnings.AddRange(checks.Where(i => i.IsWarning).Select(i => i.Message));
        }
        // Überlauf/Überlappung aus der letzten Vorschau – verhindern das Finalisieren
        issues.AddRange(_layoutProblems);

        Issues.Clear();
        foreach (var issue in issues) Issues.Add(issue);
        Warnings.Clear();
        foreach (var warning in warnings) Warnings.Add(warning);
    }

    /// <summary>Hinweise zur Preisart: nach einem Wechsel durch die Absendefirma und bei abweichender Firmeneinstellung.</summary>
    private IEnumerable<ValidationIssue> PriceModeWarnings()
    {
        if (PriceModeSwitched)
            yield return new(nameof(PriceMode),
                $"Die Absendefirma arbeitet mit {PriceTexts.Plural(PriceMode)} – die eingegebenen Einzelpreise gelten jetzt als {PriceTexts.Adjective(PriceMode)}. Bitte prüfen.",
                IssueSeverity.Warning);
        else if (SelectedSender is { } sender && sender.PriceMode != PriceMode && !IsLinkedCorrection)
            yield return new(nameof(PriceMode),
                $"Dieser Entwurf wurde mit {PriceTexts.Plural(PriceMode)} erfasst; die Absendefirma ist inzwischen auf {PriceTexts.Plural(sender.PriceMode)} eingestellt. " +
                "Der Entwurf bleibt bei seiner Preisart.",
                IssueSeverity.Warning);
    }

    /// <summary>Meldung bei leerem Rechnungsdatum (früher still durch heute ersetzt).</summary>
    public const string InvoiceDateMissing = "Rechnungsdatum fehlt.";

    public Invoice BuildInvoice(List<string> errors)
    {
        // Alle Texte still von Steuerzeichen bereinigen (z. B. U+000B aus Word) – im XML nicht zulässig
        if (InvoiceDate is null) errors.Add(InvoiceDateMissing);
        Address? delivery = HasDeliveryAddress
            ? new Address { Name = Text(DeliveryName), Street = Text(DeliveryStreet), Postcode = Text(DeliveryPostcode), City = Text(DeliveryCity), CountryCode = Text(DeliveryCountry).ToUpperInvariant() }
            : null;

        return new Invoice
        {
            Id = InvoiceId ?? 0,
            Kind = IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice,
            PriceMode = PriceMode,
            SenderId = SelectedSender?.Id ?? 0,
            RecipientId = RecipientId,
            Recipient = new Recipient
            {
                Id = RecipientId ?? 0,
                CustomerNumber = CustomerNumbers.Normalize(RecipientCustomerNumber),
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
            // leer → Fehler (siehe oben); der Platzhalter dient nur Vorschau und Summen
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
        try { InvoiceCalculator.Calculate(invoice); }
        catch (OverflowException) { errors.Add(AmountTooLarge); }
        if (errors.Count > 0)
        {
            _ui.Error("Speichern nicht möglich:\n• " + string.Join("\n• ", errors));
            return false;
        }

        if (SaveRecipient && !string.IsNullOrWhiteSpace(invoice.Recipient.Address.Name))
        {
            if (SaveToRecipientMaster(invoice.Recipient) is not { } saved) return false;
            invoice = invoice with { RecipientId = saved.Id, Recipient = invoice.Recipient with { Id = saved.Id, CustomerNumber = saved.CustomerNumber } };
        }

        if (InvoiceId is null)
            InvoiceId = _services.Invoices.CreateDraft(invoice);
        else
            _services.Invoices.UpdateDraft(invoice with { Id = InvoiceId.Value });

        IsDirty = false;
        OnPropertyChanged(nameof(Title));
        return true;
    }

    /// <summary>
    /// Legt den Empfänger im Stamm an bzw. aktualisiert den verknüpften (<see cref="RecipientId"/>). Hat sich der Name
    /// eines verknüpften Kunden deutlich geändert, wird gefragt: umbenennen, als neuen Kunden anlegen oder abbrechen.
    /// </summary>
    /// <returns>Gespeicherter Stammsatz (mit Kundennummer) oder <c>null</c> bei Abbruch/Fehler.</returns>
    private Recipient? SaveToRecipientMaster(Recipient recipient)
    {
        var linked = RecipientId is long id ? _services.Recipients.Get(id) : null;
        if (linked is not null && CustomerNumbers.NameChangedSignificantly(linked.Address.Name, recipient.Address.Name))
        {
            var answer = _ui.AskYesNoCancel(
                $"Der Name von Kunde {linked.CustomerNumber} wurde geändert:\n„{linked.Address.Name}“ → „{recipient.Address.Name}“\n\n" +
                $"Ja – Kunde {linked.CustomerNumber} umbenennen (der Stammsatz wird geändert)\n" +
                "Nein – als neuen Kunden mit eigener Kundennummer anlegen\n" +
                "Abbrechen – nicht speichern");
            if (answer is null) return null;
            if (answer == false) { linked = null; recipient = recipient with { CustomerNumber = null }; }
        }

        try
        {
            long savedId;
            if (linked is not null)
            {
                // Die Nummer eines vorhandenen Kunden ändert sich nur im Empfänger-Stamm
                _services.Recipients.Update(recipient with { Id = linked.Id, CustomerNumber = linked.CustomerNumber });
                savedId = linked.Id;
            }
            else
            {
                var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
                if (CustomerNumbers.Problem(number) is { } problem) { _ui.Error(problem); return null; }
                if (_services.Recipients.GetByCustomerNumber(number) is { } owner)
                {
                    _ui.Error($"Die Kundennummer „{number}“ gehört schon zu „{owner.Address.Name}“. Diesen Kunden über die Auswahl " +
                              "übernehmen oder das Feld Kundennummer leeren (dann wird eine neue Nummer vergeben).");
                    return null;
                }
                savedId = _services.Recipients.Insert(recipient with { Id = 0, CustomerNumber = number });
            }
            var saved = _services.Recipients.Get(savedId)!;
            RecipientId = saved.Id;
            SetCustomerNumber(saved.CustomerNumber);
            SyncSelection(ShowInList(saved)); // Auswahl zeigt den tatsächlich verknüpften Kunden (neu oder umbenannt)
            return saved;
        }
        catch (CustomerNumberInUseException ex)
        {
            _ui.Error(ex.Message);
            return null;
        }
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
        CheckNumber(recalculate: false);
        CheckLayoutNow();
        Recalculate();
        var label = $"{IsCorrectionText} {Number.Trim()}".TrimEnd();
        if (HasIssues)
        {
            _ui.Error($"{label} kann noch nicht finalisiert werden:\n• " + string.Join("\n• ", Issues));
            return;
        }
        var hints = HasWarnings ? "\n\nBitte die Hinweise prüfen:\n• " + string.Join("\n• ", Warnings) : "";
        if (!_ui.Confirm($"{label} jetzt finalisieren?{hints}\n\n" +
                         "Dabei wird die E-Rechnung (PDF/A-3 mit ZUGFeRD-XML) erzeugt und schreibgeschützt abgelegt. " +
                         "Danach kann sie nicht mehr geändert werden – Änderungen nur noch per Rechnungskorrektur."))
            return;

        FinalizeResult result;
        try
        {
            result = _services.Workflow.Finalize(InvoiceId!.Value);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // z. B. Netzlaufwerk weg während des Sperrens – ob die Rechnung finalisiert ist, zeigt die Rechnungsliste
            _ui.Error($"{label} konnte nicht finalisiert werden: {ex.Message}\n\nBitte den Status in der Rechnungsliste prüfen.");
            return;
        }
        if (!result.Success)
        {
            _ui.Error($"{label} konnte nicht finalisiert werden:\n• " + string.Join("\n• ", result.Issues.Select(i => i.Message)));
            return;
        }

        // Ab hier ist die Rechnung finalisiert: der Editor schließt in jedem Fall
        var warnings = result.Warnings.Count > 0 ? "\n\nHinweise:\n• " + string.Join("\n• ", result.Warnings) : "";
        if (_ui.Confirm($"Finalisiert und abgelegt:\n{result.PdfPath}{warnings}\n\nPDF jetzt öffnen?"))
        {
            try { _ui.OpenFile(result.PdfPath!); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _ui.Error($"Die PDF-Datei konnte nicht geöffnet werden: {ex.Message}\n\nSie liegt in der Ablage:\n{result.PdfPath}");
            }
        }
        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void OpenPreviewExternal()
    {
        PreviewResult? preview;
        try { preview = RenderPreview(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ui.Error(ReportPreviewFailure(ex));
            return;
        }
        if (preview?.Path is null) return;
        ApplyLayoutProblems(preview.LayoutProblems);
        try { _ui.OpenFile(preview.Path); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ui.Error($"Die Vorschau konnte nicht geöffnet werden: {ex.Message}");
        }
    }

    /// <summary>Anfang der Prüfmeldung, wenn die Vorschau nicht erzeugt werden kann (z. B. defekter Briefbogen).</summary>
    public const string PreviewFailedPrefix = "Vorschau nicht möglich: ";

    /// <summary>
    /// Fehler beim Erzeugen der Vorschau als Prüfmeldung übernehmen (UI-Thread) und die Meldung liefern. Sie
    /// verhindert das Finalisieren (das ohnehin scheitern würde), nicht das Speichern, und verschwindet mit der nächsten
    /// gelungenen Vorschau. „Betrag zu groß“ meldet <see cref="Recalculate()"/> bereits; Fehler beim Schreiben der
    /// temporären Datei betreffen nicht die Rechnung und erscheinen nur als Meldung.
    /// </summary>
    public string ReportPreviewFailure(Exception ex)
    {
        if (ex is OverflowException) return PreviewFailedPrefix + AmountTooLarge;
        var message = PreviewFailedPrefix + ex.Message;
        if (ex is not PreviewFileException) ApplyLayoutProblems([message]);
        return message;
    }

    [RelayCommand]
    private void ClearLine(LineViewModel? line) => line?.Clear();

    /// <summary>Weitere Position einblenden (höchstens drei; nicht beim Storno).</summary>
    public bool CanAddLine => CanEditLines && Lines.Any(l => !l.IsShown);

    [RelayCommand]
    private void AddLine()
    {
        if (!CanAddLine) return;
        Lines.First(l => !l.IsShown).IsShown = true;
        OnPropertyChanged(nameof(CanAddLine));
    }

    /// <summary>Entfernt eine Position (ab Platz 2): folgende Positionen rücken nach, der letzte Platz wird ausgeblendet.</summary>
    [RelayCommand]
    private void RemoveLine(LineViewModel? line)
    {
        if (line is null || line.IsFirst || !line.IsShown || !CanEditLines) return;
        var shown = Lines.Where(l => l.IsShown).ToList();
        // Preisart der Preise mitrücken lassen – ein kopierter Preis ist kein neu eingegebener
        var enteredIn = shown.Select(l => _priceEnteredIn.TryGetValue(l, out var m) ? m : (PriceMode?)null).ToList();
        _shiftingLines = true;
        try
        {
            for (int i = shown.IndexOf(line); i < shown.Count - 1; i++)
            {
                shown[i].CopyFrom(shown[i + 1]);
                if (enteredIn[i + 1] is { } mode) _priceEnteredIn[shown[i]] = mode;
                else _priceEnteredIn.Remove(shown[i]);
            }
        }
        finally { _shiftingLines = false; }
        var last = shown[^1];
        last.Clear();
        last.IsShown = false;
        OnPropertyChanged(nameof(CanAddLine));
    }

    /// <summary>Plätze passend zu den vorhandenen Positionen einblenden (mindestens einer).</summary>
    private void ShowLines(int count)
    {
        foreach (var l in Lines) l.IsShown = l.Position <= Math.Max(1, count);
        OnPropertyChanged(nameof(CanAddLine));
    }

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

        try
        {
            var path = PreviewFiles.NewPath();
            File.WriteAllBytes(path, result.Pdf);
            return new PreviewResult(path, result.Blocking);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Problem des Temp-Ordners, nicht der Rechnung – getrennt von Lesefehlern des Briefbogens (auch IOException)
            throw new PreviewFileException(ex);
        }
    }

    /// <summary>Die Vorschau-Datei konnte nicht geschrieben werden (Temp-Ordner); die Rechnung selbst ist in Ordnung.</summary>
    private sealed class PreviewFileException(Exception inner)
        : Exception("Die Vorschau-Datei konnte nicht geschrieben werden: " + inner.Message, inner);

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
        // z. B. defekter Briefbogen: als Prüfmeldung „Vorschau nicht möglich: …“ zeigen („Betrag zu groß“ meldet Recalculate)
        catch (Exception ex) when (ex is not OutOfMemoryException) { ReportPreviewFailure(ex); }
    }

    // ------------------------------------------------------------------ Laden

    private void Load(Invoice inv)
    {
        InvoiceId = inv.Id;
        SelectedSender = Senders.FirstOrDefault(s => s.Id == inv.SenderId);
        PriceMode = inv.PriceMode;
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
        // Kundennummer: beim verknüpften Kunden die aktuelle aus dem Stamm (sie ist seine Kennung); Korrekturen behalten
        // den Stand der Ursprungsrechnung. Ohne (gültige) Verknüpfung, aber mit Nummer eines Stammkunden: mit diesem
        // verknüpfen – sonst würde das Speichern die Nummer als „schon vergeben“ ablehnen.
        Recipient? linked = null;
        if (!IsCorrection)
        {
            linked = inv.RecipientId is long rid ? _services.Recipients.Get(rid) : null;
            linked ??= _services.Recipients.GetByCustomerNumber(inv.Recipient.CustomerNumber);
            if (linked is not null) RecipientId = linked.Id;
        }
        SetCustomerNumber(linked?.CustomerNumber ?? inv.Recipient.CustomerNumber);
        // Verknüpften Kunden in der Auswahl zeigen (ohne die Felder zu überschreiben – beim Laden greift der Handler nicht)
        if (linked is not null) SelectedRecipient = Recipients.FirstOrDefault(r => r.Id == linked.Id);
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
        ShowLines(inv.Lines.Count);
    }
}
