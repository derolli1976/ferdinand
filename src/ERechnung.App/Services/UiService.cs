using System.Diagnostics;
using System.Windows;
using ERechnung.App.ViewModels;
using ERechnung.App.Views;
using Microsoft.Win32;

namespace ERechnung.App.Services;

/// <summary>WPF-Implementierung der Dialoge.</summary>
public sealed class UiService : IUiService
{
    private const string Caption = "E-Rechnung";

    private static Window? Owner =>
        System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? System.Windows.Application.Current?.MainWindow;

    public void Info(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);

    public void Error(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Warning);

    public bool Confirm(string message) => Show(message, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public bool? AskYesNoCancel(string message) => Show(message, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
    {
        MessageBoxResult.Yes => true,
        MessageBoxResult.No => false,
        _ => null,
    };

    public bool? ShowEditor(InvoiceEditorViewModel editor) =>
        new InvoiceEditorWindow(editor) { Owner = Owner }.ShowDialog();

    public bool? ShowLayoutEditor(LayoutEditorViewModel editor) =>
        new LayoutEditorWindow(editor) { Owner = Owner }.ShowDialog();

    public string? PickPdfFile()
    {
        var dialog = new OpenFileDialog { Filter = "PDF-Dateien (*.pdf)|*.pdf", Title = "Briefbogen (PDF) auswählen" };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public void OpenFile(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });

    private static MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, Caption, buttons, image)
            : MessageBox.Show(message, Caption, buttons, image);
}
