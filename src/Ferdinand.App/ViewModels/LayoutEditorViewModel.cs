using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;

namespace Ferdinand.App.ViewModels;

/// <summary>Verschiebbare Blöcke im Layout-Editor.</summary>
public enum LayoutBlock { SenderLine, Address, Info, Body }

/// <summary>Daten für die Vorschau im Layout-Editor.</summary>
public enum LayoutPreviewData { WorstCase, LatestInvoice }

/// <summary>Ergebnis einer Vorschau: PDF, gemessene Blockhöhen, Hinweise und (als Fehler) überlappende Blöcke.</summary>
/// <param name="Overlaps">Überlappende Blöcke – verhindern das Speichern.</param>
/// <param name="Hints">Übrige Befunde (Überlauf, Briefbogen) – nur Hinweise.</param>
public sealed record LayoutPreview(byte[] Pdf, BlockExtents Extents, IReadOnlyList<string> Overlaps, IReadOnlyList<string> Hints);

/// <summary>
/// Layout-Editor einer Absendefirma: Blockpositionen in mm (Zahlenfelder und Ziehen mit der Maus),
/// Schrift, Live-Vorschau auf dem Briefbogen, Hinweise zu Überlappung und Überlauf.
/// </summary>
public sealed partial class LayoutEditorViewModel : ObservableObject
{
    /// <summary>Raster beim Ziehen mit der Maus (mm).</summary>
    public const double Snap = 0.5;

