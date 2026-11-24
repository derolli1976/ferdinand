using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>Ergebnis einer Vorschau: Datei (falls geschrieben) und Probleme, die das Finalisieren verhindern.</summary>
public sealed record PreviewResult(string? Path, IReadOnlyList<string> LayoutProblems);

/// <summary>
/// Rechnungsmaske – Vorschau: PDF rendern (auch im Hintergrund), Layoutprobleme (Überlauf, Überlappung) und
/// Fehler der Vorschau in die Prüfmeldungen übernehmen.
/// </summary>
public sealed partial class InvoiceEditorViewModel
{
    /// <summary>Anfang der Prüfmeldung, wenn die Vorschau nicht erzeugt werden kann (z. B. defekter Briefbogen).</summary>
    public const string PreviewFailedPrefix = "Vorschau nicht möglich: ";

    // Blockierende Layoutprobleme der letzten Vorschau – erscheinen in den Prüfmeldungen
    private IReadOnlyList<string> _layoutProblems = [];

    [RelayCommand]
    private void OpenPreviewExternal()
    {
        PreviewResult? preview;
        try { preview = RenderPreview(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ui.Error(ReportPreviewFailure(ex));
            return;
        }
        if (preview?.Path is null) return;
        ApplyLayoutProblems(preview.LayoutProblems);
        try { _ui.OpenFile(preview.Path); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ui.Error($"Die Vorschau konnte nicht geöffnet werden: {ex.Message}");
        }
    }

    /// <summary>
    /// Fehler beim Erzeugen der Vorschau als Prüfmeldung übernehmen (UI-Thread) und die Meldung liefern. Sie
    /// verhindert das Finalisieren (das ohnehin scheitern würde), nicht das Speichern, und verschwindet mit der nächsten
    /// gelungenen Vorschau. „Betrag zu groß“ meldet <see cref="Recalculate()"/> bereits; Fehler beim Schreiben der
    /// temporären Datei betreffen nicht die Rechnung und erscheinen nur als Meldung.
    /// </summary>
    public string ReportPreviewFailure(Exception ex)
    {
        if (ex is OverflowException) return PreviewFailedPrefix + AmountTooLarge;
        var message = PreviewFailedPrefix + ex.Message;
        if (ex is not PreviewFileException) ApplyLayoutProblems([message]);
        return message;
    }

    /// <summary>Momentaufnahme für die Vorschau (kann im Hintergrund gerendert werden).</summary>
    public Invoice? PreviewSnapshot() => SelectedSender is null ? null : BuildInvoice([]);

    /// <summary>Erzeugt die Vorschau-PDF in einer temporären Datei.</summary>
    public string? WritePreviewFile(Invoice? snapshot = null) => RenderPreview(snapshot)?.Path;

    /// <summary>
    /// Rendert die Vorschau (kann im Hintergrund laufen) und liefert die Layoutprobleme (Überlauf, Überlappung);
    /// <paramref name="writeFile"/> = <c>false</c> nur zur Prüfung. Übernehmen mit <see cref="ApplyLayoutProblems"/> (UI-Thread).
    /// </summary>
    public PreviewResult? RenderPreview(Invoice? snapshot = null, bool writeFile = true)
    {
        snapshot ??= PreviewSnapshot();
        if (snapshot is null) return null;
        var result = SelectedSender is { } sender
            ? _services.Workflow.Preview(snapshot, sender, _template, _layout)
            : _services.Workflow.Preview(snapshot);
        if (!writeFile) return new PreviewResult(null, result.Blocking);

        try
        {
            var path = PreviewFiles.NewPath();
            File.WriteAllBytes(path, result.Pdf);
            return new PreviewResult(path, result.Blocking);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Problem des Temp-Ordners, nicht der Rechnung – getrennt von Lesefehlern des Briefbogens (auch IOException)
            throw new PreviewFileException(ex);
        }
    }

    /// <summary>Die Vorschau-Datei konnte nicht geschrieben werden (Temp-Ordner); die Rechnung selbst ist in Ordnung.</summary>
    private sealed class PreviewFileException(Exception inner)
        : Exception("Die Vorschau-Datei konnte nicht geschrieben werden: " + inner.Message, inner);

    /// <summary>Layoutprobleme der Vorschau in die Prüfmeldungen übernehmen (UI-Thread).</summary>
    public void ApplyLayoutProblems(IReadOnlyList<string> problems)
    {
        if (problems.SequenceEqual(_layoutProblems)) return;
        _layoutProblems = problems;
        Recalculate();
    }

    /// <summary>Layout des aktuellen Stands sofort prüfen (vor dem Finalisieren, ohne auf die Vorschau zu warten).</summary>
    private void CheckLayoutNow()
    {
        try { ApplyLayoutProblems(RenderPreview(writeFile: false)?.LayoutProblems ?? []); }
        // z. B. defekter Briefbogen: als Prüfmeldung „Vorschau nicht möglich: …“ zeigen („Betrag zu groß“ meldet Recalculate)
        catch (Exception ex) when (ex is not OutOfMemoryException) { ReportPreviewFailure(ex); }
    }
}
