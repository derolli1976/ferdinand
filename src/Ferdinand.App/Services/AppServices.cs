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
        Senders = new SenderRepository(Database);
        Recipients = new RecipientRepository(Database);
        Invoices = new InvoiceRepository(Database);
        Workflow = new InvoiceWorkflow(Invoices, Senders, settings.EffectiveArchiveDirectory,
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
