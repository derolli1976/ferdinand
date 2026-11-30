using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// PDF einer finalisierten Rechnung bzw. eines erstellten Angebots öffnen, drucken, im Explorer zeigen, speichern und prüfen. Maßgeblich ist das PDF
/// in der Datenbank (SQL Server), sonst die Datei in der Ablage; verwendet wird es nur, wenn es unverändert ist
/// (SHA-256). Ein PDF aus der Datenbank wird als temporäre Kopie (<see cref="PdfCopies"/>) bereitgestellt.
/// </summary>
internal sealed class InvoicePdfActions(AppServices services, IUiService ui)
{
    /// <summary>Öffnet das PDF mit dem PDF-Programm.</summary>
    public void Open(Invoice invoice)
    {
        if (PathFor(invoice, preferArchiveFile: false) is not { } path) return;
        try { ui.OpenFile(path); }
        catch (System.ComponentModel.Win32Exception ex) { ui.Error($"Die PDF-Datei konnte nicht geöffnet werden: {ex.Message}\n\n{path}"); }
    }

    /// <summary>Zeigt das PDF im Druckfenster.</summary>
    public void Print(Invoice invoice)
    {
        if (PathFor(invoice, preferArchiveFile: false, action: "gedruckt") is not { } path) return;
        ui.ShowPrint(path, $"Drucken – {Label(invoice)}");
    }

    /// <summary>
    /// Zeigt die Datei im Explorer (markiert) – zum Ziehen in eine E-Mail: die Datei in der Ablage, wenn sie
    /// unverändert ist, sonst eine temporäre Kopie aus der Datenbank.
    /// </summary>
    public void ShowInExplorer(Invoice invoice)
    {
        if (PathFor(invoice, preferArchiveFile: true) is { } path) ui.ShowInExplorer(path);
    }

    /// <summary>Speichert eine Kopie des PDFs an einem gewählten Ort.</summary>
    public void SaveAs(Invoice invoice)
    {
        var (pdf, check) = services.Workflow.LoadPdf(invoice.Id);
        if (pdf is null) { ReportUnusable(invoice, check, "gespeichert"); return; }
        var name = (string.IsNullOrWhiteSpace(invoice.Number) ? CorrectionTexts.Title(invoice) : ArchiveNames.SafeName(invoice.Number)) + ".pdf";
        if (ui.PickSaveFile($"{Label(invoice)} speichern unter", "PDF-Dateien (*.pdf)|*.pdf", name) is not { } target) return;
        try { File.WriteAllBytes(target, pdf); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ui.Error($"Das PDF konnte nicht gespeichert werden:\n{target}\n\n{ex.Message}");
        }
    }

    /// <summary>
    /// Prüft PDF in der Datenbank und Datei in der Ablage; fehlt die Datei oder wurde sie verändert, wird angeboten,
    /// sie aus der Datenbank wiederherzustellen.
    /// </summary>
    public void Verify(Invoice invoice)
    {
        var check = services.Workflow.CheckArchive(invoice.Id);
        var text = $"{Label(invoice)}:\n\n{check.Describe()}";
        if (!check.CanRestoreFile)
        {
            if (check.IsIntact) ui.Info(text);
            else ui.Error(text);
            return;
        }
        var aside = check.File == PdfCopyState.Modified ? " Die veränderte Datei wird dabei als „…abweichend-<Zeitpunkt>.pdf“ beiseitegelegt." : "";
        if (!ui.Confirm($"{text}\n\nDatei aus dem PDF in der Datenbank wiederherstellen?{aside}")) return;
        try
        {
            var path = services.Workflow.RestoreFile(invoice.Id);
            ui.Info($"Die Datei wurde wiederhergestellt:\n{path}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ui.Error($"Die Datei konnte nicht wiederhergestellt werden:\n{ex.Message}");
        }
    }

    /// <summary>
    /// Pfad des unveränderten PDFs: die Ablage-Datei, wenn sie maßgeblich ist (ohne PDF in der Datenbank) oder
    /// <paramref name="preferArchiveFile"/> gilt und sie unverändert ist; sonst eine temporäre Kopie aus der Datenbank.
    /// <c>null</c> nach einer Meldung.
    /// </summary>
    private string? PathFor(Invoice invoice, bool preferArchiveFile, string action = "geöffnet")
    {
        var (pdf, check) = services.Workflow.LoadPdf(invoice.Id);
        if (pdf is null) { ReportUnusable(invoice, check, action); return null; }
        if (check.File == PdfCopyState.Ok && check.FilePath is { } file && (preferArchiveFile || check.Database == PdfCopyState.NotStored))
            return file;
        try
        {
            return PdfCopies.Write(pdf, invoice.Number);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ui.Error($"Die temporäre Kopie des PDFs konnte nicht angelegt werden: {ex.Message}");
            return null;
        }
    }

    private void ReportUnusable(Invoice invoice, ArchiveCheck check, string action) =>
        ui.Error($"{Label(invoice)}: Das PDF fehlt oder wurde verändert – es wird nicht {action}.\n\n{check.Describe()}");

    private static string Label(Invoice invoice) => $"{CorrectionTexts.Title(invoice)} {invoice.Number}";
}
