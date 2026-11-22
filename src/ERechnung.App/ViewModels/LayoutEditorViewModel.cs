using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ERechnung.App.Services;
using ERechnung.Core.Model;
using ERechnung.Output.Layout;
using ERechnung.Output.Pdf;

namespace ERechnung.App.ViewModels;

/// <summary>Verschiebbare Blöcke im Layout-Editor.</summary>
public enum LayoutBlock { SenderLine, Address, Info, Body }

/// <summary>Daten für die Vorschau im Layout-Editor.</summary>
public enum LayoutPreviewData { WorstCase, LatestInvoice }

/// <summary>Ergebnis einer Vorschau: PDF und gemessene Blockhöhen.</summary>
public sealed record LayoutPreview(byte[] Pdf, BlockExtents Extents, IReadOnlyList<string> Warnings);

/// <summary>
/// Layout-Editor einer Absendefirma: Blockpositionen in mm (Zahlenfelder und Ziehen mit der Maus),
/// Schrift, Live-Vorschau auf dem Briefbogen, Hinweise zu Überlappung und Überlauf.
/// </summary>
public sealed partial class LayoutEditorViewModel : ObservableObject
{
    /// <summary>Raster beim Ziehen mit der Maus (mm).</summary>
    public const double Snap = 0.5;

    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(IsDirty), nameof(Extents), nameof(PreviewState), nameof(HasProblems), nameof(PreviewData), nameof(Title),
    ];

    private readonly AppServices _services;
    private readonly IUiService _ui;
    private readonly byte[]? _template;
    private readonly Invoice? _latest;
    private bool _loading;

    public LayoutEditorViewModel(AppServices services, IUiService ui, SenderCompany sender)
    {
        _services = services;
        _ui = ui;
        Sender = sender;
        (_template, var layout) = services.Workflow.LoadTemplate(sender.Id);
        _latest = services.Workflow.LatestInvoice(sender.Id);

        if (_template is null)
            TemplateNotes.Add("Kein Briefbogen hinterlegt – die Vorschau zeigt weißes Papier.");
        else
        {
            // Briefbögen aus älteren Versionen wurden beim Hochladen noch nicht geprüft
            var check = TemplateInspector.Inspect(_template);
            foreach (var e in check.Errors) TemplateNotes.Add("Fehler: " + e);
            foreach (var n in check.Notes) TemplateNotes.Add(n);
        }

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

    public SenderCompany Sender { get; }
    public string Title => $"Layout – {Sender.ShortName}";
    public bool HasTemplate => _template is not null;
    public IReadOnlyList<string> FontFamilies => LayoutConfig.FontFamilies;
    public IReadOnlyList<Option<LayoutPreviewData>> PreviewDataOptions { get; }

    /// <summary>Befund der Briefbogen-Prüfung.</summary>
    public ObservableCollection<string> TemplateNotes { get; } = [];
    /// <summary>Eingabefehler (verhindern Speichern) und Hinweise aus der letzten Vorschau.</summary>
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
    [ObservableProperty] public partial string FontFamily { get; set; } = "Arial";
    [ObservableProperty] public partial double FontSize { get; set; }
    [ObservableProperty] public partial bool PrintSenderLine { get; set; }
    [ObservableProperty] public partial bool PrintSellerTaxId { get; set; }

    /// <summary>Die Vorschau sollte neu erzeugt werden (Fenster entprellt).</summary>
    public event EventHandler? PreviewRequested;
    /// <summary>Fenster schließen (Ergebnis: gespeichert).</summary>
    public event EventHandler<bool>? CloseRequested;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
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
    };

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

    private IReadOnlyList<string> _renderWarnings = [];

    private void Revalidate()
    {
        Problems.Clear();
        foreach (var p in ToLayout().Validate()) Problems.Add(p);
        foreach (var w in _renderWarnings) Problems.Add("Hinweis: " + w);
        OnPropertyChanged(nameof(HasProblems));
    }

    /// <summary>Erzeugt die Vorschau-PDF (ohne Wasserzeichen); kann im Hintergrund laufen.</summary>
    public LayoutPreview RenderPreview(LayoutConfig layout, LayoutPreviewData data)
    {
        var invoice = data == LayoutPreviewData.LatestInvoice && _latest is not null
            ? _latest
            : LayoutSample.WorstCase(Sender.Id, DateOnly.FromDateTime(DateTime.Today));
        var r = _services.Workflow.Preview(invoice, Sender, _template, layout, watermark: false);
        return new LayoutPreview(r.Pdf, r.Extents, r.Warnings);
    }

    /// <summary>Ergebnis einer Vorschau übernehmen (UI-Thread).</summary>
    public void ApplyPreview(LayoutPreview preview)
    {
        Extents = preview.Extents;
        _renderWarnings = preview.Warnings;
        Revalidate();
    }

    // ------------------------------------------------------------------ Befehle

    [RelayCommand]
    private void ResetToDefault()
    {
        Apply(LayoutConfig.Default);
        IsDirty = true;
        Revalidate();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Speichert; <c>false</c>, wenn Eingabefehler vorliegen.</summary>
    public bool TrySave()
    {
        var layout = ToLayout();
        var problems = layout.Validate();
        if (problems.Count > 0)
        {
            _ui.Error("Layout nicht gespeichert:\n• " + string.Join("\n• ", problems));
            return false;
        }
        _services.Workflow.SaveLayout(Sender.Id, layout);
        IsDirty = false;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (TrySave()) CloseRequested?.Invoke(this, true);
    }
}
