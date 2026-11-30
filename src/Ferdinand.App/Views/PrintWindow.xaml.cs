using System.Windows;
using Ferdinand.App.Services;

namespace Ferdinand.App.Views;

/// <summary>
/// Zeigt eine abgelegte Rechnung und öffnet den Windows-Druckdialog. Angezeigt wird eine Kopie im Vorschauordner –
/// die Datei in der Ablage bleibt unberührt (kein Sperren auf dem Netzlaufwerk).
/// </summary>
public partial class PrintWindow : Window
{
    private readonly string _source;
    private string? _copy;
    private bool _closed;

    public PrintWindow(string pdfPath, string title)
    {
        InitializeComponent();
        _source = pdfPath;
        Title = title;
        Loaded += async (_, _) => await LoadAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            Preview.Dispose();
            PreviewFiles.TryDelete(_copy);
        };
    }

    private async Task LoadAsync()
    {
        if (!await PdfWebView.InitAsync(Preview) || _closed)
        {
            Preview.Visibility = Visibility.Collapsed;
            Fallback.Visibility = Visibility.Visible;
            return;
        }
        try
        {
            _copy = PreviewFiles.NewPath();
            var copy = _copy;
            await Task.Run(() => PreviewFiles.Copy(_source, copy));
            // Während des Kopierens geschlossen: Das Aufräumen in „Closed“ kam zu früh (Datei noch in Arbeit)
            if (_closed) { PreviewFiles.TryDelete(copy); return; }
            await PdfWebView.ShowAsync(Preview, copy);
            if (_closed) return;
            PrintButton.IsEnabled = true;
            PdfWebView.Print(Preview); // Druckdialog gleich öffnen – das Fenster bleibt für einen weiteren Druck
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            State.Text = "Drucken nicht möglich: " + ex.Message;
        }
    }

    private void PrintClick(object sender, RoutedEventArgs e)
    {
        try { PdfWebView.Print(Preview); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            State.Text = "Der Druckdialog konnte nicht geöffnet werden: " + ex.Message;
        }
    }
}
