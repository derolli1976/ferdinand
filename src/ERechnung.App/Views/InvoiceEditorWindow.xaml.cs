using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using ERechnung.App.Services;
using ERechnung.App.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace ERechnung.App.Views;

public partial class InvoiceEditorWindow : Window
{
    private readonly InvoiceEditorViewModel _vm;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool _webViewReady;
    private bool _rendering;
    private bool _pending;
    private string? _currentPreview;
    private bool _closingConfirmed;
    private bool _closed;

    public InvoiceEditorWindow(InvoiceEditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.PreviewRequested += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        vm.CloseRequested += (_, saved) => { _closingConfirmed = true; DialogResult = saved; };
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
            DeletePreviewFile(_currentPreview);
        };
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            // Benutzerdatenordner im lokalen Profil (auf Terminal Servern ist der Programmordner nicht beschreibbar)
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ERechnung", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await Preview.EnsureCoreWebView2Async(env);
            if (_closed) return;
            Harden(Preview.CoreWebView2);
            _webViewReady = true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Preview.Visibility = Visibility.Collapsed;
            PreviewFallback.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Die Vorschau zeigt nur eigene PDF-Dateien: keine Entwicklertools, Kontextmenüs, Statusleiste, Downloads,
    /// neuen Fenster und keine Navigation außer zu den Vorschaudateien.
    /// </summary>
    private static void Harden(CoreWebView2 web)
    {
        var settings = web.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        // Der eingebaute PDF-Betrachter zeigt die Vorschau auch ohne Skripte (geprüft mit WebView2-Runtime 2026-11)
        settings.IsScriptEnabled = false;
        web.NavigationStarting += (_, e) =>
        {
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || !(PreviewFiles.IsPreviewUri(uri) || e.Uri == "about:blank"))
                e.Cancel = true;
        };
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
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
            var result = await Task.Run(() => _vm.RenderPreview(snapshot, writeFile: webView));
            if (_closed)
            {
                // Fenster wurde während des Renderns geschlossen: Datei nicht mehr anzeigen, sondern löschen
                DeletePreviewFile(result?.Path);
                return;
            }
            if (result is not null)
            {
                _vm.ApplyLayoutProblems(result.LayoutProblems);
                if (result.Path is { } path)
                {
                    Preview.CoreWebView2.Navigate(new Uri(path).AbsoluteUri + "#toolbar=0&view=FitH");
                    DeletePreviewFile(_currentPreview);
                    _currentPreview = path;
                }
            }
            PreviewState.Text = "";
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

    private static void DeletePreviewFile(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Kundennummer bindet erst beim Verlassen des Feldes – eine gerade getippte Nummer vor der Prüfung übernehmen
        if (!_closingConfirmed) CustomerNumberBox.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        if (_closingConfirmed || !_vm.IsDirty) return;

        var answer = MessageBox.Show(this, "Die Änderungen sind noch nicht gespeichert. Jetzt speichern?", AppInfo.Name,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (answer == MessageBoxResult.Yes && !_vm.TrySave()) e.Cancel = true;
    }
}
