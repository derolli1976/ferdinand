using Ferdinand.Application;
using Ferdinand.Data;

namespace Ferdinand.App.Services;

/// <summary>Zentrale Dienste einer Sitzung (eine Datenbank, eine Ablage).</summary>
public sealed class AppServices
{
    public AppServices(AppSettings settings)
    {
        Settings = settings;
        // SQLite oder SQL Server je nach Einstellung; prüft Schema und Datenstand (ältere Programme werden abgelehnt)
        Database = settings.OpenDatabase();
        // Demo-Modus: erfundener Bearbeiter im Protokoll (Bildschirmfotos, Vorführungen) statt des echten Windows-Logins
        if (settings.IsDemo) Database.Actor = Ferdinand.Application.Demo.DemoSeeder.DemoActor;
        Senders = new SenderRepository(Database);
        Recipients = new RecipientRepository(Database);
        Invoices = new InvoiceRepository(Database);
        // Summen je Steuergruppe für Rechnungen, die vor Schema 7 finalisiert wurden (Auswertungen); scheitert das, beim
        // nächsten Start erneut – für die Arbeit mit FERDInAND selbst sind sie nicht nötig
        try { Invoices.CompleteTotals(); }
        catch (System.Data.Common.DbException) { }
        var settingsRepository = new SettingsRepository(Database);
        PdfStorage = new PdfStorage(settingsRepository, Invoices.SupportsPdfStorage);
        Workflow = new InvoiceWorkflow(Invoices, Senders, settings.EffectiveArchiveDirectory,
            new Ferdinand.Output.InvoiceDocumentGenerator { Demo = settings.IsDemo })
        {
            StorageMode = () => PdfStorage.Mode,
        };
        AdminLock = new AdminLock(settingsRepository);
    }

    /// <summary>Bearbeitungsprotokoll (lesen; geschrieben wird es von den Repositories).</summary>
    public AuditRepository Audit => new(Database);

    /// <summary>PDF-Ablage (nur bei SQL Server wählbar, gilt für alle Benutzer).</summary>
    public PdfStorage PdfStorage { get; }

    public AppSettings Settings { get; }
    public Database Database { get; }
    public SenderRepository Senders { get; }
    public RecipientRepository Recipients { get; }
    public InvoiceRepository Invoices { get; }
    public InvoiceWorkflow Workflow { get; }
    /// <summary>Admin-PIN für Firmenstammdaten, Briefbogen und Layout (Entsperrung gilt für diese Sitzung).</summary>
    public AdminLock AdminLock { get; }
}
