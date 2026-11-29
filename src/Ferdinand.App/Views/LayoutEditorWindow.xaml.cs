using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>
/// Layout-Editor: Seitenbild (gerenderte Vorschau-PDF) mit verschiebbaren Blockrahmen.
/// Die Zahlenwerte im ViewModel sind maßgeblich; die Rahmen folgen ihnen.
/// </summary>
public partial class LayoutEditorWindow : Window
{
    /// <summary>Canvas-Einheiten je mm (Canvas 840 × 1188 = A4).</summary>
    private const double Scale = 4;

    private readonly LayoutEditorViewModel _vm;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<LayoutBlock, Frame> _frames = [];
    private readonly Line _contentEnd = new() { Stroke = Brushes.DimGray, StrokeThickness = 1.5, StrokeDashArray = [4, 3], IsHitTestVisible = false };
    private bool _rendering, _pending, _dragging, _closingConfirmed;

    private sealed record Frame(Thumb Move, Thumb Resize, Thumb? Bottom, TextBlock Label);

    /// <summary>Blöcke mit Beschriftung und Ressourcenschlüssel ihrer Farbe (Window.Resources im XAML).</summary>
    private static readonly (LayoutBlock Block, string Label, string ColorKey)[] Blocks =
    [
        (LayoutBlock.SenderLine, "Absenderzeile", "SenderLineBlock"),
        (LayoutBlock.Address, "Anschriftfeld", "AddressBlock"),
        (LayoutBlock.Info, "Informationsblock", "InfoBlock"),
        (LayoutBlock.Body, "Rechnungsinhalt", "BodyBlock"),
    ];

