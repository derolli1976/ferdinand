using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

public partial class InvoiceEditorWindow : Window
{
    private readonly InvoiceEditorViewModel _vm;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool _webViewReady;
    private bool _rendering;
    private bool _pending;
    private string? _currentPreview;
    private bool _closingConfirmed;
    private bool _inClosing;
    private bool _closed;

    public InvoiceEditorWindow(InvoiceEditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.PreviewRequested += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        vm.CloseRequested += (_, saved) =>
        {
            // Während OnClosing (Rückfrage „Jetzt speichern?“) schließt das Fenster ohnehin – DialogResult dort nicht setzen
            if (_inClosing) return;
            _closingConfirmed = true;
            DialogResult = saved;
        };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            vm.CheckNumber(); // Rechnungsnummer nicht bei jedem Tastendruck in der Datenbank prüfen
            await RefreshPreviewAsync();
        };
        Loaded += async (_, _) => { await InitWebViewAsync(); await RefreshPreviewAsync(); };
        Closed += (_, _) =>
        {
            // Reihenfolge: keine neue Vorschau mehr anstoßen, WebView2 freigeben (gibt die Datei frei), dann löschen
            _closed = true;
            _debounce.Stop();
            Preview.Dispose();
            PreviewFiles.TryDelete(_currentPreview);
        };
    }

    private async Task InitWebViewAsync()
    {
        var ready = await PdfWebView.InitAsync(Preview);
        if (_closed) return;
        _webViewReady = ready;
        if (!ready)
        {
            Preview.Visibility = Visibility.Collapsed;
            PreviewFallback.Visibility = Visibility.Visible;
        }
    }

    private async Task RefreshPreviewAsync()
    {
        if (_closed) return;
        if (_rendering) { _pending = true; return; }

        var snapshot = _vm.PreviewSnapshot();
        if (snapshot is null) { PreviewState.Text = "Bitte eine Absendefirma wählen."; _vm.ApplyLayoutProblems([]); return; }

        _rendering = true;
        var webView = _webViewReady;
        PreviewState.Text = webView ? "wird aktualisiert …" : "";
        try
        {
            // Auch ohne WebView2 rendern: Überlauf/Überlappung müssen in den Prüfmeldungen erscheinen
            PreviewResult? result = null;
            string? failure = null;
            try { result = await Task.Run(() => _vm.RenderPreview(snapshot, writeFile: webView)); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Fehler der Rechnung bzw. des Briefbogens (z. B. defekte PDF) auch in den Prüfmeldungen zeigen
                if (_closed) return;
                failure = _vm.ReportPreviewFailure(ex);
            }
            if (_closed)
            {
                // Fenster wurde während des Renderns geschlossen: Datei nicht mehr anzeigen, sondern löschen
                PreviewFiles.TryDelete(result?.Path);
                return;
            }
            if (result is not null)
            {
                _vm.ApplyLayoutProblems(result.LayoutProblems);
                if (result.Path is { } path)
                {
                    // Scheitert die Anzeige, bleibt die bisherige Vorschau (angezeigt und gemerkt) und die neue Datei
                    // wird gelöscht – sonst bliebe eine der beiden bis zum nächsten Start liegen
                    try { await PdfWebView.ShowAsync(Preview, path); }
                    catch { PreviewFiles.TryDelete(path); throw; }
                    var previous = _currentPreview;
                    _currentPreview = path;
                    PreviewFiles.TryDelete(previous);
                }
            }
            PreviewState.Text = failure ?? "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PreviewState.Text = "Vorschau nicht möglich: " + ex.Message;
        }
        finally
        {
            _rendering = false;
        }

        if (_pending) { _pending = false; await RefreshPreviewAsync(); }
    }

    /// <summary>Druckt die angezeigte Vorschau (Entwurf mit Aufdruck) über den Windows-Druckdialog.</summary>
    private async void PrintClick(object sender, RoutedEventArgs e)
    {
        if (!_webViewReady)
        {
            MessageBox.Show(this, "Die Vorschau ist nicht verfügbar. Bitte „Vorschau extern öffnen“ wählen und dort drucken.",
                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // Erst den aktuellen Stand anzeigen: ausstehende Aktualisierung sofort ausführen, laufende abwarten
        if (_debounce.IsEnabled) { _debounce.Stop(); _vm.CheckNumber(); await RefreshPreviewAsync(); }
        while (_rendering && !_closed) await Task.Delay(100);
        if (_closed || _currentPreview is null) return;
        try { PdfWebView.Print(Preview); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, "Der Druckdialog konnte nicht geöffnet werden: " + ex.Message, AppInfo.Name,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!this.MayClose(ConfirmClose)) e.Cancel = true;
    }

    /// <summary>Rückfrage „Jetzt speichern?“; <c>false</c>, wenn das Fenster offen bleiben soll.</summary>
    private bool ConfirmClose()
    {
        // Eine gerade getippte Eingabe (z. B. Kundennummer, Datum) hat MayClose schon übernommen (WindowClosing.CommitFocusedInput)
        if (_closingConfirmed || !_vm.IsDirty) return true;

        var answer = MessageBox.Show(this, "Die Änderungen sind noch nicht gespeichert. Jetzt speichern?", AppInfo.Name,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer != MessageBoxResult.Yes) return true;
        _inClosing = true;
        try
        {
            // Scheitert das Speichern, bleibt das Fenster offen – außer der Entwurf wurde inzwischen finalisiert
            return _vm.TrySave() || _vm.MustClose;
        }
        finally { _inClosing = false; }
    }
}
