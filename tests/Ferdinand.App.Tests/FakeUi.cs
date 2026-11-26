using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;

namespace Ferdinand.App.Tests;

/// <summary>Protokollierende Dialog-Attrappe.</summary>
internal sealed class FakeUi : IUiService
{
    public List<string> Messages { get; } = [];
    public bool ConfirmAnswer { get; set; } = true;
    public List<InvoiceEditorViewModel> OpenedEditors { get; } = [];
    public List<string> OpenedFiles { get; } = [];

    public void Info(string message) => Messages.Add("INFO: " + message);
    public void Error(string message) => Messages.Add("ERROR: " + message);
    /// <summary>Antworten auf Ja/Nein-Fragen in Reihenfolge; leer = <see cref="ConfirmAnswer"/>.</summary>
    public Queue<bool> ConfirmAnswers { get; } = new();
    /// <summary>Wird vor jeder Antwort auf eine Ja/Nein-Frage aufgerufen (z. B. „andere Sitzung ändert währenddessen“).</summary>
    public Action<string>? WhileConfirming { get; set; }
    public bool Confirm(string message)
    {
        Messages.Add("CONFIRM: " + message);
        WhileConfirming?.Invoke(message);
        return ConfirmAnswers.Count > 0 ? ConfirmAnswers.Dequeue() : ConfirmAnswer;
    }
    /// <summary>Antwort auf Ja/Nein/Abbrechen (<c>null</c> = Abbrechen).</summary>
    public bool? AskAnswer { get; set; }
    public bool? AskYesNoCancel(string message) { Messages.Add("ASK: " + message); return AskAnswer; }
    /// <summary>Simuliert einen Fehler beim Öffnen einer Datei (z. B. kein PDF-Programm).</summary>
    public bool FailOpenFile { get; set; }
    public bool? ShowEditor(InvoiceEditorViewModel editor) { OpenedEditors.Add(editor); return false; }
    public List<LayoutEditorViewModel> OpenedLayoutEditors { get; } = [];
    public string? PickFile { get; set; }

    public bool? ShowLayoutEditor(LayoutEditorViewModel editor) { OpenedLayoutEditors.Add(editor); return false; }
    public string? PickPdfFile() => PickFile;
    public void OpenFile(string path)
    {
        if (FailOpenFile) throw new System.ComponentModel.Win32Exception("Keine Anwendung zugeordnet.");
        OpenedFiles.Add(path);
    }
    public void OpenFolder(string path) { }
    /// <summary>Im Explorer gezeigte Dateien (Inhalt gleich mitgelesen, Kopien liegen im Temp-Ordner).</summary>
    public List<string> ShownInExplorer { get; } = [];
    public void ShowInExplorer(string path) => ShownInExplorer.Add(path);
    /// <summary>Antworten auf Auswahlfragen in Reihenfolge (Index); leer = letzte Schaltfläche (Abbrechen).</summary>
    public Queue<int> ChoiceAnswers { get; } = new();
    public int Choose(string title, string message, params string[] choices)
    {
        Messages.Add($"CHOOSE: {title}: {message} [{string.Join(" | ", choices)}]");
        return ChoiceAnswers.Count > 0 ? ChoiceAnswers.Dequeue() : choices.Length - 1;
    }
    public List<object> OpenedWindows { get; } = [];
    /// <summary>Ergebnis des Dialogs „Speicherorte“ (<c>null</c> = Abbrechen).</summary>
    public AppSettings? SettingsResult { get; set; }
    public void ShowSenders(SendersViewModel senders) => OpenedWindows.Add(senders);
    public void ShowRecipients(RecipientsViewModel recipients) => OpenedWindows.Add(recipients);
    public AppSettings? EditSettings(AppSettings current) { OpenedWindows.Add(current); return SettingsResult; }
    public void ShowAbout(AboutViewModel about) => OpenedWindows.Add(about);
    public void ShowAuditLog(AuditLogViewModel log) => OpenedWindows.Add(log);
    /// <summary>Im Dialog „Spalten auswählen“ ausgeführt, bevor er bestätigt wird; <c>null</c> = Abbrechen.</summary>
    public Action<ColumnsViewModel>? ColumnsAnswer { get; set; }
    public bool ChooseColumns(ColumnsViewModel columns)
    {
        OpenedWindows.Add(columns);
        if (ColumnsAnswer is null) return false;
        ColumnsAnswer(columns);
        return true;
    }
    /// <summary>Antworten auf PIN-Abfragen in Reihenfolge (<c>null</c> = Abbrechen); leer = Abbrechen.</summary>
    public Queue<string?> PinAnswers { get; } = new();
    public string? AskPin(string title, string message, bool confirm = false)
    {
        Messages.Add($"PIN: {title}: {message}");
        return PinAnswers.Count > 0 ? PinAnswers.Dequeue() : null;
    }
    /// <summary>Antwort auf die Datumsabfrage (<c>null</c> = Abbrechen); Standard: das vorgeschlagene Datum.</summary>
    public Func<DateOnly, DateOnly, DateOnly, DateOnly?> DateAnswer { get; set; } = (initial, _, _) => initial;
    public DateOnly? AskDate(string title, string message, DateOnly initial, DateOnly min, DateOnly max)
    {
        Messages.Add($"DATE: {title}: {message} [{min:yyyy-MM-dd}..{max:yyyy-MM-dd}]");
        return DateAnswer(initial, min, max);
    }
    /// <summary>
    /// Eingaben in Textabfragen in Reihenfolge (<c>null</c> = Abbrechen); leer = Vorbelegung übernehmen. Wie im Dialog
    /// wird jede Eingabe geprüft: Bei einer Meldung („TEXT-FEHLER: …“) gilt die nächste Eingabe, ohne weitere Abbrechen.
    /// </summary>
    public Queue<string?> TextAnswers { get; } = new();
    /// <summary>Vorbelegung der letzten Textabfrage.</summary>
    public string? LastTextInitial { get; private set; }
    /// <summary>Prüfung der letzten Textabfrage (zum direkten Aufruf im Test).</summary>
    public Func<string, string?>? LastTextValidate { get; private set; }
    public string? AskText(string title, string message, string initial, Func<string, string?> validate)
    {
        Messages.Add($"TEXT: {title}: {message} [{initial}]");
        LastTextInitial = initial;
        LastTextValidate = validate;
        var answer = TextAnswers.Count > 0 ? TextAnswers.Dequeue() : initial;
        while (answer is not null)
        {
            if (validate(answer.Trim()) is not { } problem) return answer.Trim();
            Messages.Add("TEXT-FEHLER: " + problem);
            answer = TextAnswers.Count > 0 ? TextAnswers.Dequeue() : null;
        }
        return null;
    }
    public List<string> PrintedFiles { get; } = [];
    public void ShowPrint(string pdfPath, string title)
    {
        PrintedFiles.Add(pdfPath);
        PrintedContents.Add(File.ReadAllBytes(pdfPath)); // Datei ist nach dem Druckfenster evtl. gelöscht
    }
    public List<byte[]> PrintedContents { get; } = [];
    /// <summary>Ziel des Speichern-Dialogs (<c>null</c> = Abbrechen).</summary>
    public string? SaveFile { get; set; }
    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        Messages.Add($"SAVE: {title}: {defaultFileName}");
        return SaveFile;
    }
}
