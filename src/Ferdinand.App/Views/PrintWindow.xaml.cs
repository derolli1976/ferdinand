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
            // reines Aufräumen der Kopie: Fehler still, Reste entfernt das Aufräumen beim nächsten Start (PreviewFiles)
            if (_copy is not null) { try { File.Delete(_copy); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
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
            await Task.Run(() => File.Copy(_source, _copy, overwrite: true));
            if (_closed) return;
            await PdfWebView.ShowAsync(Preview, _copy);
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
