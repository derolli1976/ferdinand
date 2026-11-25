using Ferdinand.Data;

namespace Ferdinand.Application;

/// <summary>Wo das PDF einer finalisierten Rechnung gespeichert wird.</summary>
public enum PdfStorageMode
{
    /// <summary>Nur als Datei in der Ablage (SQLite; die Datenbank speichert keine PDFs).</summary>
    File,
    /// <summary>In der Datenbank (maßgeblich) und zusätzlich als Datei in der Ablage (für den Versand). Vorgabe bei SQL Server.</summary>
    DatabaseAndFile,
    /// <summary>Nur in der Datenbank; eine Datei entsteht erst beim Öffnen, Drucken oder Bereitstellen (temporär).</summary>
    DatabaseOnly,
}

/// <summary>
/// Einstellung „PDF-Ablage“ bei SQL Server: gilt für alle Benutzer, gespeichert in der Datenbank (Tabelle
/// <c>settings</c>); geändert wird sie nach Admin-PIN (Oberfläche). Bei SQLite gilt immer <see cref="PdfStorageMode.File"/>.
/// </summary>
public sealed class PdfStorage(SettingsRepository settings, bool databaseSupportsPdf)
{
    /// <summary>Schlüssel in der Tabelle <c>settings</c>.</summary>
    public const string SettingKey = "pdf_storage";

    private const string DatabaseOnlyValue = "database_only";
    private const string DatabaseAndFileValue = "database_and_file";

    /// <summary>Die PDF-Ablage ist wählbar (nur bei SQL Server).</summary>
    public bool IsSelectable => databaseSupportsPdf;

    /// <summary>Aktuelle Einstellung (bei jedem Aufruf aus der Datenbank, damit Änderungen anderer Sitzungen sofort gelten).</summary>
    public PdfStorageMode Mode => !databaseSupportsPdf ? PdfStorageMode.File
        : settings.Get(SettingKey) == DatabaseOnlyValue ? PdfStorageMode.DatabaseOnly
        : PdfStorageMode.DatabaseAndFile;

    /// <exception cref="InvalidOperationException">Bei SQLite oder mit <see cref="PdfStorageMode.File"/>.</exception>
    public void Set(PdfStorageMode mode)
    {
        if (!databaseSupportsPdf || mode == PdfStorageMode.File)
            throw new InvalidOperationException("Die PDF-Ablage ist nur bei SQL Server wählbar (Datenbank und Datei oder nur Datenbank).");
        settings.Set(SettingKey, mode == PdfStorageMode.DatabaseOnly ? DatabaseOnlyValue : DatabaseAndFileValue);
    }

    /// <summary>Text für Meldungen und Statuszeile.</summary>
    public static string Describe(PdfStorageMode mode) => mode switch
    {
        PdfStorageMode.DatabaseAndFile => "in der Datenbank und als Datei in der Ablage",
        PdfStorageMode.DatabaseOnly => "nur in der Datenbank",
        _ => "als Datei in der Ablage",
    };
}
