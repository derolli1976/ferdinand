using System.Globalization;
using ERechnung.Application;
using ERechnung.Data;

namespace ERechnung.App.Services;

/// <summary>Zentrale Dienste einer Sitzung (eine Datenbank, eine Ablage).</summary>
public sealed class AppServices
{
    public AppServices(AppSettings settings)
    {
        Settings = settings;
        Database = new Database(settings.DatabasePath);
        Database.EnsureCreated();
        Senders = new SenderRepository(Database);
        Recipients = new RecipientRepository(Database);
        Invoices = new InvoiceRepository(Database);
        Workflow = new InvoiceWorkflow(Database, settings.EffectiveArchiveDirectory);
    }

    public AppSettings Settings { get; }
    public Database Database { get; }
    public SenderRepository Senders { get; }
    public RecipientRepository Recipients { get; }
    public InvoiceRepository Invoices { get; }
    public InvoiceWorkflow Workflow { get; }
}

/// <summary>Dialoge und Systemaktionen – als Schnittstelle, damit ViewModels testbar bleiben.</summary>
public interface IUiService
{
    void Info(string message);
    void Error(string message);
    bool Confirm(string message);
    /// <summary>Öffnet die Rechnungsmaske; <c>true</c>, wenn gespeichert/finalisiert wurde.</summary>
    bool? ShowEditor(ViewModels.InvoiceEditorViewModel editor);
    /// <summary>Öffnet den Layout-Editor; <c>true</c>, wenn gespeichert wurde.</summary>
    bool? ShowLayoutEditor(ViewModels.LayoutEditorViewModel editor);
    string? PickPdfFile();
    void OpenFile(string path);
    void OpenFolder(string path);
}

/// <summary>Deutsche Zahlen- und Datumsformate für Eingabe und Anzeige.</summary>
public static class De
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Liest „1.234,56“, „1234,56“ oder „12,5 €“. Leer → <c>false</c>.</summary>
    public static bool TryDecimal(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace("€", "").Replace(" ", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, Culture, out value);
    }

    public static string Number(decimal value) => value.ToString("#,##0.####", Culture);
    public static string Price(decimal value) => value.ToString("#,##0.00##", Culture);
    public static string Euro(decimal value) => value.ToString("N2", Culture) + " €";
    public static string Date(DateOnly? value) => value?.ToString("dd.MM.yyyy", Culture) ?? "";

    public static DateOnly? ToDateOnly(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;
    public static DateTime? ToDateTime(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}
