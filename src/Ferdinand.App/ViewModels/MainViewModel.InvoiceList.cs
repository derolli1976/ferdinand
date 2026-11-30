using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Calculation;
using Ferdinand.Output.Lists;

namespace Ferdinand.App.ViewModels;

/// <summary>Rechnungsliste (Rechnungen und Angebote) mit dem eingestellten Filter als Excel/PDF exportieren und drucken.</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// Alle Belege zu Status, Belegart, Firma, Empfänger und Suche (ohne die Begrenzung der Anzeige), sortiert wie die
    /// Liste. Beträge mit Vorzeichen: Korrekturen und Stornos negativ; Netto und USt aus den gespeicherten Positionen.
    /// Angebote stehen mit ihrer Belegart in der Liste, zählen aber nicht zu den Summen (siehe <see cref="InvoiceListEntry.IsOffer"/>).
    /// </summary>
    internal IReadOnlyList<InvoiceListEntry> ListEntries()
    {
        var names = _services.Senders.List().ToDictionary(s => s.Id, s => s.ShortName);
        var rows = ListSummaries(limit: -1)
            .Select(s => new InvoiceRow(s, names.GetValueOrDefault(s.SenderId, "?")))
            .ToList();
        // alle Rechnungen mit Positionen in einem Durchgang laden (nicht je Zeile)
        var invoices = _services.Invoices.GetMany(rows.Select(r => r.Summary.Id));
        return SortLikeView(rows).Select(r =>
        {
            var sign = r.IsCorrection ? -1m : 1m;
            var calc = invoices.TryGetValue(r.Summary.Id, out var invoice)
                ? InvoiceCalculator.Calculate(invoice)
                : InvoiceCalculator.Calculate([]);
            return new InvoiceListEntry(r.Number, r.Kind, r.Summary.InvoiceDate, r.SenderName, r.Summary.CustomerNumber, r.Recipient,
                sign * calc.NetTotal, sign * calc.TaxTotal, sign * r.Summary.GrossTotal, r.StatusText, r.NoteText,
                r.Summary.SentAt is { } sent ? DateOnly.FromDateTime(sent.LocalDateTime) : null, r.IsOffer);
        }).ToList();
    }

    /// <summary>Sortierung der Listenansicht (Klick auf Spaltenköpfe) auf alle Zeilen anwenden.</summary>
    private IEnumerable<InvoiceRow> SortLikeView(List<InvoiceRow> rows)
    {
        var sorts = CollectionViewSource.GetDefaultView(Invoices)?.SortDescriptions;
        if (sorts is null || sorts.Count == 0) return rows;
        IOrderedEnumerable<InvoiceRow>? ordered = null;
        foreach (var sort in sorts)
        {
            object? Key(InvoiceRow row) => sort.PropertyName.Split('.').Aggregate((object?)row,
                (value, name) => value?.GetType().GetProperty(name)?.GetValue(value));
            var descending = sort.Direction == ListSortDirection.Descending;
            ordered = ordered is null
                ? descending ? rows.OrderByDescending(Key, Comparer<object?>.Default) : rows.OrderBy(Key, Comparer<object?>.Default)
                : descending ? ordered.ThenByDescending(Key, Comparer<object?>.Default) : ordered.ThenBy(Key, Comparer<object?>.Default);
        }
        return ordered ?? (IEnumerable<InvoiceRow>)rows;
    }

    /// <summary>Kopfangaben: Titel und eingestellter Filter.</summary>
    internal InvoiceListInfo ListInfo()
    {
        var parts = new List<string>();
        if (DocumentTypeFilter?.Value is not null) parts.Add("Belegart: " + DocumentTypeFilter.Label);
        if (StatusFilter is { } status && status != StatusOptions[0]) parts.Add("Status: " + status.Label);
        if (SenderFilter?.Value is not null) parts.Add("Firma: " + SenderFilter.Label);
        if (RecipientFilter?.Value is not null) parts.Add("Empfänger: " + RecipientFilter.Label);
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"Suche: „{Search.Trim()}“");
        return new InvoiceListInfo("Rechnungsliste", parts.Count == 0 ? "Alle Belege" : string.Join(" · ", parts), DateTime.Now, IsDemo);
    }

    private string DefaultListFileName(string extension) => $"Rechnungsliste_{DateTime.Today:yyyy-MM-dd}.{extension}";

    [RelayCommand]
    private void ExportListExcel() =>
        SaveList("Rechnungsliste als Excel exportieren", "Excel-Arbeitsmappe (*.xlsx)|*.xlsx", "xlsx",
            () => InvoiceListExcel.Create(ListEntries(), ListInfo()));

    [RelayCommand]
    private void ExportListPdf() =>
        SaveList("Rechnungsliste als PDF speichern", "PDF-Dateien (*.pdf)|*.pdf", "pdf",
            () => InvoiceListPdf.Create(ListEntries(), ListInfo()));

    private void SaveList(string title, string filter, string extension, Func<byte[]> create)
    {
        var path = _ui.PickSaveFile(title, filter, DefaultListFileName(extension));
        if (path is null) return;
        try
        {
            File.WriteAllBytes(path, create());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Datei konnte nicht gespeichert werden (ist sie noch geöffnet?):\n{path}\n\n{ex.Message}");
            return;
        }
        if (_ui.Confirm($"Gespeichert:\n{path}\n\nDatei jetzt öffnen?"))
        {
            try { _ui.OpenFile(path); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _ui.Error($"Die Datei konnte nicht geöffnet werden: {ex.Message}"); }
        }
    }

    /// <summary>Rechnungsliste als PDF im Druckfenster (Windows-Druckdialog); die Datei wird danach gelöscht.</summary>
    [RelayCommand]
    private void PrintList()
    {
        var path = PreviewFiles.NewPath();
        File.WriteAllBytes(path, InvoiceListPdf.Create(ListEntries(), ListInfo()));
        try { _ui.ShowPrint(path, "Drucken – Rechnungsliste"); }
        finally { PreviewFiles.TryDelete(path); }
    }
}