    public LayoutEditorWindow(LayoutEditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        PageCanvas.Children.Add(_contentEnd);
        foreach (var (block, label, colorKey) in Blocks)
            _frames[block] = CreateFrame(block, label, ((SolidColorBrush)FindResource(colorKey)).Color);
        UpdateFrames();

        vm.PropertyChanged += (_, _) => UpdateFrames();
        vm.PreviewRequested += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        vm.CloseRequested += (_, saved) => { _closingConfirmed = true; DialogResult = saved; };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            if (_dragging) return; // nach dem Loslassen
            await RefreshPreviewAsync();
        };
        Loaded += async (_, _) => await RefreshPreviewAsync();
    }

    // ------------------------------------------------------------------ Rahmen

    private Frame CreateFrame(LayoutBlock block, string text, Color color)
    {
        var stroke = new SolidColorBrush(color);
        var fill = new SolidColorBrush(Color.FromArgb(0x22, color.R, color.G, color.B));
        var label = new TextBlock
        {
            Text = text, Foreground = Brushes.White, Background = stroke, FontSize = 13, Padding = new Thickness(4, 0, 4, 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };

        var move = new Thumb { Cursor = Cursors.SizeAll, ToolTip = $"{text} verschieben", Template = FrameTemplate(stroke, fill, label) };
        var resize = new Thumb { Cursor = Cursors.SizeWE, Width = 10, ToolTip = "Breite ändern", Template = HandleTemplate(stroke) };
        Thumb? bottom = block == LayoutBlock.Body
            ? new Thumb { Cursor = Cursors.SizeNS, Height = 10, ToolTip = "Untere Grenze des Inhalts", Template = HandleTemplate(stroke) }
            : null;

        // Ziehen absolut zur Startposition rechnen, damit das Raster (0,5 mm) kleine Bewegungen nicht verschluckt
        Point start = default;
        Output.Layout.Block startBlock = new(0, 0, 0);
        double startBottom = 0;
        void Begin(object s, DragStartedEventArgs e)
        {
            _dragging = true;
            start = Mouse.GetPosition(PageCanvas);
            startBlock = _vm.GetBlock(block);
            startBottom = _vm.BodyBottom;
        }
        void End(object s, DragCompletedEventArgs e)
        {
            _dragging = false;
            _debounce.Stop();
            _debounce.Start();
        }
        Vector Delta() => (Mouse.GetPosition(PageCanvas) - start) / Scale;

        move.DragStarted += Begin;
        move.DragCompleted += End;
        move.DragDelta += (_, _) => { var d = Delta(); _vm.PlaceBlock(block, startBlock.X + d.X, startBlock.Y + d.Y); };
        resize.DragStarted += Begin;
        resize.DragCompleted += End;
        resize.DragDelta += (_, _) => _vm.ResizeBlock(block, startBlock.Width + Delta().X);
        if (bottom is not null)
        {
            bottom.DragStarted += Begin;
            bottom.DragCompleted += End;
            bottom.DragDelta += (_, _) => _vm.SetBodyBottom(startBottom + Delta().Y);
        }

        PageCanvas.Children.Add(move);
        PageCanvas.Children.Add(resize);
        if (bottom is not null) PageCanvas.Children.Add(bottom);
        return new Frame(move, resize, bottom, label);
    }

    private static ControlTemplate FrameTemplate(Brush stroke, Brush fill, TextBlock label)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BorderBrushProperty, stroke);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.BackgroundProperty, fill);
        // Beschriftung nur beim Überfahren/Ziehen – sonst würde sie den Text der Vorschau verdecken
        var text = new FrameworkElementFactory(typeof(TextBlock), "Label");
        foreach (var p in new[] { TextBlock.TextProperty, TextBlock.ForegroundProperty, TextBlock.BackgroundProperty, TextBlock.FontSizeProperty,
                                  TextBlock.PaddingProperty, HorizontalAlignmentProperty, VerticalAlignmentProperty })
            text.SetValue(p, label.GetValue(p));
        text.SetValue(VisibilityProperty, Visibility.Collapsed);
        border.AppendChild(text);
        var template = new ControlTemplate(typeof(Thumb)) { VisualTree = border };
        foreach (var trigger in new[] { new Trigger { Property = IsMouseOverProperty, Value = true }, new Trigger { Property = Thumb.IsDraggingProperty, Value = true } })
        {
            trigger.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Label"));
            template.Triggers.Add(trigger);
        }
        return template;
    }

    private static ControlTemplate HandleTemplate(Brush stroke)
    {
        var rect = new FrameworkElementFactory(typeof(Rectangle));
        rect.SetValue(Shape.FillProperty, stroke);
        rect.SetValue(OpacityProperty, 0.55);
        return new ControlTemplate(typeof(Thumb)) { VisualTree = rect };
    }

    private void UpdateFrames()
    {
        foreach (var (block, f) in _frames)
        {
            var b = _vm.GetBlock(block);
            var h = _vm.FrameHeight(block);
            bool visible = block != LayoutBlock.SenderLine || _vm.PrintSenderLine;
            if (block == LayoutBlock.Info)
            {
                f.Label.Text = _vm.InfoBlockName;
                f.Move.ToolTip = $"{_vm.InfoBlockName} verschieben";
            }
            f.Move.Visibility = f.Resize.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            Place(f.Move, b.X, b.Y, b.Width, h);
            Place(f.Resize, b.X + b.Width - 1.25, b.Y, 2.5, h);
            if (f.Bottom is not null) Place(f.Bottom, b.X, _vm.BodyBottom - 1.25, b.Width, 2.5);
        }

        if (_vm.Extents is { } e)
        {
            var body = _vm.GetBlock(LayoutBlock.Body);
            _contentEnd.X1 = body.X * Scale;
            _contentEnd.X2 = (body.X + body.Width) * Scale;
            _contentEnd.Y1 = _contentEnd.Y2 = e.ContentBottom * Scale;
            _contentEnd.Stroke = e.ContentBottom > _vm.BodyBottom ? Brushes.Red : Brushes.DimGray;
            _contentEnd.ToolTip = "Ende des Inhalts";
        }
    }

    private static void Place(FrameworkElement el, double xMm, double yMm, double wMm, double hMm)
    {
        Canvas.SetLeft(el, xMm * Scale);
        Canvas.SetTop(el, yMm * Scale);
        el.Width = Math.Max(1, wMm * Scale);
        el.Height = Math.Max(1, hMm * Scale);
    }

    // ------------------------------------------------------------------ Vorschau

    private async Task RefreshPreviewAsync()
    {
        if (_rendering) { _pending = true; return; }
        var layout = _vm.ToLayout();
        if (layout.Validate().Count > 0) { PreviewStateText.Text = "Bitte Eingaben prüfen."; return; }

        _rendering = true;
        PreviewStateText.Text = "wird aktualisiert …";
        try
        {
            var data = _vm.PreviewData;
            var preview = await Task.Run(() => _vm.RenderPreview(layout, data));
            PageImage.Source = await PdfRasterizer.RenderFirstPageAsync(preview.Pdf, 1260);
            _vm.ApplyPreview(preview);
            PreviewStateText.Text = "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PreviewStateText.Text = "Vorschau nicht möglich: " + ex.Message;
        }
        finally
        {
            _rendering = false;
        }
        if (_pending) { _pending = false; await RefreshPreviewAsync(); }
    }

    // ------------------------------------------------------------------ Schließen

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!this.MayClose(ConfirmClose)) e.Cancel = true;
    }

    /// <summary>Rückfrage „Jetzt speichern?“; <c>false</c>, wenn das Fenster offen bleiben soll.</summary>
    private bool ConfirmClose()
    {
        if (_closingConfirmed || !_vm.IsDirty) return true;
        var answer = MessageBox.Show(this, "Das Layout wurde geändert. Jetzt speichern?", AppInfo.Name,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        return answer != MessageBoxResult.Yes || _vm.TrySave();
    }
}