    /// <summary>Name für die Änderungsmeldung des Indexers (alle Zahlenfelder).</summary>
    private const string IndexerName = "Item[]";

    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(IsDirty), nameof(Extents), nameof(PreviewState), nameof(HasProblems), nameof(PreviewData), nameof(Title), IndexerName,
        nameof(Sender), nameof(HasTemplate), nameof(IsReferenceLine), nameof(InfoBlockName),
    ];

    private readonly AppServices _services;
    private readonly IUiService _ui;
    private byte[]? _template;
    private readonly Invoice? _latest;
    private SenderCompany _sender;
    private bool _loading;

    /// <param name="sender">
    /// Gespeicherter Stand der Firma; ihr <see cref="SenderCompany.RowVersion"/> ist der erwartete Stand beim Speichern
    /// (Konfliktprüfung im Mehrbenutzerbetrieb).
    /// </param>
    public LayoutEditorViewModel(AppServices services, IUiService ui, SenderCompany sender)
    {
        _services = services;
        _ui = ui;
        _sender = sender;
        // vor allem anderen: jede Eigenschaftsänderung prüft das Layout und braucht dafür die Beschriftungen
        Labels = [.. LabelRow.All(sender.PriceMode)];
        foreach (var row in Labels) row.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Labels));
        (_template, var layout) = services.Workflow.LoadTemplate(sender.Id, out _storedLayoutProblem);
        _latest = services.Workflow.LatestInvoice(sender.Id);
        InspectTemplate();

        PreviewDataOptions =
        [
            new(LayoutPreviewData.WorstCase, "Beispiel (ungünstigster Fall)"),
            .. _latest is null ? Array.Empty<Option<LayoutPreviewData>>()
                : [new Option<LayoutPreviewData>(LayoutPreviewData.LatestInvoice, $"Letzte Rechnung ({_latest.Number ?? "Entwurf"})")],
        ];
        SelectedPreviewData = PreviewDataOptions[0];
        Apply(layout);
        IsDirty = false;
        Revalidate();
    }

    /// <summary>Befund der Briefbogen-Prüfung (neu) aufbauen.</summary>
    private void InspectTemplate()
    {
        TemplateNotes.Clear();
        if (_template is null)
            TemplateNotes.Add("Kein Briefbogen hinterlegt – die Vorschau zeigt weißes Papier.");
        else
        {
            // Briefbögen aus älteren Versionen wurden beim Hochladen noch nicht geprüft
            var check = TemplateInspector.Inspect(_template);
            foreach (var e in check.Errors) TemplateNotes.Add("Fehler: " + e);
            foreach (var n in check.Notes) TemplateNotes.Add(n);
        }
    }

    /// <summary>Firma mit dem Bearbeitungsstand, gegen den gespeichert wird (nach dem Speichern der neue).</summary>
    public SenderCompany Sender
    {
        get => _sender;
        private set
        {
            if (SetProperty(ref _sender, value)) OnPropertyChanged(nameof(Title));
        }
    }

    /// <summary>
    /// Layout gespeichert; Argument: neuer Bearbeitungsstand der Firma. Das Fenster „Absendefirmen“ übernimmt ihn, damit
    /// sein nächstes Speichern keinen Konflikt meldet (nicht nach <see cref="ReloadedAfterConflict"/>).
    /// </summary>
    public event EventHandler<string>? Saved;

    /// <summary>
    /// Nach einem Konflikt wurde neu geladen: Der Stand enthält Änderungen einer anderen Sitzung, die das Fenster
    /// „Absendefirmen“ nicht zeigt – es darf ihn dann nicht übernehmen.
    /// </summary>
    public bool ReloadedAfterConflict { get; private set; }

    public string Title => $"Layout – {Sender.ShortName}";
    public bool HasTemplate => _template is not null;
    public IReadOnlyList<string> FontFamilies => LayoutConfig.FontFamilies;
    public IReadOnlyList<Option<LayoutPreviewData>> PreviewDataOptions { get; }

    /// <summary>Befund der Briefbogen-Prüfung.</summary>
    public ObservableCollection<string> TemplateNotes { get; } = [];
    /// <summary>Eingabefehler und Überlappungen (verhindern Speichern) sowie Hinweise aus der letzten Vorschau.</summary>
    public ObservableCollection<string> Problems { get; } = [];
    public bool HasProblems => Problems.Count > 0;

    [ObservableProperty] public partial Option<LayoutPreviewData>? SelectedPreviewData { get; set; }
    public LayoutPreviewData PreviewData => SelectedPreviewData?.Value ?? LayoutPreviewData.WorstCase;

    [ObservableProperty] public partial bool IsDirty { get; set; }
    [ObservableProperty] public partial BlockExtents? Extents { get; set; }
    [ObservableProperty] public partial string PreviewState { get; set; } = "";

    // ------------------------------------------------------------------ Felder (mm)

    [ObservableProperty] public partial double SenderLineX { get; set; }
    [ObservableProperty] public partial double SenderLineY { get; set; }
    [ObservableProperty] public partial double SenderLineWidth { get; set; }
    [ObservableProperty] public partial double AddressX { get; set; }
    [ObservableProperty] public partial double AddressY { get; set; }
    [ObservableProperty] public partial double AddressWidth { get; set; }
    [ObservableProperty] public partial double InfoX { get; set; }
    [ObservableProperty] public partial double InfoY { get; set; }
    [ObservableProperty] public partial double InfoWidth { get; set; }
    [ObservableProperty] public partial double BodyX { get; set; }
    [ObservableProperty] public partial double BodyY { get; set; }
    [ObservableProperty] public partial double BodyWidth { get; set; }
    [ObservableProperty] public partial double BodyBottom { get; set; }
    [ObservableProperty] public partial string FontFamily { get; set; } = LayoutConfig.DefaultFontFamily;
    [ObservableProperty] public partial double FontSize { get; set; }
    [ObservableProperty] public partial bool PrintSenderLine { get; set; }
    [ObservableProperty] public partial bool PrintSellerTaxId { get; set; }

    [ObservableProperty] public partial Option<LayoutKind>? SelectedKind { get; set; }
    public LayoutKind Kind => SelectedKind?.Value ?? LayoutKind.InfoBlock;
    public bool IsReferenceLine => Kind == LayoutKind.ReferenceLine;
    /// <summary>Bezeichnung des Informationsblocks in den Blockpositionen (bei der Bezugszeile steht dort nur das Datum).</summary>
    public string InfoBlockName => IsReferenceLine ? "Datum" : "Informationsblock";
    public IReadOnlyList<Option<LayoutKind>> KindOptions { get; } =
    [
        new(LayoutKind.InfoBlock, "Informationsblock rechts neben der Anschrift"),
        new(LayoutKind.ReferenceLine, "Bezugszeile unter dem Titel, Datum neben der Anschrift"),
    ];
    public IReadOnlyList<string> Currencies => LayoutConfig.Currencies;

    [ObservableProperty] public partial double? SmallFontSize { get; set; }
    [ObservableProperty] public partial double? TitleFontSize { get; set; }
    [ObservableProperty] public partial double? TotalFontSize { get; set; }
    [ObservableProperty] public partial double LineSpacing { get; set; }
    [ObservableProperty] public partial double ValueIndent { get; set; }
    [ObservableProperty] public partial bool TotalBold { get; set; }
    [ObservableProperty] public partial bool SmallTotalDetails { get; set; }
    [ObservableProperty] public partial string TitleColor { get; set; } = "";
    [ObservableProperty] public partial bool TitleUppercase { get; set; }
    [ObservableProperty] public partial bool NumberInTitle { get; set; }
    [ObservableProperty] public partial string LineColor { get; set; } = "";
    [ObservableProperty] public partial bool ShowCustomerNumber { get; set; }
    [ObservableProperty] public partial bool ShowDueDate { get; set; }
    [ObservableProperty] public partial bool ShowPriceNote { get; set; }
    [ObservableProperty] public partial bool ShowTaxColumn { get; set; }
    [ObservableProperty] public partial bool BoldItemName { get; set; }
    [ObservableProperty] public partial bool LongDate { get; set; }
    [ObservableProperty] public partial bool QuantityInPieces { get; set; }
    [ObservableProperty] public partial bool PaymentTermsAtBottom { get; set; }
    [ObservableProperty] public partial string Currency { get; set; } = "€";

    /// <summary>Beschriftungen auf dem PDF (Text gleich der Vorgabe = Vorgabe, wird nicht gespeichert).</summary>
    public IReadOnlyList<LabelRow> Labels { get; } = [];

    partial void OnSelectedKindChanged(Option<LayoutKind>? value)
    {
        OnPropertyChanged(nameof(IsReferenceLine));
        OnPropertyChanged(nameof(InfoBlockName));
    }

    // ------------------------------------------------------------------ Zahleneingabe als Text

    /// <summary>Zahlenfelder der Maske mit Bezeichnung für Fehlermeldungen.</summary>
    private static readonly Dictionary<string, string> NumberFields = new()
    {
        [nameof(SenderLineX)] = "Absenderzeile X", [nameof(SenderLineY)] = "Absenderzeile Y", [nameof(SenderLineWidth)] = "Absenderzeile Breite",
        [nameof(AddressX)] = "Anschriftfeld X", [nameof(AddressY)] = "Anschriftfeld Y", [nameof(AddressWidth)] = "Anschriftfeld Breite",
        [nameof(InfoX)] = "Informationsblock X", [nameof(InfoY)] = "Informationsblock Y", [nameof(InfoWidth)] = "Informationsblock Breite",
        [nameof(BodyX)] = "Rechnungsinhalt X", [nameof(BodyY)] = "Rechnungsinhalt Y", [nameof(BodyWidth)] = "Rechnungsinhalt Breite",
        [nameof(BodyBottom)] = "Untere Grenze des Inhalts", [nameof(FontSize)] = "Schriftgröße",
        [nameof(SmallFontSize)] = "Kleine Schrift", [nameof(TitleFontSize)] = "Schriftgröße Titel",
        [nameof(TotalFontSize)] = "Schriftgröße Endbetrag", [nameof(LineSpacing)] = "Zeilenabstand", [nameof(ValueIndent)] = "Einzug",
    };

    /// <summary>Zahlenfelder, die leer bleiben dürfen (= automatisch aus der Grundschrift).</summary>
    private static readonly HashSet<string> OptionalNumberFields = [nameof(SmallFontSize), nameof(TitleFontSize), nameof(TotalFontSize)];

    // Eingegebener Text je Feld (solange er gilt, z. B. „2,“ beim Tippen nicht umformatieren) und ungültige Eingaben
    private readonly Dictionary<string, string> _texts = [];
    private readonly Dictionary<string, string> _invalid = [];
    private string? _settingFromText;

    /// <summary>
    /// Zahlenfeld als Text (Bindung <c>{Binding [AddressX]}</c>), gelesen wie im Rechnungseditor: Komma als
    /// Dezimaltrenner, ein Punkt nur als Tausendertrenner – „2.5“ wird abgelehnt statt als 25 übernommen.
    /// Ungültige Eingaben erscheinen in <see cref="Problems"/> und verhindern das Speichern.
    /// </summary>
    public string this[string field]
    {
        get => _texts.TryGetValue(field, out var text) ? text : GetNumber(field)?.ToString("0.##", De.Culture) ?? "";
        set
        {
            _texts[field] = value;
            double number = 0;
            bool empty = string.IsNullOrWhiteSpace(value) && OptionalNumberFields.Contains(field);
            if (empty || De.TryDouble(value, out number))
            {
                _invalid.Remove(field);
                _settingFromText = field;
                try { SetNumber(field, empty ? null : number); }
                finally { _settingFromText = null; }
            }
            else
            {
                _invalid[field] = value;
                IsDirty = true;
            }
            Revalidate();
        }
    }

    private double? GetNumber(string field) => field switch
    {
        nameof(SmallFontSize) => SmallFontSize, nameof(TitleFontSize) => TitleFontSize, nameof(TotalFontSize) => TotalFontSize,
        nameof(LineSpacing) => LineSpacing, nameof(ValueIndent) => ValueIndent,
        nameof(SenderLineX) => SenderLineX, nameof(SenderLineY) => SenderLineY, nameof(SenderLineWidth) => SenderLineWidth,
        nameof(AddressX) => AddressX, nameof(AddressY) => AddressY, nameof(AddressWidth) => AddressWidth,
        nameof(InfoX) => InfoX, nameof(InfoY) => InfoY, nameof(InfoWidth) => InfoWidth,
        nameof(BodyX) => BodyX, nameof(BodyY) => BodyY, nameof(BodyWidth) => BodyWidth,
        nameof(BodyBottom) => BodyBottom, nameof(FontSize) => FontSize,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
    };

    private void SetNumber(string field, double? value)
    {
        switch (field)
        {
            case nameof(SmallFontSize): SmallFontSize = value; return;
            case nameof(TitleFontSize): TitleFontSize = value; return;
            case nameof(TotalFontSize): TotalFontSize = value; return;
        }
        var v = value ?? 0;
        switch (field)
        {
            case nameof(LineSpacing): LineSpacing = v; break;
            case nameof(ValueIndent): ValueIndent = v; break;
            case nameof(SenderLineX): SenderLineX = v; break;
            case nameof(SenderLineY): SenderLineY = v; break;
            case nameof(SenderLineWidth): SenderLineWidth = v; break;
            case nameof(AddressX): AddressX = v; break;
            case nameof(AddressY): AddressY = v; break;
            case nameof(AddressWidth): AddressWidth = v; break;
            case nameof(InfoX): InfoX = v; break;
            case nameof(InfoY): InfoY = v; break;
            case nameof(InfoWidth): InfoWidth = v; break;
            case nameof(BodyX): BodyX = v; break;
            case nameof(BodyY): BodyY = v; break;
            case nameof(BodyWidth): BodyWidth = v; break;
            case nameof(BodyBottom): BodyBottom = v; break;
            case nameof(FontSize): FontSize = v; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, null);
        }
    }

    /// <summary>Die Vorschau sollte neu erzeugt werden (Fenster entprellt).</summary>
    public event EventHandler? PreviewRequested;
    /// <summary>Fenster schließen (Ergebnis: gespeichert).</summary>
    public event EventHandler<bool>? CloseRequested;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // Zahl von außen geändert (Ziehen, Laden, Standard): Text neu aus der Zahl bilden, alte Fehleingabe verwerfen
        if (e.PropertyName is { } name && NumberFields.ContainsKey(name) && name != _settingFromText)
        {
            _texts.Remove(name);
            _invalid.Remove(name);
            OnPropertyChanged(IndexerName);
        }
        if (_loading || e.PropertyName is null || DerivedProperties.Contains(e.PropertyName)) return;
        if (e.PropertyName != nameof(SelectedPreviewData)) IsDirty = true;
        Revalidate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedPreviewDataChanged(Option<LayoutPreviewData>? value) => OnPropertyChanged(nameof(PreviewData));

    // ------------------------------------------------------------------ Umrechnung

    public LayoutConfig ToLayout() => new()
    {
        SenderLine = new Block(SenderLineX, SenderLineY, SenderLineWidth),
        Address = new Block(AddressX, AddressY, AddressWidth),
        Info = new Block(InfoX, InfoY, InfoWidth),
        Body = new Block(BodyX, BodyY, BodyWidth),
        BodyBottom = BodyBottom,
        FontFamily = FontFamily,
        FontSize = FontSize,
        PrintSenderLine = PrintSenderLine,
        PrintSellerTaxId = PrintSellerTaxId,
        Kind = Kind,
        SmallFontSize = SmallFontSize,
        TitleFontSize = TitleFontSize,
        TotalFontSize = TotalFontSize,
        TotalBold = TotalBold,
        SmallTotalDetails = SmallTotalDetails,
        LineSpacing = LineSpacing,
        TitleColor = NullIfEmpty(TitleColor),
        TitleUppercase = TitleUppercase,
        NumberInTitle = NumberInTitle,
        ValueIndent = ValueIndent,
        LineColor = NullIfEmpty(LineColor),
        ShowCustomerNumber = ShowCustomerNumber,
        ShowDueDate = ShowDueDate,
        ShowPriceNote = ShowPriceNote,
        ShowTaxColumn = ShowTaxColumn,
        BoldItemName = BoldItemName,
        LongDate = LongDate,
        QuantityInPieces = QuantityInPieces,
        PaymentTermsAtBottom = PaymentTermsAtBottom,
        Currency = Currency,
        Labels = LabelRow.ToLabels(Labels),
    };

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Apply(LayoutConfig l)
    {
        _loading = true;
        (SenderLineX, SenderLineY, SenderLineWidth) = (l.SenderLine.X, l.SenderLine.Y, l.SenderLine.Width);
        (AddressX, AddressY, AddressWidth) = (l.Address.X, l.Address.Y, l.Address.Width);
        (InfoX, InfoY, InfoWidth) = (l.Info.X, l.Info.Y, l.Info.Width);
        (BodyX, BodyY, BodyWidth) = (l.Body.X, l.Body.Y, l.Body.Width);
        BodyBottom = l.BodyBottom;
        FontFamily = l.FontFamily;
        FontSize = l.FontSize;
        PrintSenderLine = l.PrintSenderLine;
        PrintSellerTaxId = l.PrintSellerTaxId;
        SelectedKind = KindOptions.First(o => o.Value == l.Kind);
        (SmallFontSize, TitleFontSize, TotalFontSize) = (l.SmallFontSize, l.TitleFontSize, l.TotalFontSize);
        (TotalBold, SmallTotalDetails, LineSpacing) = (l.TotalBold, l.SmallTotalDetails, l.LineSpacing);
        (TitleColor, TitleUppercase, NumberInTitle, ValueIndent) = (l.TitleColor ?? "", l.TitleUppercase, l.NumberInTitle, l.ValueIndent);
        LineColor = l.LineColor ?? "";
        (ShowCustomerNumber, ShowDueDate, ShowPriceNote, ShowTaxColumn) = (l.ShowCustomerNumber, l.ShowDueDate, l.ShowPriceNote, l.ShowTaxColumn);
        (BoldItemName, LongDate, QuantityInPieces, PaymentTermsAtBottom) = (l.BoldItemName, l.LongDate, l.QuantityInPieces, l.PaymentTermsAtBottom);
        Currency = l.Currency;
        LabelRow.Apply(Labels, l.Labels);
        // auch Felder, deren Zahl gleich bleibt: offene Fehleingaben verwerfen
        _texts.Clear();
        _invalid.Clear();
        OnPropertyChanged(IndexerName);
        _loading = false;
    }

    public Block GetBlock(LayoutBlock b) => b switch
    {
        LayoutBlock.SenderLine => new(SenderLineX, SenderLineY, SenderLineWidth),
        LayoutBlock.Address => new(AddressX, AddressY, AddressWidth),
        LayoutBlock.Info => new(InfoX, InfoY, InfoWidth),
        _ => new(BodyX, BodyY, BodyWidth),
    };

    private void SetBlock(LayoutBlock b, Block v)
    {
        switch (b)
        {
            case LayoutBlock.SenderLine: (SenderLineX, SenderLineY, SenderLineWidth) = (v.X, v.Y, v.Width); break;
            case LayoutBlock.Address: (AddressX, AddressY, AddressWidth) = (v.X, v.Y, v.Width); break;
            case LayoutBlock.Info: (InfoX, InfoY, InfoWidth) = (v.X, v.Y, v.Width); break;
            default: (BodyX, BodyY, BodyWidth) = (v.X, v.Y, v.Width); break;
        }
    }

    /// <summary>Höhe des Blockrahmens in mm (gemessen aus der letzten Vorschau).</summary>
    public double FrameHeight(LayoutBlock b)
    {
        var e = Extents;
        return b switch
        {
            LayoutBlock.SenderLine => Math.Max(3, (e?.SenderLineBottom ?? 0) - SenderLineY),
            LayoutBlock.Address => Math.Max(15, (e?.AddressBottom ?? 0) - AddressY),
            LayoutBlock.Info => Math.Max(15, (e?.InfoBottom ?? 0) - InfoY),
            _ => Math.Max(10, BodyBottom - BodyY),
        };
    }

    private static double Round(double v) => Math.Round(v / Snap) * Snap;

    /// <summary>Ziehen mit der Maus: Block um (dx, dy) mm verschieben, auf Raster und Seite begrenzt.</summary>
    public void MoveBlock(LayoutBlock b, double dxMm, double dyMm)
    {
        var cur = GetBlock(b);
        PlaceBlock(b, cur.X + dxMm, cur.Y + dyMm);
    }

    /// <summary>Block an Position (x, y) mm setzen, auf Raster und Seite begrenzt.</summary>
    public void PlaceBlock(LayoutBlock b, double xMm, double yMm)
    {
        var cur = GetBlock(b);
        var x = Math.Clamp(Round(xMm), 0, Math.Max(0, LayoutConfig.PageWidth - cur.Width));
        var maxY = b == LayoutBlock.Body ? BodyBottom - LayoutConfig.MinBodyHeight : LayoutConfig.PageHeight - FrameHeight(b);
        var y = Math.Clamp(Round(yMm), 0, Math.Max(0, maxY));
        SetBlock(b, cur with { X = x, Y = y });
    }

    /// <summary>Ziehen am rechten Rand: Breite ändern.</summary>
    public void ResizeBlock(LayoutBlock b, double newWidthMm)
    {
        var cur = GetBlock(b);
        var min = b switch
        {
            LayoutBlock.SenderLine => LayoutConfig.MinSenderLineWidth,
            LayoutBlock.Address => LayoutConfig.MinAddressWidth,
            LayoutBlock.Info => LayoutConfig.MinInfoWidth,
            _ => LayoutConfig.MinBodyWidth,
        };
        SetBlock(b, cur with { Width = Math.Clamp(Round(newWidthMm), min, Math.Max(min, LayoutConfig.PageWidth - cur.X)) });
    }

    /// <summary>Ziehen am unteren Rand des Rechnungsinhalts.</summary>
    public void SetBodyBottom(double mm) => BodyBottom = Math.Clamp(Round(mm), BodyY + LayoutConfig.MinBodyHeight, LayoutConfig.PageHeight);

    // ------------------------------------------------------------------ Vorschau und Prüfung

    private LayoutPreview? _lastPreview;

    // Das gespeicherte Layout war nicht verwendbar – der Editor zeigt das Standardlayout, bis gespeichert wird
    private string? _storedLayoutProblem;

    internal const string StoredLayoutUnusable =
        "Hinweis: Das gespeicherte Layout konnte nicht verwendet werden: {0} Angezeigt wird das Standardlayout – " +
        "bitte anpassen und speichern, dann ersetzt es das gespeicherte.";

    private void Revalidate()
    {
        Problems.Clear();
        if (_storedLayoutProblem is not null) Problems.Add(string.Format(De.Culture, StoredLayoutUnusable, _storedLayoutProblem));
        foreach (var p in InputProblems()) Problems.Add(p);
        foreach (var p in ToLayout().Validate()) Problems.Add(p);
        if (_lastPreview is { } preview)
        {
            // Überlappung ist ein Fehler (Inhalt wäre verdeckt), Überlauf, zu breite Beträge und Briefbogen-Befunde bleiben Hinweise
            foreach (var o in preview.Overlaps) Problems.Add(o);
            foreach (var w in preview.Hints) Problems.Add("Hinweis: " + w);
        }
        OnPropertyChanged(nameof(HasProblems));
    }

    /// <summary>Ungültige Zahleneingaben (der bisherige Wert gilt dann weiter – darum nicht still speichern).</summary>
    private List<string> InputProblems() =>
        NumberFields.Where(f => _invalid.ContainsKey(f.Key)).Select(f => De.InvalidNumber(f.Value, _invalid[f.Key])).ToList();

    /// <summary>Erzeugt die Vorschau-PDF (ohne Wasserzeichen); kann im Hintergrund laufen.</summary>
    public LayoutPreview RenderPreview(LayoutConfig layout, LayoutPreviewData data)
    {
        var invoice = data == LayoutPreviewData.LatestInvoice && _latest is not null
            ? _latest
            : LayoutSample.WorstCase(Sender.Id, DateOnly.FromDateTime(DateTime.Today));
        var r = _services.Workflow.Preview(invoice, Sender, _template, layout, watermark: false);
        // Zu breite Beträge und Überlauf sind hier Hinweise (die Beispielrechnung ist bewusst extrem); in der
        // Rechnungsmaske und beim Finalisieren blockieren sie
        return new LayoutPreview(r.Pdf, r.Extents, r.Overlaps,
            [.. r.Notes, .. r.TooWideAmounts ?? [], .. r.OverflowMessage is null ? [] : new[] { r.OverflowMessage }]);
    }

    /// <summary>Ergebnis einer Vorschau übernehmen (UI-Thread).</summary>
    public void ApplyPreview(LayoutPreview preview)
    {
        Extents = preview.Extents;
        _lastPreview = preview;
        Revalidate();
    }

    // ------------------------------------------------------------------ Befehle

    [RelayCommand]
    private void ResetToDefault() => ApplyTemplate(LayoutConfig.Default);

    /// <summary>
    /// Vorlage „Bezugszeile“ übernehmen. Die untere Grenze des Inhalts bleibt: Sie richtet sich nach der Fußzeile des
    /// Briefbogens dieser Firma, nicht nach der Gestaltung.
    /// </summary>
    [RelayCommand]
    private void ApplyReferenceLineTemplate() => ApplyTemplate(LayoutConfig.ReferenceLineTemplate with { BodyBottom = BodyBottom });

    /// <summary>
    /// Vorlage übernehmen; die Beschriftungen der Rechnungsfelder (Bestellnummer, Referenz, Leistungsdatum) bleiben –
    /// sie gehören zur Firma, nicht zur Gestaltung.
    /// </summary>
    private void ApplyTemplate(LayoutConfig template)
    {
        var current = LabelRow.ToLabels(Labels);
        Apply(template with
        {
            Labels = template.Labels with
            {
                OrderNumber = current.OrderNumber, BuyerReference = current.BuyerReference, ServiceDate = current.ServiceDate,
                SellerOrderReference = current.SellerOrderReference,
            },
        });
        IsDirty = true;
        Revalidate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Speichert; <c>false</c>, wenn Eingabefehler vorliegen.</summary>
    public bool TrySave()
    {
        // Der Layout-Editor ist nur aus dem entsperrten Fenster „Absendefirmen“ erreichbar – trotzdem absichern
        if (!_services.AdminLock.IsUnlocked) { _ui.Error(SendersViewModel.LockedHint); return false; }
        var layout = ToLayout();
        var problems = InputProblems();
        problems.AddRange(layout.Validate());
        // Mit der Beispielrechnung (ungünstigster Fall) prüfen – unabhängig davon, was die Vorschau gerade zeigt
        string? checkFailed = null;
        if (problems.Count == 0) problems.AddRange(WorstCaseOverlaps(layout, out checkFailed));
        if (problems.Count > 0)
        {
            _ui.Error("Layout nicht gespeichert:\n• " + string.Join("\n• ", problems));
            return false;
        }
        try
        {
            var rowVersion = _services.Workflow.SaveLayout(Sender.Id, layout, Sender.RowVersion);
            Sender = Sender with { RowVersion = rowVersion };
            Saved?.Invoke(this, rowVersion);
        }
        catch (ConcurrencyConflictException)
        {
            if (EditConflict.AskReload(_ui, Subject)) ReloadFromDatabase();
            return false;
        }
        catch (RecordDeletedException)
        {
            EditConflict.ReportDeleted(_ui, Subject);
            IsDirty = false; // nichts mehr zu speichern – Schließen ohne Rückfrage
            return false;
        }
        IsDirty = false;
        if (_storedLayoutProblem is not null)
        {
            _storedLayoutProblem = null;
            Revalidate();
        }
        // Das Layout selbst ist in Ordnung – gespeichert wird trotzdem, aber der Fehler (z. B. defekter Briefbogen) wird gezeigt
        if (checkFailed is not null)
            _ui.Info(string.Format(De.Culture, LayoutCheckFailed, checkFailed));
        return true;
    }

    private string Subject => $"Die Absendefirma „{Sender.ShortName}“ (Stammdaten, Briefbogen oder Layout)";

    /// <summary>
    /// Nach einem Konflikt: Firma, Briefbogen und Layout neu laden, eigene Änderungen verwerfen. Der Stand wird vor den
    /// Daten gelesen (<see cref="Ferdinand.Data.SenderRepository.Get"/>) – ändert eine andere Sitzung dazwischen, meldet
    /// das nächste Speichern einen Konflikt statt fremde Änderungen zu überschreiben.
    /// </summary>
    private void ReloadFromDatabase()
    {
        if (_services.Senders.Get(Sender.Id) is not { } fresh)
        {
            EditConflict.ReportDeleted(_ui, Subject);
            IsDirty = false;
            return;
        }
        Sender = fresh;
        (_template, var layout) = _services.Workflow.LoadTemplate(fresh.Id, out _storedLayoutProblem);
        InspectTemplate();
        OnPropertyChanged(nameof(HasTemplate));
        ReloadedAfterConflict = true;
        _lastPreview = null;
        Apply(layout);
        IsDirty = false;
        Revalidate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    internal const string LayoutCheckFailed =
        "Das Layout wurde gespeichert, konnte aber nicht mit der Beispielrechnung geprüft werden:\n{0}\n\n" +
        "Bitte den Briefbogen prüfen – solange die Vorschau nicht möglich ist, lassen sich keine Rechnungen finalisieren.";

    /// <summary>
    /// Überlappende Blöcke mit der Beispielrechnung. Ist die Vorschau nicht möglich, liefert <paramref name="failure"/>
    /// den Grund (das Layout wird trotzdem gespeichert, das Finalisieren prüft erneut).
    /// </summary>
    private IReadOnlyList<string> WorstCaseOverlaps(LayoutConfig layout, out string? failure)
    {
        failure = null;
        try { return RenderPreview(layout, LayoutPreviewData.WorstCase).Overlaps; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex.Message;
            return [];
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (TrySave()) CloseRequested?.Invoke(this, true);
    }
}
