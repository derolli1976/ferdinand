using Ferdinand.App.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Ferdinand.App.Views;

/// <summary>
/// Gemeinsame Einrichtung der PDF-Anzeige (WebView2) für Rechnungsmaske und Druckfenster: Profil im lokalen
/// Benutzerordner, gehärtete Einstellungen, nur Vorschaudateien.
/// </summary>
internal static class PdfWebView
{
    /// <summary>Anzeige der PDF ohne Werkzeugleiste, an die Breite angepasst.</summary>
    public const string ViewFragment = "#toolbar=0&view=FitH";

    /// <summary>Richtet WebView2 ein; <c>false</c>, wenn die WebView2-Runtime fehlt oder nicht startet.</summary>
    public static async Task<bool> InitAsync(WebView2 view)
    {
        try
        {
            // Benutzerdatenordner im lokalen Profil (auf Terminal Servern ist der Programmordner nicht beschreibbar)
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ferdinand", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await view.EnsureCoreWebView2Async(env);
            Harden(view.CoreWebView2);
            return true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException
                                       or ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Nur eigene PDF-Dateien: keine Entwicklertools, Kontextmenüs, Statusleiste, Downloads, neuen Fenster und keine
    /// Navigation außer zu den Vorschaudateien.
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

    /// <summary>Zeigt eine Vorschaudatei an und wartet, bis sie geladen ist.</summary>
    public static async Task ShowAsync(WebView2 view, string path)
    {
        var done = new TaskCompletionSource();
        void Completed(object? s, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
        view.CoreWebView2.NavigationCompleted += Completed;
        try
        {
            view.CoreWebView2.Navigate(new Uri(path).AbsoluteUri + ViewFragment);
            await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        }
        finally { view.CoreWebView2.NavigationCompleted -= Completed; }
    }

    /// <summary>Öffnet den Windows-Druckdialog für das angezeigte Dokument.</summary>
    public static void Print(WebView2 view) => view.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
}
