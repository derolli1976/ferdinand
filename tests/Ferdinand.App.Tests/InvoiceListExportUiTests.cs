using System.ComponentModel;
using System.Windows.Data;
using DocumentFormat.OpenXml.Packaging;
using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Rechnungsliste als Excel/PDF exportieren und drucken: Einträge, Filter und Sortierung wie in der Ansicht.</summary>
public sealed class InvoiceListExportUiTests : AppTestContext
{
    private long Finalized(string number, Invoice? invoice = null)
    {
        var id = Services.Invoices.CreateDraft((invoice ?? Samples.All().First().Invoice) with { SenderId = SenderId, Number = number });
        Assert.True(Services.Workflow.Finalize(id).Success);
        return id;
    }

    [Fact]
    public void Entries_CorrectionsNegative_NetAndTaxFromLines_CustomerNumber()
    {
        var a = Finalized("RE-1", Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice);
        var ko = Services.Invoices.CreateCorrection(a, DateOnly.FromDateTime(DateTime.Today));
        var koInvoice = Services.Invoices.Get(ko)!;
        Services.Invoices.UpdateDraft(koInvoice with { Number = "KO-1", Lines = [koInvoice.Lines[0]] });
        Assert.True(Services.Workflow.Finalize(ko).Success);

        var main = new MainViewModel(Services, Ui);
        var entries = main.ListEntries();
        var re = entries.Single(e => e.Number == "RE-1");
        var correction = entries.Single(e => e.Number == "KO-1");

        Assert.Equal(610.60m, re.Gross);
        Assert.Equal(re.Gross, re.Net + re.Tax);                 // Beispiel ohne Rundungsdifferenz
        Assert.True(correction.Gross < 0 && correction.Net < 0 && correction.Tax < 0);
        Assert.Equal("10001", re.CustomerNumber);
        Assert.StartsWith("Korrektur", correction.Kind);
        Assert.Equal("teilweise korrigiert", re.Correction);
    }

    [Fact]
    public void Entries_FollowFilter_AndSortingOfTheView()
    {
        Finalized("RE-B");
        Finalized("RE-A");
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-C" });
        var main = new MainViewModel(Services, Ui);

        main.StatusFilter = main.StatusOptions.Single(o => o.Value.Status == InvoiceStatus.Finalized);
        Assert.Equal(["RE-A", "RE-B"], main.ListEntries().Select(e => e.Number).Order());
        Assert.Equal("Status: " + main.StatusFilter.Label, main.ListInfo().Filter);

        main.StatusFilter = main.StatusOptions[0];
        var view = CollectionViewSource.GetDefaultView(main.Invoices);
        view.SortDescriptions.Add(new SortDescription("Number", ListSortDirection.Ascending));
        Assert.Equal(["RE-A", "RE-B", "RE-C"], main.ListEntries().Select(e => e.Number));
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription("Number", ListSortDirection.Descending));
        Assert.Equal(["RE-C", "RE-B", "RE-A"], main.ListEntries().Select(e => e.Number));
        Assert.Equal("Alle Rechnungen", main.ListInfo().Filter);
    }

    [Fact]
    public void Entries_SortByValue_NotByFormattedText_LikeTheView()
    {
        // Betrag 9 / 10 / 100 und Datum über den Jahreswechsel: als Text sortiert wäre die Reihenfolge eine andere
        void Draft(string number, decimal price, DateOnly date) =>
            Services.Invoices.CreateDraft(Samples.Invoice(number, Samples.Line("x", 1, "STK", price)) with { SenderId = SenderId, InvoiceDate = date });
        Draft("RE-9", 9m, new DateOnly(2026, 1, 5));
        Draft("RE-100", 100m, new DateOnly(2025, 12, 10));
        Draft("RE-10", 10m, new DateOnly(2025, 3, 20));
        var main = new MainViewModel(Services, Ui);
        var view = CollectionViewSource.GetDefaultView(main.Invoices);

        // Spalten „Betrag“ und „Datum“ sortieren nach dem Wert (SortMemberPath in MainWindow.xaml)
        view.SortDescriptions.Add(new SortDescription("Summary.GrossTotal", ListSortDirection.Ascending));
        Assert.Equal(["RE-9", "RE-10", "RE-100"], main.ListEntries().Select(e => e.Number));
        Assert.Equal(["RE-9", "RE-10", "RE-100"], view.Cast<InvoiceRow>().Select(r => r.Number));

        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription("Summary.InvoiceDate", ListSortDirection.Ascending));
        Assert.Equal(["RE-10", "RE-100", "RE-9"], main.ListEntries().Select(e => e.Number));
        Assert.Equal(["RE-10", "RE-100", "RE-9"], view.Cast<InvoiceRow>().Select(r => r.Number));
    }

    [Fact]
    public void ExportExcel_WritesWorkbook_AsksToOpen()
    {
        Finalized("RE-1");
        var main = new MainViewModel(Services, Ui);
        Ui.SaveFile = Path.Combine(Dir, "liste.xlsx");
        Ui.ConfirmAnswer = true;

        main.ExportListExcelCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("SAVE: Rechnungsliste als Excel exportieren: Rechnungsliste_") && m.EndsWith(".xlsx"));
        using (var doc = SpreadsheetDocument.Open(Ui.SaveFile, false)) Assert.NotNull(doc.WorkbookPart);
        Assert.Equal(Ui.SaveFile, Assert.Single(Ui.OpenedFiles));
    }

    [Fact]
    public void ExportPdf_Cancelled_WritesNothing()
    {
        var main = new MainViewModel(Services, Ui);
        Ui.SaveFile = null;
        main.ExportListPdfCommand.Execute(null);
        Assert.Empty(Directory.GetFiles(Dir, "*.pdf"));
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("CONFIRM"));
    }

    [Fact]
    public void ExportPdf_FileLocked_ShowsError()
    {
        var main = new MainViewModel(Services, Ui);
        Ui.SaveFile = Path.Combine(Dir, "offen.pdf");
        using var locked = new FileStream(Ui.SaveFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        main.ExportListPdfCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die Datei konnte nicht gespeichert werden"));
    }

    [Fact]
    public void PrintList_ShowsPdf_AndDeletesTemporaryFile()
    {
        Finalized("RE-1");
        var main = new MainViewModel(Services, Ui);
        main.PrintListCommand.Execute(null);

        var path = Assert.Single(Ui.PrintedFiles);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(Ui.PrintedContents.Single(), 0, 4));
        Assert.False(File.Exists(path));
    }
}
