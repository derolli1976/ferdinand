using Ferdinand.Application;

namespace Ferdinand.App.Services;

/// <summary>Dialoge und Systemaktionen – als Schnittstelle, damit ViewModels testbar bleiben.</summary>
public interface IUiService
{
    void Info(string message);
    void Error(string message);
    bool Confirm(string message);
    /// <summary>Frage mit Ja/Nein/Abbrechen: <c>true</c> = Ja, <c>false</c> = Nein, <c>null</c> = Abbrechen.</summary>
    bool? AskYesNoCancel(string message);
    /// <summary>Öffnet die Rechnungsmaske; <c>true</c>, wenn gespeichert/finalisiert wurde.</summary>
    bool? ShowEditor(ViewModels.InvoiceEditorViewModel editor);
    /// <summary>Öffnet den Layout-Editor; <c>true</c>, wenn gespeichert wurde.</summary>
    bool? ShowLayoutEditor(ViewModels.LayoutEditorViewModel editor);
    string? PickPdfFile();
    void OpenFile(string path);
    void OpenFolder(string path);
    /// <summary>Öffnet den Ordner der Datei im Explorer und markiert sie (z. B. zum Ziehen in eine E-Mail).</summary>
    void ShowInExplorer(string path);
    /// <summary>
    /// Meldung mit frei beschrifteten Schaltflächen; liefert den Index der gewählten. Die letzte Schaltfläche gilt auch
    /// beim Schließen des Fensters (z. B. „Abbrechen“).
    /// </summary>
    int Choose(string title, string message, params string[] choices);
    /// <summary>Fenster „Absendefirmen“ (modal, fragt beim Schließen nach ungespeicherten Änderungen).</summary>
    void ShowSenders(ViewModels.SendersViewModel senders);
    /// <summary>Fenster „Empfänger“ (modal, fragt beim Schließen nach ungespeicherten Änderungen).</summary>
    void ShowRecipients(ViewModels.RecipientsViewModel recipients);
    /// <summary>Dialog „Datenbank und Speicherorte“ mit den aktuellen Werten; <c>null</c> bei Abbruch.</summary>
    AppSettings? EditSettings(AppSettings current);
    void ShowAbout(ViewModels.AboutViewModel about);
    /// <summary>Fenster „Protokoll“ (Bearbeitungsprotokoll, modal).</summary>
    void ShowAuditLog(ViewModels.AuditLogViewModel log);
    /// <summary>Dialog „Spalten auswählen“ (modal); <c>true</c> bei OK, das Ergebnis steht dann im ViewModel.</summary>
    bool ChooseColumns(ViewModels.ColumnsViewModel columns);
    /// <summary>
    /// Fragt eine PIN ab (verdeckte Eingabe). Mit <paramref name="confirm"/> zusätzlich ein Feld zur Wiederholung –
    /// stimmen beide nicht überein, meldet der Dialog das selbst. <c>null</c> bei Abbruch.
    /// </summary>
    string? AskPin(string title, string message, bool confirm = false);
    /// <summary>Fragt ein Datum zwischen <paramref name="min"/> und <paramref name="max"/> ab; <c>null</c> bei Abbruch.</summary>
    DateOnly? AskDate(string title, string message, DateOnly initial, DateOnly min, DateOnly max);
    /// <summary>
    /// Fragt einen Text ab (z. B. eine neue Rechnungsnummer), vorbelegt mit <paramref name="initial"/>. OK übernimmt die
    /// Eingabe nur, wenn <paramref name="validate"/> für den bereinigten Text <c>null</c> liefert – sonst zeigt der Dialog
    /// die Meldung und bleibt offen. Ergebnis ohne Leerraum außen; <c>null</c> bei Abbruch.
    /// </summary>
    string? AskText(string title, string message, string initial, Func<string, string?> validate);
    /// <summary>Zeigt eine abgelegte PDF und öffnet den Windows-Druckdialog.</summary>
    void ShowPrint(string pdfPath, string title);
    /// <summary>Speichern-Dialog; <c>null</c> bei Abbruch.</summary>
    string? PickSaveFile(string title, string filter, string defaultFileName);
}
