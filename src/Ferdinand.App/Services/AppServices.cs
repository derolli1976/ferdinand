using System.Globalization;
using System.Text.RegularExpressions;
using Ferdinand.Application;
using Ferdinand.Data;

namespace Ferdinand.App.Services;

/// <summary>Zentrale Dienste einer Sitzung (eine Datenbank, eine Ablage).</summary>
public sealed class AppServices
{
    public AppServices(AppSettings settings)
    {
        Settings = settings;
        // erechnung.db (bis 0.2.0) → ferdinand.db; die Sitzungssperre ist zu diesem Zeitpunkt schon gesetzt
        LegacyNames.MigrateDataDirectory(settings.DataDirectory, Path.GetFileName(settings.DatabasePath));
        Database = new Database(settings.DatabasePath);
        Database.EnsureCreated();
        Senders = new SenderRepository(Database);
        Recipients = new RecipientRepository(Database);
        Invoices = new InvoiceRepository(Database);
        Workflow = new InvoiceWorkflow(Database, settings.EffectiveArchiveDirectory,
            new Ferdinand.Output.InvoiceDocumentGenerator { Demo = settings.IsDemo });
        AdminLock = new AdminLock(new SettingsRepository(Database));
    }

    public AppSettings Settings { get; }
    public Database Database { get; }
    public SenderRepository Senders { get; }
    public RecipientRepository Recipients { get; }
    public InvoiceRepository Invoices { get; }
    public InvoiceWorkflow Workflow { get; }
    /// <summary>Admin-PIN für Firmenstammdaten, Briefbogen und Layout (Entsperrung gilt für diese Sitzung).</summary>
    public AdminLock AdminLock { get; }
}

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
    /// <summary>Fenster „Absendefirmen“ (modal, fragt beim Schließen nach ungespeicherten Änderungen).</summary>
    void ShowSenders(ViewModels.SendersViewModel senders);
    /// <summary>Fenster „Empfänger“ (modal, fragt beim Schließen nach ungespeicherten Änderungen).</summary>
    void ShowRecipients(ViewModels.RecipientsViewModel recipients);
    /// <summary>Dialog „Speicherorte“ mit den aktuellen Werten; <c>null</c> bei Abbruch.</summary>
    AppSettings? EditSettings(AppSettings current);
    void ShowAbout(ViewModels.AboutViewModel about);
    /// <summary>
    /// Fragt eine PIN ab (verdeckte Eingabe). Mit <paramref name="confirm"/> zusätzlich ein Feld zur Wiederholung –
    /// stimmen beide nicht überein, meldet der Dialog das selbst. <c>null</c> bei Abbruch.
    /// </summary>
    string? AskPin(string title, string message, bool confirm = false);
    /// <summary>Fragt ein Datum zwischen <paramref name="min"/> und <paramref name="max"/> ab; <c>null</c> bei Abbruch.</summary>
    DateOnly? AskDate(string title, string message, DateOnly initial, DateOnly min, DateOnly max);
    /// <summary>Zeigt eine abgelegte PDF und öffnet den Windows-Druckdialog.</summary>
    void ShowPrint(string pdfPath, string title);
    /// <summary>Speichern-Dialog; <c>null</c> bei Abbruch.</summary>
    string? PickSaveFile(string title, string filter, string defaultFileName);
}

/// <summary>Deutsche Zahlen- und Datumsformate für Eingabe und Anzeige.</summary>
public static class De
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Hinweis bei einem Punkt an falscher Stelle (z. B. „9.99“).</summary>
    public const string CommaHint = "Bitte Komma als Dezimaltrenner verwenden (z. B. 9,99).";

    // Ein Punkt ist nur als Tausendertrenner zulässig: „1.234“, „1.234.567,89“
    private static readonly Regex ThousandsPattern = new(@"^-?\d{1,3}(\.\d{3})+(,\d+)?$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Liest „1.234,56“, „1234,56“ oder „12,5 €“. Leer → <c>false</c>. Ein Punkt gilt nur als Tausendertrenner
    /// („9.99“ oder „7.0“ werden abgelehnt statt als 999 bzw. 70 gelesen).
    /// </summary>
    public static bool TryDecimal(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = Clean(text);
        if (cleaned.Contains('.') && !ThousandsPattern.IsMatch(cleaned)) return false;
        return decimal.TryParse(cleaned, NumberStyles.Number, Culture, out value);
    }

    /// <summary>Wie <see cref="TryDecimal(string?, out decimal)"/> für <c>double</c> (mm-Angaben im Layout-Editor).</summary>
    public static bool TryDouble(string? text, out double value)
    {
        value = 0;
        if (!TryDecimal(text, out var d)) return false;
        value = (double)d;
        return true;
    }

    /// <summary>Fehlermeldung zu einer ungültigen Zahl, z. B. „Menge ist keine gültige Zahl.“</summary>
    public static string InvalidNumber(string field, string? text) =>
        text is not null && Clean(text).Contains('.')
            ? $"{field} ist keine gültige Zahl. {CommaHint}"
            : $"{field} ist keine gültige Zahl.";

    private static string Clean(string text) => text.Replace("€", "").Replace(" ", "").Trim();

    public static string Number(decimal value) => value.ToString("#,##0.####", Culture);
    public static string Price(decimal value) => value.ToString("#,##0.00##", Culture);
    public static string Euro(decimal value) => value.ToString("N2", Culture) + " €";
    public static string Date(DateOnly? value) => value?.ToString("dd.MM.yyyy", Culture) ?? "";

    public static DateOnly? ToDateOnly(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;
    public static DateTime? ToDateTime(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}
