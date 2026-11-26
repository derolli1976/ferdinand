using System.Diagnostics;
using System.Windows;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.App.Views;
using Microsoft.Win32;

namespace Ferdinand.App.Services;

/// <summary>WPF-Implementierung der Dialoge.</summary>
public sealed class UiService : IUiService
{
    private static string Caption => AppInfo.Name;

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

    public void ShowSenders(SendersViewModel senders) =>
        new SendersWindow(senders) { Owner = Owner }.ShowDialog();

    public void ShowRecipients(RecipientsViewModel recipients) =>
        new RecipientsWindow(recipients) { Owner = Owner }.ShowDialog();

    public AppSettings? EditSettings(AppSettings current)
    {
        var dialog = new SettingsWindow(new SettingsViewModel(current, this)) { Owner = Owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        return dialog.ShowDialog() == true ? dialog.Vm.Result : null;
    }

    public void ShowAbout(AboutViewModel about) =>
        new AboutWindow(about) { Owner = Owner }.ShowDialog();

    public void ShowAuditLog(AuditLogViewModel log) =>
        new AuditLogWindow(log) { Owner = Owner }.ShowDialog();

    public bool ChooseColumns(ColumnsViewModel columns) =>
        new ColumnsWindow(columns) { Owner = Owner }.ShowDialog() == true;

    public string? AskPin(string title, string message, bool confirm = false)
    {
        var dialog = new PinWindow(title, message, confirm) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public DateOnly? AskDate(string title, string message, DateOnly initial, DateOnly min, DateOnly max)
    {
        var dialog = new DateWindow(title, message, initial, min, max) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public string? AskText(string title, string message, string initial, Func<string, string?> validate)
    {
        var dialog = new TextWindow(title, message, initial, validate) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public void ShowPrint(string pdfPath, string title) =>
        new PrintWindow(pdfPath, title) { Owner = Owner }.ShowDialog();

    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = defaultFileName, AddExtension = true, OverwritePrompt = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    // Den Ordner selbst über die Shell öffnen: keine selbst gebaute Befehlszeile für explorer.exe (dessen eigene
    // Argumentauswertung scheitert z. B. an einem abschließenden „\“ vor dem Anführungszeichen)
    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    // „/select,“ markiert die Datei; Pfade aus Ablage und Temp-Ordner enden nie auf „\“
    public void ShowInExplorer(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));

    public int Choose(string title, string message, params string[] choices)
    {
        var window = new ChoiceWindow(title, message, choices) { Owner = Owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.ShowDialog();
        return window.Choice;
    }

    private static MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, Caption, buttons, image)
            : MessageBox.Show(message, Caption, buttons, image);
}
